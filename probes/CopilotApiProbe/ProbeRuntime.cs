using Microsoft.ServiceHub.Framework;
using Microsoft.VisualStudio.Copilot;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.ServiceBroker;

namespace CopilotApiProbe;

internal sealed class ProbeRuntime : IDisposable
{
    private readonly AsyncPackage _package;
    private readonly ProbeLog _log;
    private readonly ProbeJournal _journal;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, SessionSlot> _sessions = new();
    private readonly SemaphoreSlim _snapshotGate = new(1, 1);

    private IBrokeredServiceContainer? _container;
    private IServiceBroker? _broker;
    private ICopilotService? _copilot;
    private ICopilotInteractionService? _interactionService;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private Guid? _activeSessionId;
    private HookProbe? _hookProbe;
    private IDisposable? _hookProffer;
    private ServiceMoniker? _hookMoniker;
    private HarnessProbe? _harnessProbe;
    private bool _hooksEnabled;
    private bool _disposed;
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(15);

    private DateTime _lastActiveErrorLogUtc = DateTime.MinValue;
    private int _lastThreadCount = -1;
    private string? _lastMainThreadState;

    public ProbeRuntime(AsyncPackage package, ProbeLog log, ProbeJournal journal)
    {
        _package = package;
        _log = log;
        _journal = journal;
    }

    public string JournalPath => _journal.FilePath;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _journal.Write("probe.starting", new Dictionary<string, object?>
        {
            ["version"] = ProbeVersion.Current,
        });

        try
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            _container = await _package.GetServiceAsync(typeof(SVsBrokeredServiceContainer)) as IBrokeredServiceContainer;
            if (_container is null)
            {
                _journal.Write("service.container.missing");
                _log.WriteLine("SVsBrokeredServiceContainer is unavailable.");
                return;
            }

            _broker = _container.GetFullAccessServiceBroker();
            _copilot = await _broker.GetProxyAsync<ICopilotService>(CopilotDescriptors.CopilotService, cancellationToken);
            if (_copilot is null)
            {
                _journal.Write("service.copilot.missing");
                _log.WriteLine("ICopilotService is unavailable.");
                return;
            }

            _journal.Write("service.copilot.acquired", new Dictionary<string, object?>
            {
                ["version"] = ProbeVersion.Current,
            });
            _log.WriteLine($"ICopilotService acquired. Polling started. Probe v{ProbeVersion.Current}.");
            _pollTask = Task.Run(() => PollLoopAsync(_cts.Token), _cts.Token);
            _ = Task.Run(() => MainThreadProbeLoopAsync(_cts.Token), _cts.Token);
            await ToggleHooksAsync(cancellationToken);
            _harnessProbe = new HarnessProbe(_package, _log, _journal);
            _ = Task.Run(() => _harnessProbe.StartAsync(_cts.Token), _cts.Token);
            _ = Task.Run(() => SelfTestIfRequestedAsync(_cts.Token), _cts.Token);
        }
        catch (Exception ex)
        {
            _journal.Write("probe.start.failed", Error(ex));
            _log.WriteLine($"Probe start failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public void SetScenario(string scenario)
    {
        _journal.SetScenario(scenario);
        _log.WriteLine($"Scenario: {_journal.Scenario}");
    }

    public bool TogglePause()
    {
        _journal.SetPaused(!_journal.IsPaused);
        _log.WriteLine(_journal.IsPaused ? "Journal paused." : "Journal resumed.");
        return _journal.IsPaused;
    }

    public async Task SnapshotAsync(CancellationToken cancellationToken)
    {
        if (_copilot is null)
        {
            _journal.Write("snapshot.skipped", new Dictionary<string, object?> { ["reason"] = "copilot unavailable" });
            return;
        }

        if (!await _snapshotGate.WaitAsync(0, cancellationToken))
        {
            _journal.Write("snapshot.skipped", new Dictionary<string, object?> { ["reason"] = "already running" });
            return;
        }

        try
        {
            _journal.Write("snapshot.started");

            try
            {
                var threads = await _copilot.GetThreadsAsync(cancellationToken);
                _journal.Write("snapshot.threads", new Dictionary<string, object?> { ["count"] = threads.Count });
                foreach (var thread in threads)
                {
                    try
                    {
                        var info = await thread.Session.GetSessionInfoAsync(cancellationToken);
                        _journal.Write("snapshot.thread", SafeSummary.SessionInfo(info));
                    }
                    catch (Exception ex)
                    {
                        _journal.Write("snapshot.thread.failed", Error(ex));
                    }
                }
            }
            catch (Exception ex)
            {
                _journal.Write("snapshot.threads.failed", Error(ex));
            }

            try
            {
                var quotas = await _copilot.GetQuotasAsync(cancellationToken);
                _journal.Write("snapshot.quotas", new Dictionary<string, object?>
                {
                    ["quotas"] = quotas.Select(SafeSummary.Quota).ToList(),
                });
            }
            catch (Exception ex)
            {
                _journal.Write("snapshot.quotas.failed", Error(ex));
            }

            List<SessionSlot> slots;
            lock (_gate)
            {
                slots = _sessions.Values.ToList();
            }

            foreach (var slot in slots)
            {
                if (slot.Session is null)
                {
                    continue;
                }

                try
                {
                    var info = await slot.Session.GetSessionInfoAsync(cancellationToken);
                    _journal.Write("snapshot.session", SafeSummary.SessionInfo(info));
                }
                catch (Exception ex)
                {
                    _journal.Write("snapshot.session.failed", Error(ex));
                }

                try
                {
                    var interactions = await slot.Session.GetInteractionsAsync(cancellationToken);
                    _journal.Write("snapshot.interactions", new Dictionary<string, object?>
                    {
                        ["sessionId"] = SafeSummary.HashGuid(slot.Id),
                        ["count"] = interactions.Count,
                        ["interactions"] = interactions.Select(SafeSummary.Interaction).ToList(),
                    });
                }
                catch (Exception ex)
                {
                    _journal.Write("snapshot.interactions.failed", Error(ex));
                }

                if (slot.SessionId is { } sessionId)
                {
                    try
                    {
                        var data = await _copilot.GetSessionDataAsync(sessionId, cancellationToken);
                        _journal.Write("snapshot.sessionData", SafeSummary.SessionData(data));
                    }
                    catch (Exception ex)
                    {
                        _journal.Write("snapshot.sessionData.failed", Error(ex));
                    }
                }
            }

            _journal.Write("snapshot.completed");
        }
        finally
        {
            _snapshotGate.Release();
        }
    }

    public async Task ToggleHooksAsync(CancellationToken cancellationToken)
    {
        if (_hooksEnabled)
        {
            try
            {
                if (_interactionService is not null && _hookMoniker is not null)
                {
                    await _interactionService.UnregisterHookAsync(_hookMoniker, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _journal.Write("hooks.unregister.failed", Error(ex));
            }

            try
            {
                _hookProffer?.Dispose();
            }
            catch
            {
            }

            _hookProffer = null;
            _hookProbe = null;
            _hookMoniker = null;
            _hooksEnabled = false;
            _journal.Write("hooks.disabled");
            _log.WriteLine("Hook probe disabled.");
            return;
        }

        if (_container is null || _broker is null)
        {
            _journal.Write("hooks.unavailable");
            return;
        }

        try
        {
            var interactionService = await GetInteractionServiceAsync(cancellationToken);
            if (interactionService is null)
            {
                _journal.Write("hooks.interactionService.missing");
                return;
            }

            var moniker = new ServiceMoniker("Heresy.CopilotApiProbe.Hook", new Version(0, 1));
            var probe = new HookProbe(_journal);
            var descriptor = CopilotDescriptors.CreateDescriptor(moniker);
            var proffer = _container.Proffer(
                descriptor,
                (factoryMoniker, options, broker, token) => new ValueTask<object?>(probe));

            await interactionService.RegisterHookAsync(moniker, cancellationToken);

            _hookMoniker = moniker;
            _hookProbe = probe;
            _hookProffer = proffer;
            _hooksEnabled = true;
            _journal.Write("hooks.enabled", new Dictionary<string, object?>
            {
                ["moniker"] = "Heresy.CopilotApiProbe.Hook",
                ["version"] = "0.1",
            });
            _log.WriteLine("Hook probe enabled.");
        }
        catch (Exception ex)
        {
            _journal.Write("hooks.enable.failed", Error(ex));
            _log.WriteLine($"Hook probe failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _cts?.Cancel();
        }
        catch
        {
        }

        try
        {
            _pollTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }

        if (_hooksEnabled)
        {
            try
            {
                ToggleHooksAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            catch
            {
            }
        }

        List<SessionSlot> slots;
        lock (_gate)
        {
            slots = _sessions.Values.ToList();
            _sessions.Clear();
        }

        foreach (var slot in slots)
        {
            slot.Dispose();
        }

        try
        {
            _interactionService?.Dispose();
        }
        catch
        {
        }

        try
        {
            _copilot?.Dispose();
        }
        catch
        {
        }

        _harnessProbe?.Dispose();
        _harnessProbe = null;
        _cts?.Dispose();
        _snapshotGate.Dispose();
    }

    private async Task<ICopilotInteractionService?> GetInteractionServiceAsync(CancellationToken cancellationToken)
    {
        if (_interactionService is not null)
        {
            return _interactionService;
        }

        if (_broker is null)
        {
            return null;
        }

        _interactionService = await _broker.GetProxyAsync<ICopilotInteractionService>(
            CopilotDescriptors.InteractionService,
            cancellationToken);
        return _interactionService;
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        _journal.Write("poll.started");
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var pollTask = PollOnceAsync(cancellationToken);
                var completed = await Task.WhenAny(pollTask, Task.Delay(PollTimeout, cancellationToken));
                if (completed != pollTask)
                {
                    _journal.Write("poll.timeout");
                }
                else
                {
                    await pollTask;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _journal.Write("poll.failed", Error(ex));
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task MainThreadProbeLoopAsync(CancellationToken cancellationToken)
    {
        _journal.Write("main.poll.started");
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
                var threads = await _copilot!.GetThreadsAsync(cancellationToken);
                var active = await _copilot.GetActiveChatSessionAsync(cancellationToken);
                string? activeId = null;
                if (active is not null)
                {
                    try
                    {
                        var info = await active.GetSessionInfoAsync(cancellationToken);
                        activeId = SafeSummary.HashGuid(info.Id.Guid);
                    }
                    finally
                    {
                        active.Dispose();
                    }
                }

                var state = $"threads={threads.Count};active={activeId ?? "null"}";
                if (state != _lastMainThreadState)
                {
                    _lastMainThreadState = state;
                    _journal.Write("main.poll", new Dictionary<string, object?>
                    {
                        ["threadCount"] = threads.Count,
                        ["activeSessionId"] = activeId,
                    });
                }

                foreach (var thread in threads)
                {
                    thread.Dispose();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _journal.Write("main.poll.failed", Error(ex));
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task SelfTestIfRequestedAsync(CancellationToken cancellationToken)
    {
        var flagPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CopilotApiProbe",
            "selftest.enable");
        if (!File.Exists(flagPath))
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            _journal.Write("selftest.starting");

            var options = new CopilotSessionOptions(new CopilotClientId("Heresy.CopilotApiProbe"))
            {
                Name = "Probe Self Test",
                ShouldPersist = false,
            };
            var session = await _copilot!.StartSessionAsync(options, cancellationToken);
            if (session is null)
            {
                _journal.Write("selftest.session.null");
                return;
            }

            using (session)
            {
                var info = await session.GetSessionInfoAsync(cancellationToken);
                _journal.Write("selftest.session", SafeSummary.SessionInfo(info));

                var threads = await _copilot.GetThreadsAsync(cancellationToken);
                _journal.Write("selftest.threads", new Dictionary<string, object?>
                {
                    ["count"] = threads.Count,
                });
                foreach (var thread in threads)
                {
                    thread.Dispose();
                }

                await session.SendRequestAsync(new CopilotRequest("Reply with OK."), cancellationToken);
                _journal.Write("selftest.request.sent");

                await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken);
                var interactions = await session.GetInteractionsAsync(cancellationToken);
                _journal.Write("selftest.interactions", new Dictionary<string, object?>
                {
                    ["count"] = interactions.Count,
                    ["items"] = interactions.Select(SafeSummary.Interaction).ToList(),
                });
            }

            _journal.Write("selftest.completed");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _journal.Write("selftest.failed", Error(ex));
        }
    }

    private async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        if (_copilot is null)
        {
            return;
        }

        var seen = new HashSet<Guid>();
        IReadOnlyList<CopilotThread> threads;
        try
        {
            threads = await _copilot.GetThreadsAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _journal.Write("threads.failed", Error(ex));
            threads = Array.Empty<CopilotThread>();
        }

        if (threads.Count != _lastThreadCount)
        {
            _lastThreadCount = threads.Count;
            _journal.Write("poll.threads", new Dictionary<string, object?> { ["count"] = threads.Count });
        }

        foreach (var thread in threads)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CopilotSessionInfo info;
            try
            {
                info = await thread.Session.GetSessionInfoAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _journal.Write("thread.info.failed", Error(ex));
                thread.Dispose();
                continue;
            }

            var id = info.Id.Guid;
            seen.Add(id);
            SessionSlot slot;
            bool isNew = false;
            lock (_gate)
            {
                if (!_sessions.TryGetValue(id, out slot!))
                {
                    slot = new SessionSlot(id);
                    _sessions[id] = slot;
                    isNew = true;
                }

                slot.LastSeenUtc = DateTime.UtcNow;
                slot.SessionId = info.Id;
                if (slot.Thread is null)
                {
                    slot.Thread = thread;
                    slot.Session = thread.Session;
                    slot.OwnsSession = false;
                }
                else if (!ReferenceEquals(slot.Thread, thread))
                {
                    slot.ExtraThreads.Add(thread);
                }
            }

            if (isNew)
            {
                _journal.Write("thread.discovered", new Dictionary<string, object?>
                {
                    ["sessionId"] = SafeSummary.HashGuid(id),
                });
                await StartSubscriptionsAsync(slot, cancellationToken);
            }
        }

        await PollActiveSessionAsync(seen, cancellationToken);

        List<SessionSlot> stale;
        lock (_gate)
        {
            stale = _sessions.Values
                .Where(slot => !seen.Contains(slot.Id) && _activeSessionId != slot.Id)
                .ToList();
            foreach (var slot in stale)
            {
                _sessions.Remove(slot.Id);
            }
        }

        foreach (var slot in stale)
        {
            _journal.Write("session.removed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            });
            slot.Dispose();
        }
    }

    private async Task PollActiveSessionAsync(HashSet<Guid> seen, CancellationToken cancellationToken)
    {
        if (_copilot is null)
        {
            return;
        }

        ICopilotSession? active;
        try
        {
            active = await _copilot.GetActiveChatSessionAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            if (DateTime.UtcNow - _lastActiveErrorLogUtc > TimeSpan.FromSeconds(30))
            {
                _lastActiveErrorLogUtc = DateTime.UtcNow;
                _journal.Write("active.failed", Error(ex));
            }

            return;
        }

        if (active is null)
        {
            return;
        }

        CopilotSessionInfo info;
        try
        {
            info = await active.GetSessionInfoAsync(cancellationToken);
        }
        catch
        {
            active.Dispose();
            return;
        }

        var id = info.Id.Guid;
        seen.Add(id);
        if (_activeSessionId != id)
        {
            _activeSessionId = id;
            _journal.Write("active.changed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(id),
            });
        }

        SessionSlot? slot;
        lock (_gate)
        {
            _sessions.TryGetValue(id, out slot);
        }

        if (slot is null)
        {
            lock (_gate)
            {
                if (!_sessions.TryGetValue(id, out slot))
                {
                    slot = new SessionSlot(id)
                    {
                        SessionId = info.Id,
                        Session = active,
                        OwnsSession = true,
                        LastSeenUtc = DateTime.UtcNow,
                    };
                    _sessions[id] = slot;
                }
            }

            _journal.Write("active.discovered", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(id),
            });
            await StartSubscriptionsAsync(slot, cancellationToken);
        }
        else if (slot.Session is null)
        {
            slot.SessionId = info.Id;
            slot.Session = active;
            slot.OwnsSession = true;
            await StartSubscriptionsAsync(slot, cancellationToken);
        }
        else if (!ReferenceEquals(slot.Session, active))
        {
            active.Dispose();
        }
    }

    private async Task StartSubscriptionsAsync(SessionSlot slot, CancellationToken cancellationToken)
    {
        if (slot.Session is null || slot.SubscriptionsStarted)
        {
            return;
        }

        slot.SubscriptionsStarted = true;

        try
        {
            slot.StatusSubscription = await slot.Session.SubscribeStatusAsync(
                new StatusObserver(this, slot),
                cancellationToken);
            _journal.Write("session.status.subscribed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            });
        }
        catch (Exception ex)
        {
            _journal.Write("session.status.subscribe.failed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
                ["error"] = Error(ex),
            });
        }

        try
        {
            slot.InteractionsSubscription = await slot.Session.SubscribeInteractionsAsync(
                new InteractionObserver(this, slot),
                cancellationToken);
            _journal.Write("session.interactions.subscribed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            });
        }
        catch (Exception ex)
        {
            _journal.Write("session.interactions.subscribe.failed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
                ["error"] = Error(ex),
            });
        }

        try
        {
            slot.ActiveListenerSubscription = await slot.Session.SubscribeActiveInteractionListenerAsync(
                new ActiveInteractionListener(this, slot),
                cancellationToken);
            _journal.Write("session.activeListener.subscribed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            });
        }
        catch (Exception ex)
        {
            _journal.Write("session.activeListener.subscribe.failed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(slot.Id),
                ["error"] = Error(ex),
            });
        }
    }

    private void OnStatus(SessionSlot slot, CopilotSessionStatus status)
    {
        _journal.Write("session.status", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            ["status"] = status.ToString(),
        });
    }

    private void OnInteractionsChanged(SessionSlot slot, CopilotCollectionChangedArgs<CopilotInteraction> args)
    {
        _journal.Write("session.interactions.changed", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            ["change"] = SafeSummary.Unknown(args),
        });

        try
        {
            var newItems = args.GetType().GetProperty("NewItems")?.GetValue(args) as System.Collections.IEnumerable;
            if (newItems is null)
            {
                return;
            }

            foreach (var item in newItems)
            {
                if (item is not CopilotInteraction interaction)
                {
                    continue;
                }

                slot.InteractionCount++;
                _journal.Write("interaction", new Dictionary<string, object?>
                {
                    ["sessionId"] = SafeSummary.HashGuid(slot.Id),
                    ["index"] = slot.InteractionCount,
                    ["interaction"] = SafeSummary.Interaction(interaction),
                });
            }
        }
        catch (Exception ex)
        {
            _journal.Write("interaction.read.failed", Error(ex));
        }
    }

    private void OnActiveInteractionOffered(
        SessionSlot slot,
        CopilotSessionParticipant participant,
        CopilotCorrelationId requestId,
        CopilotMessageId messageId)
    {
        _journal.Write("session.activeInteraction.offered", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(slot.Id),
            ["participant"] = SafeSummary.Unknown(participant),
            ["requestId"] = SafeSummary.Hash(requestId.ToString()),
            ["messageId"] = SafeSummary.Hash(messageId.ToString()),
        });
    }

    private static Dictionary<string, object?> Error(Exception exception)
    {
        return new Dictionary<string, object?>
        {
            ["type"] = exception.GetType().FullName,
            ["message"] = SafeSummary.Text(exception.Message),
            ["messageText"] = exception.Message,
            ["hresult"] = exception.HResult,
        };
    }

    private sealed class StatusObserver : IObserver<CopilotSessionStatus>
    {
        private readonly ProbeRuntime _runtime;
        private readonly SessionSlot _slot;

        public StatusObserver(ProbeRuntime runtime, SessionSlot slot)
        {
            _runtime = runtime;
            _slot = slot;
        }

        public void OnNext(CopilotSessionStatus value)
        {
            _runtime.OnStatus(_slot, value);
        }

        public void OnError(Exception error)
        {
            _runtime._journal.Write("session.status.error", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(_slot.Id),
                ["error"] = Error(error),
            });
        }

        public void OnCompleted()
        {
            _runtime._journal.Write("session.status.completed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(_slot.Id),
            });
        }
    }

    private sealed class InteractionObserver : IObserver<CopilotCollectionChangedArgs<CopilotInteraction>>
    {
        private readonly ProbeRuntime _runtime;
        private readonly SessionSlot _slot;

        public InteractionObserver(ProbeRuntime runtime, SessionSlot slot)
        {
            _runtime = runtime;
            _slot = slot;
        }

        public void OnNext(CopilotCollectionChangedArgs<CopilotInteraction> value)
        {
            _runtime.OnInteractionsChanged(_slot, value);
        }

        public void OnError(Exception error)
        {
            _runtime._journal.Write("session.interactions.error", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(_slot.Id),
                ["error"] = Error(error),
            });
        }

        public void OnCompleted()
        {
            _runtime._journal.Write("session.interactions.completed", new Dictionary<string, object?>
            {
                ["sessionId"] = SafeSummary.HashGuid(_slot.Id),
            });
        }
    }

    private sealed class ActiveInteractionListener : ICopilotActiveInteractionListener
    {
        private readonly ProbeRuntime _runtime;
        private readonly SessionSlot _slot;

        public ActiveInteractionListener(ProbeRuntime runtime, SessionSlot slot)
        {
            _runtime = runtime;
            _slot = slot;
        }

        public ValueTask<CopilotActiveInteractionContext?> OfferActiveInteractionAsync(
            CopilotSessionParticipant participant,
            CopilotCorrelationId requestId,
            CopilotMessageId messageId,
            CancellationToken cancellationToken)
        {
            _runtime.OnActiveInteractionOffered(_slot, participant, requestId, messageId);
            return new ValueTask<CopilotActiveInteractionContext?>((CopilotActiveInteractionContext?)null);
        }

        public void Dispose()
        {
        }
    }

    private sealed class SessionSlot : IDisposable
    {
        public SessionSlot(Guid id)
        {
            Id = id;
        }

        public Guid Id { get; }

        public CopilotSessionId? SessionId { get; set; }

        public CopilotThread? Thread { get; set; }

        public List<CopilotThread> ExtraThreads { get; } = new();

        public ICopilotSession? Session { get; set; }

        public bool OwnsSession { get; set; }

        public IDisposable? StatusSubscription { get; set; }

        public IDisposable? InteractionsSubscription { get; set; }

        public IDisposable? ActiveListenerSubscription { get; set; }

        public bool SubscriptionsStarted { get; set; }

        public int InteractionCount { get; set; }

        public DateTime LastSeenUtc { get; set; }

        public void Dispose()
        {
            try
            {
                StatusSubscription?.Dispose();
            }
            catch
            {
            }

            try
            {
                InteractionsSubscription?.Dispose();
            }
            catch
            {
            }

            try
            {
                ActiveListenerSubscription?.Dispose();
            }
            catch
            {
            }

            StatusSubscription = null;
            InteractionsSubscription = null;
            ActiveListenerSubscription = null;

            if (Session is not null && OwnsSession)
            {
                try
                {
                    Session.Dispose();
                }
                catch
                {
                }
            }

            Session = null;

            if (Thread is not null)
            {
                try
                {
                    Thread.Dispose();
                }
                catch
                {
                }
            }

            Thread = null;

            foreach (var extraThread in ExtraThreads)
            {
                try
                {
                    extraThread.Dispose();
                }
                catch
                {
                }
            }

            ExtraThreads.Clear();
        }
    }
}