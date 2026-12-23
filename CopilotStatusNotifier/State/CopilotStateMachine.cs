namespace CopilotStatusNotifier;

internal enum CopilotActivity
{
    Idle,
    Busy,
    WaitingForAnswer,
    WaitingForPermission,
    WaitingForAction,
    Succeeded,
    Cancelled,
    Failed,
}

internal enum CopilotTerminalOutcome
{
    None,
    Succeeded,
    Cancelled,
    Failed,
}

internal sealed class CopilotStatusNotifierSnapshot
{
    public CopilotStatusNotifierSnapshot(
        CopilotActivity activity,
        int activeSessionCount,
        bool hasUnacknowledgedTerminal,
        DateTimeOffset? terminalSince)
    {
        Activity = activity;
        ActiveSessionCount = activeSessionCount;
        HasUnacknowledgedTerminal = hasUnacknowledgedTerminal;
        TerminalSince = terminalSince;
    }

    public CopilotActivity Activity { get; }
    public int ActiveSessionCount { get; }
    public bool HasUnacknowledgedTerminal { get; }
    public DateTimeOffset? TerminalSince { get; }
}

internal sealed class CopilotTerminalEventArgs : EventArgs
{
    public CopilotTerminalEventArgs(
        CopilotTerminalOutcome outcome,
        string sessionId = null,
        bool isForeground = false)
    {
        Outcome = outcome;
        SessionId = sessionId;
        IsForeground = isForeground;
    }

    public CopilotTerminalOutcome Outcome { get; }
    public string SessionId { get; }
    public bool IsForeground { get; }
}

internal sealed class CopilotDiagnosticEventArgs : EventArgs
{
    public CopilotDiagnosticEventArgs(string area, string message)
    {
        Area = area;
        Message = message;
    }

    public string Area { get; }
    public string Message { get; }
}

internal sealed class CopilotStateMachine
{
    private static readonly TimeSpan DefaultPermissionGracePeriod = TimeSpan.FromSeconds(1);
    private const int DefaultPermissionConfirmationPolls = 4;
    private static readonly TimeSpan DefaultPermissionDenialAbortWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultIdleWithoutCompletionTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan DefaultErrorConfirmationDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultAbortConfirmationDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultStaleSessionTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DefaultSendLivenessTimeout = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, SessionState> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly CopilotAttributionResolver _resolver = new();
    private readonly CopilotEventIndex _replayWorkIndex = new();
    private readonly CopilotEventPhaseTracker _phase = new();
    private readonly CopilotHistoryImporter _history = new();
    private readonly ICopilotClock _clock;
    private readonly TimeSpan _permissionGracePeriod;
    private readonly int _permissionConfirmationPolls;
    private readonly TimeSpan _permissionDenialAbortWindow;
    private readonly TimeSpan _idleWithoutCompletionTimeout;
    private readonly TimeSpan _errorConfirmationDelay;
    private readonly TimeSpan _abortConfirmationDelay;
    private readonly TimeSpan _staleSessionTimeout;
    private readonly TimeSpan _sendLivenessTimeout;
    private long _pollSequence;

    public CopilotStateMachine(
        TimeSpan? permissionGracePeriod = null,
        TimeSpan? idleWithoutCompletionTimeout = null,
        TimeSpan? errorConfirmationDelay = null,
        TimeSpan? abortConfirmationDelay = null,
        TimeSpan? staleSessionTimeout = null,
        TimeSpan? sendLivenessTimeout = null,
        int? permissionConfirmationPolls = null,
        TimeSpan? permissionDenialAbortWindow = null,
        ICopilotClock clock = null)
    {
        _clock = clock ?? SystemCopilotClock.Instance;
        _permissionGracePeriod = permissionGracePeriod ?? DefaultPermissionGracePeriod;
        _permissionConfirmationPolls = Math.Max(0, permissionConfirmationPolls ?? DefaultPermissionConfirmationPolls);
        _permissionDenialAbortWindow = permissionDenialAbortWindow ?? DefaultPermissionDenialAbortWindow;
        _idleWithoutCompletionTimeout = idleWithoutCompletionTimeout ?? DefaultIdleWithoutCompletionTimeout;
        _errorConfirmationDelay = errorConfirmationDelay ?? DefaultErrorConfirmationDelay;
        _abortConfirmationDelay = abortConfirmationDelay ?? DefaultAbortConfirmationDelay;
        _staleSessionTimeout = staleSessionTimeout ?? DefaultStaleSessionTimeout;
        _sendLivenessTimeout = sendLivenessTimeout ?? DefaultSendLivenessTimeout;
    }

    public event EventHandler<CopilotTerminalEventArgs> TerminalReached;
    public event EventHandler<CopilotDiagnosticEventArgs> Diagnostic;

    public CopilotEventPhase Phase => _phase.Phase;
    public int QuarantinedEventCount { get; private set; }
    public int HistoryImportedEventCount => _history.TotalImported;
    public int ReplayImportedEventCount { get; private set; }

    public void BeginPoll()
    {
        _pollSequence++;
    }

    public void Process(CopilotEvent copilotEvent, bool isForeground)
    {
        if (copilotEvent == null)
        {
            return;
        }

        switch (copilotEvent.Kind)
        {
            case CopilotEventKind.SessionOpened:
            case CopilotEventKind.HydratingSession:
            case CopilotEventKind.RestoreResuming:
                _resolver.SetRootContext(copilotEvent.SessionId);
                EmitDiagnostic(
                    "Session",
                    $"{copilotEvent.Kind}; session={ShortId(copilotEvent.SessionId)}");
                return;

            case CopilotEventKind.Reload:
                _resolver.SetRootContext(copilotEvent.SessionId);
                if (_phase.IsReplaying)
                {
                    EndReplay("reload");
                }

                EmitDiagnostic("Reload", $"session={ShortId(copilotEvent.SessionId)}");
                return;

            case CopilotEventKind.ReplayStarted:
                StartReplay(copilotEvent);
                return;

            case CopilotEventKind.SilentResume:
                _resolver.SetRootContext(copilotEvent.SessionId);
                if (_phase.IsReplaying)
                {
                    EndReplay("silent resume");
                }

                EmitDiagnostic("Restore", $"SilentResume; session={ShortId(copilotEvent.SessionId)}");
                return;

            case CopilotEventKind.SessionRewindTo:
                EmitDiagnostic("Rewind", $"boundary={ShortId(copilotEvent.BoundaryId)}");
                return;

            case CopilotEventKind.SnapshotRewindRemoved:
                EmitDiagnostic(
                    "Rewind",
                    $"removedEntries={copilotEvent.Count}; boundary={ShortId(copilotEvent.BoundaryId)}");
                return;

            case CopilotEventKind.RestoreTruncated:
                if (_phase.IsReplaying)
                {
                    EndReplay("rewind");
                }

                HandleRestoreTruncated(copilotEvent);
                return;

            case CopilotEventKind.SendStarted:
                if (_phase.IsReplaying)
                {
                    EndReplay("new send");
                }

                _resolver.SetRootContext(copilotEvent.SessionId);
                break;
        }

        var activeSessionIds = GetActiveSessionIds();
        var attribution = _resolver.Resolve(copilotEvent, activeSessionIds, _phase.IsReplaying ? _replayWorkIndex : null);
        if (!attribution.IsAttributed)
        {
            QuarantinedEventCount++;
            EmitDiagnostic(
                "Quarantine",
                $"kind={copilotEvent.Kind}; eventId={ShortId(copilotEvent.EventId)}; parent={ShortId(copilotEvent.ParentId)}; reason={attribution.Reason}");

            if (_phase.IsReplaying &&
                CopilotEventPhaseTracker.IsPersistedReplayEvent(copilotEvent) &&
                _phase.ConsumePersistedReplayEvent())
            {
                EndReplay("persisted event count reached");
            }

            return;
        }

        var resolvedEvent = copilotEvent.WithSession(attribution.SessionId);

        if (_phase.IsReplaying)
        {
            if (resolvedEvent.Kind == CopilotEventKind.ToolStarted)
            {
                _replayWorkIndex.RegisterToolCall(resolvedEvent.ToolCallId, attribution.SessionId);
            }
            else if (resolvedEvent.Kind == CopilotEventKind.PermissionRequested)
            {
                _replayWorkIndex.RegisterRequest(resolvedEvent.RequestId, attribution.SessionId);
            }

            _history.Import(resolvedEvent.WithOrigin(CopilotEventOrigin.Replay), attribution.SessionId);
            ReplayImportedEventCount++;
            if (CopilotEventPhaseTracker.IsPersistedReplayEvent(resolvedEvent) &&
                _phase.ConsumePersistedReplayEvent())
            {
                EndReplay("persisted event count reached");
            }

            return;
        }

        switch (resolvedEvent.Kind)
        {
            case CopilotEventKind.SessionStart:
            case CopilotEventKind.Envelope:
                return;
            case CopilotEventKind.ActivityObserved:
                HandleActivityObserved(resolvedEvent);
                return;
            case CopilotEventKind.SessionRewind:
                HandleSessionRewind(resolvedEvent);
                return;
            case CopilotEventKind.SendStarted:
                HandleSendStarted(resolvedEvent);
                break;
            case CopilotEventKind.SendCompleted:
                HandleSendCompleted(resolvedEvent, isForeground);
                break;
            case CopilotEventKind.SendFailed:
                HandleSendFailed(resolvedEvent, isForeground);
                break;
            case CopilotEventKind.SessionException:
                HandleSessionException(resolvedEvent, isForeground);
                break;
            case CopilotEventKind.SessionAborted:
                HandleSessionAborted(resolvedEvent, isForeground);
                break;
            case CopilotEventKind.AbortObserved:
                HandleAbortObserved(resolvedEvent);
                break;
            case CopilotEventKind.ToolStarted:
                HandleToolStarted(resolvedEvent);
                break;
            case CopilotEventKind.ToolCompleted:
                HandleToolCompleted(resolvedEvent);
                break;
            case CopilotEventKind.QuestionsAsked:
                HandleQuestionsAsked(resolvedEvent);
                break;
            case CopilotEventKind.AskQuestionCompleted:
                HandleAskQuestionCompleted(resolvedEvent);
                break;
            case CopilotEventKind.PermissionRequested:
                HandlePermissionRequested(resolvedEvent);
                break;
            case CopilotEventKind.PermissionCompleted:
                HandlePermissionCompleted(resolvedEvent);
                break;
            case CopilotEventKind.ExitPlanModeRequested:
                HandleExitPlanModeRequested(resolvedEvent);
                break;
            case CopilotEventKind.ExitPlanModeCompleted:
                HandleExitPlanModeCompleted(resolvedEvent);
                break;
            case CopilotEventKind.ModelCallFailed:
                HandleModelCallFailed(resolvedEvent);
                break;
            case CopilotEventKind.AssistantTurnRetry:
                HandleAssistantTurnRetry(resolvedEvent);
                break;
            case CopilotEventKind.ErrorObserved:
            case CopilotEventKind.SessionError:
                HandleErrorObserved(resolvedEvent);
                break;
            case CopilotEventKind.SessionIdle:
            case CopilotEventKind.AssistantIdle:
                HandleIdle(resolvedEvent);
                break;
        }
    }

    public void Tick(bool isForeground)
        => Tick(_clock.Now, isForeground);

    public void Tick(DateTimeOffset now, bool isForeground)
    {
        var sessions = _sessions.Values.ToList();
        foreach (var session in sessions)
        {
            if (!session.IsActive)
            {
                continue;
            }

            if (session.ErrorPending &&
                session.IdleSince.HasValue &&
                now - session.ErrorPendingSince.GetValueOrDefault(now) >= _errorConfirmationDelay &&
                now - session.IdleSince.Value >= _errorConfirmationDelay)
            {
                FinalizeSession(session, CopilotTerminalOutcome.Failed, isForeground, now);
                continue;
            }

            if (session.AbortPendingSince.HasValue &&
                session.IdleSince.HasValue &&
                now - session.AbortPendingSince.Value >= _abortConfirmationDelay &&
                now - session.IdleSince.Value >= _abortConfirmationDelay)
            {
                FinalizeSession(session, CopilotTerminalOutcome.Cancelled, isForeground, now);
                continue;
            }

            if (GetWaits(session, now) != Waits.None)
            {
                continue;
            }

            if (session.IdleSince.HasValue &&
                now - session.IdleSince.Value >= _idleWithoutCompletionTimeout)
            {
                EmitDiagnostic(
                    "SessionExpired",
                    $"session={ShortId(session.Id)}; reason=idle without completion");
                RemoveSession(session);
                continue;
            }

            if (now - session.LastActivity >= _sendLivenessTimeout)
            {
                EmitDiagnostic(
                    "SessionExpired",
                    $"session={ShortId(session.Id)}; reason=send liveness timeout");
                RemoveSession(session);
                continue;
            }

            if (now - session.LastActivity >= _staleSessionTimeout)
            {
                EmitDiagnostic("SessionExpired", $"session={ShortId(session.Id)}; reason=stale");
                RemoveSession(session);
            }
        }
    }

    public CopilotStatusNotifierSnapshot GetSnapshot()
        => GetSnapshot(_clock.Now);

    public CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now)
    {
        var activeSessions = _sessions.Values.Where(session => session.IsActive).ToList();
        if (activeSessions.Count > 0)
        {
            var waits = Waits.None;
            foreach (var session in activeSessions)
            {
                waits |= GetWaits(session, now);
            }

            return new CopilotStatusNotifierSnapshot(ProjectActivity(waits), activeSessions.Count, false, null);
        }

        var terminalSessions = _sessions.Values.Where(session => session.IsTerminal).ToList();
        if (terminalSessions.Count == 0)
        {
            return new CopilotStatusNotifierSnapshot(CopilotActivity.Idle, 0, false, null);
        }

        var terminalSince = terminalSessions.Max(session => session.TerminalSince);
        CopilotActivity terminalActivity;

        if (terminalSessions.Any(session => session.TerminalOutcome == CopilotTerminalOutcome.Failed))
        {
            terminalActivity = CopilotActivity.Failed;
        }
        else if (terminalSessions.Any(session => session.TerminalOutcome == CopilotTerminalOutcome.Cancelled))
        {
            terminalActivity = CopilotActivity.Cancelled;
        }
        else
        {
            terminalActivity = CopilotActivity.Succeeded;
        }

        return new CopilotStatusNotifierSnapshot(terminalActivity, 0, true, terminalSince);
    }

    public void AcknowledgeTerminal()
    {
        RemoveTerminalSessions(_ => true);
    }

    public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
    {
        RemoveTerminalSessions(session => now - session.TerminalSince >= minimumAge);
    }

    public void Reset()
    {
        _sessions.Clear();
        _resolver.Reset();
        _replayWorkIndex.Clear();
        _phase.Reset();
        _history.Reset();
        QuarantinedEventCount = 0;
        ReplayImportedEventCount = 0;
    }

    private void StartReplay(CopilotEvent copilotEvent)
    {
        if (_phase.IsReplaying)
        {
            EndReplay("new replay scope");
        }

        var sessionId = _resolver.RootContextSession;
        if (copilotEvent.Count <= 0)
        {
            EmitDiagnostic("Replay", $"ignored empty replay; session={ShortId(sessionId)}; count={copilotEvent.Count}");
            return;
        }

        _phase.StartReplay(sessionId, copilotEvent.Count);
        ReplayImportedEventCount = 0;
        EmitDiagnostic("Replay", $"started; session={ShortId(sessionId)}; count={copilotEvent.Count}");
    }

    private void EndReplay(string reason)
    {
        if (!_phase.IsReplaying)
        {
            return;
        }

        var sessionId = _phase.ReplaySessionId;
        var imported = ReplayImportedEventCount;
        _phase.EndReplay();
        _replayWorkIndex.Clear();
        EmitDiagnostic(
            "Replay",
            $"ended; session={ShortId(sessionId)}; imported={imported}; reason={reason}");
    }

    private void HandleRestoreTruncated(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.SessionId))
        {
            EmitDiagnostic("Rewind", $"truncated events without session; count={copilotEvent.Count}");
            return;
        }

        ResetSession(copilotEvent.SessionId);
        _history.ResetSession(copilotEvent.SessionId);
        EmitDiagnostic(
            "Rewind",
            $"session={ShortId(copilotEvent.SessionId)}; truncated={copilotEvent.Count}; state reset");
    }

    private void HandleSessionRewind(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.SessionId))
        {
            return;
        }

        ResetSession(copilotEvent.SessionId);
        _history.ResetSession(copilotEvent.SessionId);
        EmitDiagnostic("Rewind", $"session={ShortId(copilotEvent.SessionId)}; state reset");
    }

    private void ResetSession(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return;
        }

        if (_sessions.TryGetValue(sessionId, out _))
        {
            _sessions.Remove(sessionId);
        }

        _resolver.Index.RemoveSessionMappings(sessionId);
    }

    private void HandleSendStarted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.SessionId))
        {
            return;
        }

        RemoveTerminalSessions(_ => true);

        if (_sessions.TryGetValue(copilotEvent.SessionId, out var existing))
        {
            RemoveSession(existing);
        }

        _sessions[copilotEvent.SessionId] = new SessionState(copilotEvent.SessionId, copilotEvent.Timestamp);
    }

    private void HandleSendCompleted(CopilotEvent copilotEvent, bool isForeground)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        // A completion can arrive in the same poll as the failure that ended the turn,
        // before Tick has had a chance to confirm it. Pending errors and aborts win.
        var outcome = CopilotTerminalOutcome.Succeeded;
        if (session.ErrorPending)
        {
            outcome = CopilotTerminalOutcome.Failed;
        }
        else if (session.AbortPendingSince.HasValue)
        {
            outcome = CopilotTerminalOutcome.Cancelled;
        }

        FinalizeSession(session, outcome, isForeground, copilotEvent.Timestamp);
    }

    private void HandleSendFailed(CopilotEvent copilotEvent, bool isForeground)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        FinalizeSession(session, CopilotTerminalOutcome.Failed, isForeground, copilotEvent.Timestamp);
    }

    private void HandleSessionException(CopilotEvent copilotEvent, bool isForeground)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        FinalizeSession(session, CopilotTerminalOutcome.Failed, isForeground, copilotEvent.Timestamp);
    }

    private void HandleSessionAborted(CopilotEvent copilotEvent, bool isForeground)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        FinalizeSession(session, CopilotTerminalOutcome.Cancelled, isForeground, copilotEvent.Timestamp);
    }

    private void HandleAbortObserved(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        // Denying a shell permission emits an AbortEvent without "Aborting session";
        // it is a permission denial, not a user cancellation.
        if (session.PermissionDeniedSince.HasValue &&
            copilotEvent.Timestamp - session.PermissionDeniedSince.Value <= _permissionDenialAbortWindow)
        {
            return;
        }

        session.AbortPendingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleToolStarted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.ToolCallId) ||
            !TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        if (!session.ToolCalls.Add(copilotEvent.ToolCallId))
        {
            return;
        }

        _resolver.Index.RegisterToolCall(copilotEvent.ToolCallId, session.Id);
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.AbortPendingSince = null;
        session.PermissionDeniedSince = null;

        if (copilotEvent.Tool.WaitKind == ToolWaitKind.Answer)
        {
            var question = session.Questions.LastOrDefault(
                candidate => candidate.ToolCallId == null && !candidate.IsCompleted);
            if (question == null)
            {
                session.Questions.Add(new PendingQuestion(copilotEvent.ToolCallId));
            }
            else
            {
                question.ToolCallId = copilotEvent.ToolCallId;
            }
        }

        else if (copilotEvent.Tool.WaitKind == ToolWaitKind.UserAction)
        {
            session.UserActionWaits.Add(copilotEvent.ToolCallId);
        }
    }

    private void HandleToolCompleted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.ToolCallId))
        {
            return;
        }

        if (!TryGetActiveSession(copilotEvent.SessionId, out var session) ||
            !session.ToolCalls.Remove(copilotEvent.ToolCallId))
        {
            return;
        }

        _resolver.Index.RemoveToolCall(copilotEvent.ToolCallId, copilotEvent.SessionId);
        session.UserActionWaits.Remove(copilotEvent.ToolCallId);
        session.Questions.RemoveAll(question => string.Equals(
            question.ToolCallId, copilotEvent.ToolCallId, StringComparison.OrdinalIgnoreCase));
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.AbortPendingSince = null;
    }

    private void HandleQuestionsAsked(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        var question = session.Questions.LastOrDefault(candidate => !candidate.IsWaiting && !candidate.IsCompleted);
        if (question == null)
        {
            question = new PendingQuestion(null);
            session.Questions.Add(question);
        }

        question.IsWaiting = true;
        question.WaitingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleAskQuestionCompleted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.ToolCallId) ||
            !TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        var question = session.Questions.LastOrDefault(
            candidate => string.Equals(candidate.ToolCallId, copilotEvent.ToolCallId, StringComparison.OrdinalIgnoreCase));

        if (question == null)
        {
            var pending = session.Questions.Where(candidate => !candidate.IsCompleted).ToArray();
            if (pending.Length == 1 && pending[0].ToolCallId == null)
            {
                question = pending[0];
            }
        }

        if (question == null)
        {
            return;
        }

        question.IsCompleted = true;
        question.IsWaiting = false;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandlePermissionRequested(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.RequestId) ||
            !TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        if (session.Permissions.ContainsKey(copilotEvent.RequestId))
        {
            return;
        }

        session.Permissions.Add(copilotEvent.RequestId, new PendingPermission(
            copilotEvent.RequestId,
            copilotEvent.Timestamp,
            _pollSequence));
        _resolver.Index.RegisterRequest(copilotEvent.RequestId, session.Id);
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
        session.PermissionDeniedSince = null;
    }

    private void HandlePermissionCompleted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.RequestId))
        {
            return;
        }

        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        if (IsPermissionDeniedResult(copilotEvent.Result))
        {
            session.PermissionDeniedSince = copilotEvent.Timestamp;
        }

        if (!session.Permissions.Remove(copilotEvent.RequestId))
        {
            return;
        }

        _resolver.Index.RemoveRequest(copilotEvent.RequestId, copilotEvent.SessionId);
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleExitPlanModeRequested(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.PlanPending = true;
        session.PlanRequestedAt = copilotEvent.Timestamp;
        session.PlanRequestedPoll = _pollSequence;
        session.PlanConfirmed = false;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleExitPlanModeCompleted(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.PlanPending = false;
        session.PlanRequestedPoll = 0;
        session.PlanRequestedAt = null;
        session.PlanConfirmed = false;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleModelCallFailed(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.ErrorPending = true;
        session.ErrorPendingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleAssistantTurnRetry(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
    }

    private void HandleErrorObserved(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.ErrorPending = true;
        session.ErrorPendingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleIdle(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.IdleSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleActivityObserved(CopilotEvent copilotEvent)
    {
        if (!TryGetActiveSession(copilotEvent.SessionId, out var session))
        {
            return;
        }

        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
    }

    private void FinalizeSession(
        SessionState session,
        CopilotTerminalOutcome outcome,
        bool isForeground,
        DateTimeOffset timestamp)
    {
        if (!session.IsActive)
        {
            return;
        }

        session.IsActive = false;
        session.IsTerminal = true;
        session.TerminalOutcome = outcome;
        session.TerminalSince = timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.AbortPendingSince = null;
        session.PermissionDeniedSince = null;
        session.PlanPending = false;
        session.PlanRequestedAt = null;
        session.PlanRequestedPoll = 0;
        session.Permissions.Clear();
        session.Questions.Clear();
        session.UserActionWaits.Clear();
        _resolver.Index.RemoveSessionMappings(session.Id);

        TerminalReached?.Invoke(
            this,
            new CopilotTerminalEventArgs(outcome, session.Id, isForeground));
    }

    private void RemoveSession(SessionState session)
    {
        _sessions.Remove(session.Id);
        _resolver.Index.RemoveSessionMappings(session.Id);
    }

    private void RemoveTerminalSessions(Func<SessionState, bool> predicate)
    {
        var terminalIds = _sessions.Values
            .Where(session => session.IsTerminal && predicate(session))
            .Select(session => session.Id)
            .ToList();

        foreach (var sessionId in terminalIds)
        {
            if (_sessions.TryGetValue(sessionId, out var session))
            {
                RemoveSession(session);
            }
        }
    }

    private bool TryGetActiveSession(string sessionId, out SessionState session)
    {
        session = null;
        return !string.IsNullOrEmpty(sessionId) &&
               _sessions.TryGetValue(sessionId, out session) &&
               session.IsActive;
    }

    private IReadOnlyList<string> GetActiveSessionIds()
        => _sessions.Values
            .Where(session => session.IsActive)
            .Select(session => session.Id)
            .ToList();

    [Flags]
    private enum Waits
    {
        None = 0,
        PermissionPending = 1,
        PermissionConfirmed = 2,
        Answer = 4,
        UserAction = 8,
    }

    private Waits GetWaits(SessionState session, DateTimeOffset now)
    {
        var waits = Waits.None;
        if (session.Permissions.Count > 0 || session.PlanPending)
        {
            // Pending permissions prevent expiry even before they are visible.
            waits |= UpdatePermissionWait(session, now) ? Waits.PermissionConfirmed : Waits.PermissionPending;
        }

        if (HasWaitingQuestion(session))
        {
            waits |= Waits.Answer;
        }

        if (session.UserActionWaits.Count > 0)
        {
            waits |= Waits.UserAction;
        }

        return waits;
    }

    private static CopilotActivity ProjectActivity(Waits waits)
        => waits switch
        {
            _ when (waits & Waits.PermissionConfirmed) != 0 => CopilotActivity.WaitingForPermission,
            _ when (waits & Waits.Answer) != 0 => CopilotActivity.WaitingForAnswer,
            _ when (waits & Waits.UserAction) != 0 => CopilotActivity.WaitingForAction,
            _ => CopilotActivity.Busy,
        };

    private bool UpdatePermissionWait(SessionState session, DateTimeOffset now)
    {
        // Output-pane writes can arrive in batches. Wait until this session has been
        // quiet for the grace period so a trailing auto-approval is not shown as a
        // user-blocking permission request. Once confirmed, a wait stays visible
        // until its request completes.
        var isQuiet = now - session.LastActivity >= _permissionGracePeriod;
        var anyConfirmed = false;

        foreach (var permission in session.Permissions.Values)
        {
            if (permission.IsConfirmed ||
                (isQuiet && IsPermissionConfirmed(permission.RequestedAt, permission.CreatedPoll, now)))
            {
                permission.IsConfirmed = true;
                anyConfirmed = true;
            }
        }

        if (session.PlanPending &&
            session.PlanRequestedAt.HasValue &&
            (session.PlanConfirmed ||
             (isQuiet && IsPermissionConfirmed(session.PlanRequestedAt.Value, session.PlanRequestedPoll, now))))
        {
            session.PlanConfirmed = true;
            anyConfirmed = true;
        }

        return anyConfirmed;
    }

    private bool IsPermissionConfirmed(DateTimeOffset requestedAt, long createdPoll, DateTimeOffset now)
        => _pollSequence - createdPoll >= _permissionConfirmationPolls &&
           now - requestedAt >= _permissionGracePeriod;

    private static bool IsPermissionDeniedResult(string result)
        => !string.IsNullOrEmpty(result) &&
           (result.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
            result.IndexOf("rejected", StringComparison.OrdinalIgnoreCase) >= 0);

    private static bool HasWaitingQuestion(SessionState session)
        => session.Questions.Any(question => question.IsWaiting && !question.IsCompleted);

    private void EmitDiagnostic(string area, string message)
    {
        Diagnostic?.Invoke(this, new CopilotDiagnosticEventArgs(area, message));
    }

    private static string ShortId(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "-";
        }

        return value.Length <= 8 ? value : value.Substring(0, 8);
    }

    private sealed class SessionState
    {
        public SessionState(string id, DateTimeOffset startedAt)
        {
            Id = id;
            StartedAt = startedAt;
            LastActivity = startedAt;
            IsActive = true;
        }

        public string Id { get; }
        public DateTimeOffset StartedAt { get; }
        public DateTimeOffset LastActivity { get; set; }
        public bool IsActive { get; set; }
        public bool IsTerminal { get; set; }
        public CopilotTerminalOutcome TerminalOutcome { get; set; }
        public DateTimeOffset TerminalSince { get; set; }
        public DateTimeOffset? IdleSince { get; set; }
        public bool ErrorPending { get; set; }
        public DateTimeOffset? ErrorPendingSince { get; set; }
        public DateTimeOffset? AbortPendingSince { get; set; }
        public DateTimeOffset? PermissionDeniedSince { get; set; }
        public bool PlanPending { get; set; }
        public DateTimeOffset? PlanRequestedAt { get; set; }
        public long PlanRequestedPoll { get; set; }
        public bool PlanConfirmed { get; set; }
        public HashSet<string> ToolCalls { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> UserActionWaits { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<PendingQuestion> Questions { get; } = new();
        public Dictionary<string, PendingPermission> Permissions { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class PendingQuestion
    {
        public PendingQuestion(string toolCallId)
        {
            ToolCallId = toolCallId;
        }

        public string ToolCallId { get; set; }
        public bool IsWaiting { get; set; }
        public bool IsCompleted { get; set; }
        public DateTimeOffset WaitingSince { get; set; }
    }

    private sealed class PendingPermission
    {
        public PendingPermission(string requestId, DateTimeOffset requestedAt, long createdPoll)
        {
            RequestId = requestId;
            RequestedAt = requestedAt;
            CreatedPoll = createdPoll;
        }

        public string RequestId { get; }
        public DateTimeOffset RequestedAt { get; }
        public long CreatedPoll { get; }
        public bool IsConfirmed { get; set; }
    }
}
