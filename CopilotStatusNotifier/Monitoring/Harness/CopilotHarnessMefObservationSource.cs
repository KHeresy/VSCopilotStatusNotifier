using DynamicData;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Copilot;
using Microsoft.VisualStudio.Copilot.Harness;
using Microsoft.VisualStudio.Threading;

namespace CopilotStatusNotifier;

// Read-only Copilot.Harness observation source. It deliberately reads only
// identifiers, type names, timestamps, and lifecycle enums; it never reads
// prompt, answer, tool argument, confirmation, or inline-result content.
internal sealed class CopilotHarnessMefObservationSource : ICopilotHarnessObservationSource
{
    private readonly IComponentModel _componentModel;
    private readonly JoinableTaskFactory _joinableTaskFactory;
    private readonly ICopilotClock _clock;
    private readonly Action<string, string> _diagnostic;
    private readonly object _gate = new();
    private readonly object _statusGate = new();
    private readonly List<IDisposable> _subscriptions = new();
    private readonly Dictionary<string, SessionTap> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SourceReadiness> _readiness = new();
    private CopilotSourceStatus? _lastStatus;
    private bool _started;
    private bool _starting;
    private bool _startFailed;
    private bool _disposed;

    public CopilotHarnessMefObservationSource(
        IComponentModel componentModel,
        JoinableTaskFactory joinableTaskFactory,
        ICopilotClock clock = null,
        Action<string, string> diagnostic = null)
    {
        _componentModel = componentModel ?? throw new ArgumentNullException(nameof(componentModel));
        _joinableTaskFactory = joinableTaskFactory ?? throw new ArgumentNullException(nameof(joinableTaskFactory));
        _clock = clock ?? SystemCopilotClock.Instance;
        _diagnostic = diagnostic;
    }

    public event EventHandler<CopilotHarnessObservationEventArgs> ObservationReceived;
    public event EventHandler<CopilotSourceStatus> StatusChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(CopilotHarnessMefObservationSource));
            }

            if (_started)
            {
                return;
            }

            _started = true;
            _starting = true;
            _startFailed = false;
            _readiness.Clear();
            _lastStatus = null;
        }

        try
        {
            var backends = _componentModel.GetExtensions<ICopilotBackend>()?.ToArray()
                ?? Array.Empty<ICopilotBackend>();
            var sessionSources = _componentModel.GetExtensions<ISessionSource>()?.ToArray()
                ?? Array.Empty<ISessionSource>();

            foreach (var backend in backends)
            {
                TrackSource(backend);
                Subscribe(backend.SessionsReady, ready => OnSessionsReady(backend, ready));
                Subscribe(backend.Sessions.Connect(_ => true, false), changes => OnSessionsChanged(changes));
            }

            foreach (var sessionSource in sessionSources)
            {
                TrackSource(sessionSource);
                Subscribe(sessionSource.SessionsReady, ready => OnSessionsReady(sessionSource, ready));
                Subscribe(sessionSource.Sessions.Connect(_ => true, false), changes => OnSessionsChanged(changes));
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _startFailed = true;
            }

            Diagnose("HarnessStart", ex.GetType().Name);
        }

        CompleteStart();
    }

    public void Stop()
    {
        List<SessionTap> sessions;
        List<IDisposable> subscriptions;
        lock (_gate)
        {
            if (!_started && _sessions.Count == 0 && _subscriptions.Count == 0)
            {
                return;
            }

            _started = false;
            _starting = false;
            _startFailed = false;
            _readiness.Clear();
            _lastStatus = null;
            sessions = _sessions.Values.ToList();
            _sessions.Clear();
            subscriptions = _subscriptions.ToList();
            _subscriptions.Clear();
        }

        foreach (var session in sessions)
        {
            session.Dispose();
        }

        foreach (var subscription in subscriptions)
        {
            TryDispose(subscription);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    private void TrackSource(object source)
    {
        lock (_gate)
        {
            if (!_readiness.Any(entry => ReferenceEquals(entry.Source, source)))
            {
                _readiness.Add(new SourceReadiness(source));
            }
        }
    }

    private void OnSessionsReady(object source, bool ready)
    {
        lock (_gate)
        {
            if (!_started || _disposed)
            {
                return;
            }

            var entry = _readiness.FirstOrDefault(candidate => ReferenceEquals(candidate.Source, source));
            if (entry == null)
            {
                entry = new SourceReadiness(source);
                _readiness.Add(entry);
            }

            if (entry.Ready == ready)
            {
                return;
            }

            entry.Ready = ready;
            if (_starting)
            {
                return;
            }
        }

        EvaluateReadiness();
    }

    private void CompleteStart()
    {
        lock (_statusGate)
        {
            CopilotSourceStatus? status;
            lock (_gate)
            {
                if (!_started || _disposed)
                {
                    return;
                }

                _starting = false;
                status = EvaluateReadinessLocked();
            }

            if (status.HasValue)
            {
                EmitStatus(status.Value);
            }
        }
    }

    private void EvaluateReadiness()
    {
        lock (_statusGate)
        {
            CopilotSourceStatus? status;
            lock (_gate)
            {
                if (!_started || _disposed)
                {
                    return;
                }

                status = EvaluateReadinessLocked();
            }

            if (status.HasValue)
            {
                EmitStatus(status.Value);
            }
        }
    }

    private CopilotSourceStatus? EvaluateReadinessLocked()
    {
        var status = _startFailed || _readiness.Count == 0
            ? CopilotSourceStatus.Unavailable
            : _readiness.Any(entry => entry.Ready == false)
                ? CopilotSourceStatus.Reset
                : CopilotSourceStatus.Available;

        if (_lastStatus == status)
        {
            return null;
        }

        _lastStatus = status;
        return status;
    }

    private void OnSessionsChanged(IChangeSet<IBackendSession, CopilotSessionId> changes)
    {
        foreach (var change in changes)
        {
            try
            {
                if (change.Reason == ChangeReason.Remove)
                {
                    DetachSession(change.Key);
                }
                else if (change.Reason is ChangeReason.Add or ChangeReason.Update or ChangeReason.Refresh)
                {
                    AttachSession(change.Current);
                }
            }
            catch (Exception ex)
            {
                Diagnose("HarnessSessionChange", ex.GetType().Name);
            }
        }
    }

    private void AttachSession(IBackendSession session)
    {
        if (session == null)
        {
            return;
        }

        var key = session.SessionId.ToString();
        SessionTap previous = null;
        SessionTap tap;
        lock (_gate)
        {
            if (!_started || _disposed)
            {
                return;
            }

            if (_sessions.TryGetValue(key, out var existing))
            {
                if (ReferenceEquals(existing.Session, session))
                {
                    return;
                }

                // A dehydrated history entry must not replace a live session
                // that is already being observed.
                if (IsDehydrated(session) && !IsDehydrated(existing.Session))
                {
                    return;
                }

                previous = existing;
            }

            tap = new SessionTap(this, key, session);
            _sessions[key] = tap;
        }

        previous?.Dispose();

        Emit(new CopilotHarnessObservation
        {
            Kind = CopilotHarnessObservationKind.SessionObserved,
            SessionId = key,
            IsReplacement = previous != null,
            SessionType = session.GetType().FullName,
        });

        tap.Start();
    }

    private void DetachSession(CopilotSessionId sessionId)
    {
        var key = sessionId.ToString();
        SessionTap tap;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(key, out tap))
            {
                return;
            }

            _sessions.Remove(key);
        }

        tap.Dispose();
        Emit(new CopilotHarnessObservation
        {
            Kind = CopilotHarnessObservationKind.SessionRemoved,
            SessionId = key,
        });
    }

    private void Subscribe<T>(IObservable<T> source, Action<T> onNext)
    {
        if (source == null)
        {
            return;
        }

        IDisposable subscription;
        try
        {
            subscription = source.Subscribe(new SafeObserver<T>(this, onNext));
        }
        catch (Exception ex)
        {
            Diagnose("HarnessSubscribe", ex.GetType().Name);
            return;
        }

        lock (_gate)
        {
            if (!_started || _disposed)
            {
                TryDispose(subscription);
                return;
            }

            _subscriptions.Add(subscription);
        }
    }

    private void Emit(CopilotHarnessObservation observation)
    {
        if (observation == null || !_started || _disposed)
        {
            return;
        }

        if (observation.Timestamp == default)
        {
            observation.Timestamp = _clock.Now;
        }

        try
        {
            ObservationReceived?.Invoke(this, new CopilotHarnessObservationEventArgs(observation));
        }
        catch (Exception ex)
        {
            Diagnose("HarnessObservationDispatch", ex.GetType().Name);
        }
    }

    private void EmitStatus(CopilotSourceStatus status)
    {
        try
        {
            StatusChanged?.Invoke(this, status);
        }
        catch (Exception ex)
        {
            Diagnose("HarnessStatusDispatch", ex.GetType().Name);
        }
    }

    private void RunOnUi(Action action)
    {
        if (_joinableTaskFactory.Context.IsOnMainThread)
        {
            TryRunOnUi(action);
            return;
        }

        _joinableTaskFactory.RunAsync(async () =>
        {
            await _joinableTaskFactory.SwitchToMainThreadAsync();
            TryRunOnUi(action);
        }).Task.Forget();
    }

    private void TryRunOnUi(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Diagnose("HarnessUiDispatch", ex.GetType().Name);
        }
    }

    private void Diagnose(string area, string message)
    {
        try
        {
            _diagnostic?.Invoke(area, message);
        }
        catch
        {
        }
    }

    private static bool IsDehydrated(IBackendSession session)
        => session.GetType().Name.IndexOf("Dehydrated", StringComparison.OrdinalIgnoreCase) >= 0;

    private static void TryDispose(IDisposable disposable)
    {
        try
        {
            disposable?.Dispose();
        }
        catch
        {
        }
    }

    private sealed class SourceReadiness
    {
        public SourceReadiness(object source)
        {
            Source = source;
        }

        public object Source { get; }
        public bool? Ready { get; set; }
    }

    private sealed class SessionTap : IDisposable
    {
        private readonly CopilotHarnessMefObservationSource _owner;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly List<EntryTap> _entryTaps = new();
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBackendChatEntry, EntryTap> _tappedEntries = new();
        private readonly object _gate = new();
        private HarnessHistoryReadinessGate _historyGate;
        private bool _startCoreStarted;
        private bool _isInitialReplay;
        private bool _lastResponding;
        private bool _hasResponding;
        private DateTimeOffset _lastActivity;
        private bool _hasActivity;
        private bool _disposed;

        public SessionTap(CopilotHarnessMefObservationSource owner, string key, IBackendSession session)
        {
            _owner = owner;
            Key = key;
            Session = session;
        }

        public string Key { get; }
        public IBackendSession Session { get; }
        public CopilotHarnessMefObservationSource Owner => _owner;

        public void Start()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
            }

            if (!Session.IsTranscript && Session is IBackendSessionHistoryReadiness readiness)
            {
                var historyGate = new HarnessHistoryReadinessGate(
                    ct => readiness.EnsureHistoryReadyAsync(ct),
                    () => Owner.RunOnUi(StartCore),
                    ex => Owner.RunOnUi(() =>
                    {
                        Owner.Diagnose("HarnessHistory", $"{Key} {ex.GetType().Name}");
                        StartCore();
                    }),
                    message => Owner.Diagnose("HarnessHistory", $"{Key} {message}"),
                    shouldRetry: ex => ex is InvalidOperationException && ex.InnerException is null);
                lock (_gate)
                {
                    if (_disposed)
                    {
                        historyGate.Dispose();
                        return;
                    }

                    _historyGate = historyGate;
                }

                Owner.RunOnUi(historyGate.Start);
                return;
            }

            Owner.Diagnose("HarnessHistory", $"{Key} skipped transcript={Session.IsTranscript}");
            Owner.RunOnUi(StartCore);
        }

        private void StartCore()
        {
            lock (_gate)
            {
                if (_disposed || _startCoreStarted)
                {
                    return;
                }

                _startCoreStarted = true;
            }

            Subscribe(Session.IsResponding, OnResponding);
            Subscribe(Session.LastActivity, OnLastActivity);

            _isInitialReplay = true;
            try
            {
                Subscribe(Session.ChatEvents.Connect(_ => true), OnChatChanges);
            }
            finally
            {
                _isInitialReplay = false;
            }
        }

        public void Dispose()
        {
            List<IDisposable> subscriptions;
            List<EntryTap> entryTaps;
            HarnessHistoryReadinessGate historyGate;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                historyGate = _historyGate;
                _historyGate = null;
                subscriptions = _subscriptions.ToList();
                _subscriptions.Clear();
                entryTaps = _entryTaps.ToList();
                _entryTaps.Clear();
            }

            historyGate?.Dispose();
            foreach (var entryTap in entryTaps)
            {
                entryTap.Dispose();
            }

            foreach (var subscription in subscriptions)
            {
                TryDispose(subscription);
            }
        }

        internal void Emit(CopilotHarnessObservation observation)
            => _owner.Emit(observation);

        private void OnResponding(bool responding)
        {
            if (_hasResponding && _lastResponding == responding)
            {
                return;
            }

            var hadValue = _hasResponding;
            _hasResponding = true;
            _lastResponding = responding;

            if (!hadValue && !responding)
            {
                return;
            }

            _owner.Emit(new CopilotHarnessObservation
            {
                Kind = responding
                    ? CopilotHarnessObservationKind.RespondingStarted
                    : CopilotHarnessObservationKind.RespondingStopped,
                SessionId = Key,
            });
        }

        private void OnLastActivity(DateTimeOffset activity)
        {
            if (!_hasActivity)
            {
                _hasActivity = true;
                _lastActivity = activity;
                return;
            }

            if (_lastActivity == activity)
            {
                return;
            }

            _lastActivity = activity;
            _owner.Emit(new CopilotHarnessObservation
            {
                Kind = CopilotHarnessObservationKind.ActivityObserved,
                SessionId = Key,
                ActivityKind = "LastActivity",
            });
        }

        private void OnChatChanges(IChangeSet<IBackendChatEntry> changes)
        {
            foreach (var change in changes)
            {
                if (change.Type == ChangeType.Item)
                {
                    if (change.Reason == ListChangeReason.Remove)
                    {
                        UntapEntry(change.Item.Current);
                    }
                    else if (change.Reason == ListChangeReason.Replace)
                    {
                        if (change.Item.Previous.HasValue &&
                            !ReferenceEquals(change.Item.Previous.Value, change.Item.Current))
                        {
                            UntapEntry(change.Item.Previous.Value);
                        }

                        TapEntry(change.Item.Current, _isInitialReplay);
                    }
                    else if (change.Reason is ListChangeReason.Add or ListChangeReason.Refresh)
                    {
                        TapEntry(change.Item.Current, _isInitialReplay);
                    }
                }
                else if (change.Type == ChangeType.Range)
                {
                    if (change.Reason == ListChangeReason.RemoveRange)
                    {
                        foreach (var entry in change.Range)
                        {
                            UntapEntry(entry);
                        }
                    }
                    else if (change.Reason == ListChangeReason.Clear)
                    {
                        if (change.Range.Count > 0)
                        {
                            foreach (var entry in change.Range)
                            {
                                UntapEntry(entry);
                            }
                        }
                        else
                        {
                            UntapAllEntries();
                        }
                    }
                    else if (change.Reason is ListChangeReason.Add or ListChangeReason.AddRange or ListChangeReason.Replace or ListChangeReason.Refresh)
                    {
                        foreach (var entry in change.Range)
                        {
                            TapEntry(entry, _isInitialReplay);
                        }
                    }
                }
            }
        }

        private void TapEntry(IBackendChatEntry entry, bool isInitialReplay)
        {
            if (entry == null)
            {
                return;
            }

            EntryTap tap;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (_tappedEntries.TryGetValue(entry, out _))
                {
                    return;
                }

                tap = new EntryTap(this, entry, isInitialReplay);
                _tappedEntries.Add(entry, tap);
                _entryTaps.Add(tap);
            }

            tap.Start();
        }

        private void UntapEntry(IBackendChatEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            EntryTap tap;
            lock (_gate)
            {
                if (_disposed || !_tappedEntries.TryGetValue(entry, out tap))
                {
                    return;
                }

                _tappedEntries.Remove(entry);
                _entryTaps.Remove(tap);
            }

            tap.CompleteOnRemoved();
        }

        private void UntapAllEntries()
        {
            List<EntryTap> entryTaps;
            lock (_gate)
            {
                if (_disposed || _entryTaps.Count == 0)
                {
                    return;
                }

                entryTaps = _entryTaps.ToList();
                _entryTaps.Clear();
                foreach (var tap in entryTaps)
                {
                    _tappedEntries.Remove(tap.Entry);
                }
            }

            foreach (var tap in entryTaps)
            {
                tap.CompleteOnRemoved();
            }
        }

        private void Subscribe<T>(IObservable<T> source, Action<T> onNext)
        {
            if (source == null)
            {
                return;
            }

            IDisposable subscription;
            try
            {
                subscription = source.Subscribe(new SafeObserver<T>(_owner, onNext));
            }
            catch (Exception ex)
            {
                _owner.Diagnose("HarnessSessionSubscribe", ex.GetType().Name);
                return;
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    TryDispose(subscription);
                    return;
                }

                _subscriptions.Add(subscription);
            }
        }
    }

    private sealed class EntryTap : IDisposable
    {
        private readonly SessionTap _session;
        private readonly IBackendChatEntry _entry;
        private readonly bool _isInitialReplay;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly object _gate = new();
        private string _lastState;
        private bool _started;
        private bool _completed;
        private bool _disposed;

        public EntryTap(SessionTap session, IBackendChatEntry entry, bool isInitialReplay)
        {
            _session = session;
            _entry = entry;
            _isInitialReplay = isInitialReplay;
        }

        public IBackendChatEntry Entry => _entry;

        public void Start()
        {
            switch (_entry)
            {
                case IBackendChatToolCall toolCall:
                    StartToolCall(toolCall);
                    break;
                case IBackendChatConfirmation confirmation:
                    StartConfirmation(confirmation);
                    break;
                case IHarnessInlineRequest inlineRequest:
                    StartInlineRequest(inlineRequest);
                    break;
                case IBackendChatUserInput userInput:
                    StartUserInput(userInput);
                    break;
                case IBackendChatResponseSummary:
                    if (!_isInitialReplay)
                    {
                        Emit(CopilotHarnessObservationKind.ResponseCompleted);
                    }

                    break;
                case IBackendChatError error:
                    if (!_isInitialReplay)
                    {
                        var info = error.Error;
                        Emit(CopilotHarnessObservationKind.ErrorObserved, observation =>
                        {
                            observation.ErrorKind = info?.Kind.ToString();
                            observation.ErrorCode = info?.ErrorCode;
                            observation.StatusCode = info?.StatusCode;
                        });
                    }

                    break;
                case IBackendChatException exception:
                    if (!_isInitialReplay)
                    {
                        Emit(CopilotHarnessObservationKind.ErrorObserved, observation =>
                        {
                            observation.ExceptionType = exception.Exception?.GetType().FullName;
                        });
                    }

                    break;
            }
        }

        public void Dispose()
        {
            List<IDisposable> subscriptions;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                subscriptions = _subscriptions.ToList();
                _subscriptions.Clear();
            }

            foreach (var subscription in subscriptions)
            {
                TryDispose(subscription);
            }
        }

        public void CompleteOnRemoved()
        {
            switch (_entry)
            {
                case IHarnessInlineRequest inlineRequest when !string.IsNullOrEmpty(inlineRequest.RequestId):
                    CompletePendingUserInput(inlineRequest.RequestId);
                    break;
                case IBackendChatUserInput userInput when !string.IsNullOrEmpty(userInput.RequestId):
                    CompletePendingUserInput(userInput.RequestId);
                    break;
                case IBackendChatConfirmation confirmation when !string.IsNullOrEmpty(confirmation.RequestId):
                    CompletePendingConfirmation(confirmation.RequestId, confirmation.ToolCallId);
                    break;
            }

            Dispose();
        }

        private void StartToolCall(IBackendChatToolCall toolCall)
        {
            if (string.IsNullOrEmpty(toolCall.ToolCallId) ||
                !HarnessObservationPolicy.ShouldObserveTool(toolCall.IsReplayed))
            {
                return;
            }

            if (!_isInitialReplay)
            {
                lock (_gate)
                {
                    _started = true;
                }

                EmitToolStarted(toolCall);
            }

            Subscribe(toolCall.Outcome, outcome =>
            {
                var state = outcome.ToString();
                bool emitStart = false;
                bool emitComplete = false;
                lock (_gate)
                {
                    if (_lastState == state)
                    {
                        return;
                    }

                    _lastState = state;
                    if (!_started)
                    {
                        if (_isInitialReplay && state != "Pending")
                        {
                            return;
                        }

                        _started = true;
                        emitStart = true;
                    }

                    if (state != "Pending" && !_completed)
                    {
                        _completed = true;
                        emitComplete = true;
                    }
                }

                if (emitStart)
                {
                    EmitToolStarted(toolCall);
                }

                if (emitComplete)
                {
                    Emit(CopilotHarnessObservationKind.ToolCompleted, observation =>
                    {
                        observation.ToolCallId = toolCall.ToolCallId;
                        observation.ToolName = toolCall.ToolName;
                        observation.Result = state;
                        observation.Success = state == "Succeeded";
                    });
                }
            });

            Subscribe(toolCall.Progress, progress =>
            {
                if (progress is null)
                {
                    return;
                }

                Emit(CopilotHarnessObservationKind.ActivityObserved, observation =>
                {
                    observation.ActivityKind = "ToolProgress";
                });
            });
        }

        private void EmitToolStarted(IBackendChatToolCall toolCall)
        {
            Emit(CopilotHarnessObservationKind.ToolStarted, observation =>
            {
                observation.ToolCallId = toolCall.ToolCallId;
                observation.ToolName = toolCall.ToolName;
                observation.WaitKind = string.Equals(toolCall.ToolName, "ask_question", StringComparison.OrdinalIgnoreCase)
                    ? ToolWaitKind.Answer
                    : ToolWaitKind.None;
            });
        }

        private void StartConfirmation(IBackendChatConfirmation confirmation)
        {
            if (string.IsNullOrEmpty(confirmation.RequestId))
            {
                return;
            }

            Subscribe(
                confirmation.State,
                state =>
                {
                    var stateName = state.ToString();
                    bool emitRequested = false;
                    bool emitCompleted = false;
                    lock (_gate)
                    {
                        if (_lastState == stateName)
                        {
                            return;
                        }

                        _lastState = stateName;
                        if (!_started)
                        {
                            if (!HarnessObservationPolicy.ShouldSurfaceInitialState(stateName))
                            {
                                return;
                            }

                            _started = true;
                            emitRequested = true;
                        }

                        if (stateName != "Pending" && !_completed)
                        {
                            _completed = true;
                            emitCompleted = true;
                        }
                    }

                    if (emitRequested)
                    {
                        Emit(CopilotHarnessObservationKind.PermissionRequested, observation =>
                        {
                            observation.RequestId = confirmation.RequestId;
                            observation.ToolCallId = confirmation.ToolCallId;
                        });
                    }

                    if (emitCompleted)
                    {
                        Emit(CopilotHarnessObservationKind.PermissionCompleted, observation =>
                        {
                            observation.RequestId = confirmation.RequestId;
                            observation.ToolCallId = confirmation.ToolCallId;
                            observation.Result = stateName;
                        });
                    }
                },
                onCompleted: () => CompletePendingConfirmation(confirmation.RequestId, confirmation.ToolCallId));
        }

        private void StartInlineRequest(IHarnessInlineRequest inlineRequest)
        {
            if (string.IsNullOrEmpty(inlineRequest.RequestId))
            {
                return;
            }

            Subscribe(
                inlineRequest.State,
                state => HandleUserInputState(inlineRequest.RequestId, state.ToString()),
                onCompleted: () => CompletePendingUserInput(inlineRequest.RequestId));
            Subscribe(
                inlineRequest.Resolution,
                resolution =>
                {
                    if (resolution != null)
                    {
                        HandleUserInputState(inlineRequest.RequestId, resolution.State.ToString());
                    }
                });
        }

        private void StartUserInput(IBackendChatUserInput userInput)
        {
            if (string.IsNullOrEmpty(userInput.RequestId))
            {
                return;
            }

            Subscribe(
                userInput.State,
                state => HandleUserInputState(userInput.RequestId, state.ToString()),
                onCompleted: () => CompletePendingUserInput(userInput.RequestId));
        }

        private void HandleUserInputState(string requestId, string state)
        {
            bool emitRequested = false;
            bool emitCompleted = false;
            lock (_gate)
            {
                if (_lastState == state)
                {
                    return;
                }

                _lastState = state;
                if (!_started)
                {
                    if (!HarnessObservationPolicy.ShouldSurfaceInitialState(state))
                    {
                        return;
                    }

                    _started = true;
                    emitRequested = true;
                }

                if (state != "Pending" && !_completed)
                {
                    _completed = true;
                    emitCompleted = true;
                }
            }

            if (emitRequested)
            {
                Emit(CopilotHarnessObservationKind.UserInputRequested, observation =>
                {
                    observation.RequestId = requestId;
                });
            }

            if (emitCompleted)
            {
                Emit(CopilotHarnessObservationKind.UserInputCompleted, observation =>
                {
                    observation.RequestId = requestId;
                    observation.Result = state;
                });
            }
        }

        private void CompletePendingUserInput(string requestId)
        {
            lock (_gate)
            {
                if (!_started || _completed)
                {
                    return;
                }

                _completed = true;
            }

            Emit(CopilotHarnessObservationKind.UserInputCompleted, observation =>
            {
                observation.RequestId = requestId;
                observation.Result = "Dismissed";
            });
        }

        private void CompletePendingConfirmation(string requestId, string toolCallId)
        {
            lock (_gate)
            {
                if (!_started || _completed)
                {
                    return;
                }

                _completed = true;
            }

            Emit(CopilotHarnessObservationKind.PermissionCompleted, observation =>
            {
                observation.RequestId = requestId;
                observation.ToolCallId = toolCallId;
                observation.Result = "Dismissed";
            });
        }

        private void Emit(CopilotHarnessObservationKind kind, Action<CopilotHarnessObservation> update = null)
        {
            var observation = new CopilotHarnessObservation
            {
                Kind = kind,
                SessionId = _session.Key,
            };
            update?.Invoke(observation);
            _session.Emit(observation);
        }

        private void Subscribe<T>(IObservable<T> source, Action<T> onNext, Action onCompleted = null)
        {
            if (source == null)
            {
                return;
            }

            IDisposable subscription;
            try
            {
                subscription = source.Subscribe(new SafeObserver<T>(_session.Owner, onNext, onCompleted));
            }
            catch (Exception ex)
            {
                _session.Owner.Diagnose("HarnessEntrySubscribe", ex.GetType().Name);
                return;
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    TryDispose(subscription);
                    return;
                }

                _subscriptions.Add(subscription);
            }
        }
    }

    private sealed class SafeObserver<T> : IObserver<T>
    {
        private readonly CopilotHarnessMefObservationSource _owner;
        private readonly Action<T> _onNext;
        private readonly Action _onCompleted;

        public SafeObserver(
            CopilotHarnessMefObservationSource owner,
            Action<T> onNext,
            Action onCompleted = null)
        {
            _owner = owner;
            _onNext = onNext;
            _onCompleted = onCompleted;
        }

        public void OnCompleted()
        {
            if (_onCompleted == null)
            {
                return;
            }

            try
            {
                _onCompleted();
            }
            catch (Exception ex)
            {
                _owner.Diagnose("HarnessObserver", ex.GetType().Name);
            }
        }

        public void OnError(Exception error)
        {
            _owner.Diagnose("HarnessObservable", error.GetType().Name);
        }

        public void OnNext(T value)
        {
            try
            {
                _onNext(value);
            }
            catch (Exception ex)
            {
                _owner.Diagnose("HarnessObserver", ex.GetType().Name);
            }
        }
    }
}