namespace CopilotStatusNotifier;

internal enum CopilotActivity
{
    Idle,
    Busy,
    WaitingForAnswer,
    WaitingForPermission,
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
    public CopilotTerminalEventArgs(CopilotTerminalOutcome outcome)
    {
        Outcome = outcome;
    }

    public CopilotTerminalOutcome Outcome { get; }
}

internal sealed class CopilotStateMachine
{
    private static readonly TimeSpan DefaultPermissionGracePeriod = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan DefaultIdleWithoutCompletionTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan DefaultErrorConfirmationDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultAbortConfirmationDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultStaleSessionTimeout = TimeSpan.FromMinutes(30);

    private readonly Dictionary<string, SessionState> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _toolCallSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _permissionSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _permissionGracePeriod;
    private readonly TimeSpan _idleWithoutCompletionTimeout;
    private readonly TimeSpan _errorConfirmationDelay;
    private readonly TimeSpan _abortConfirmationDelay;
    private readonly TimeSpan _staleSessionTimeout;

    public CopilotStateMachine(
        TimeSpan? permissionGracePeriod = null,
        TimeSpan? idleWithoutCompletionTimeout = null,
        TimeSpan? errorConfirmationDelay = null,
        TimeSpan? abortConfirmationDelay = null,
        TimeSpan? staleSessionTimeout = null)
    {
        _permissionGracePeriod = permissionGracePeriod ?? DefaultPermissionGracePeriod;
        _idleWithoutCompletionTimeout = idleWithoutCompletionTimeout ?? DefaultIdleWithoutCompletionTimeout;
        _errorConfirmationDelay = errorConfirmationDelay ?? DefaultErrorConfirmationDelay;
        _abortConfirmationDelay = abortConfirmationDelay ?? DefaultAbortConfirmationDelay;
        _staleSessionTimeout = staleSessionTimeout ?? DefaultStaleSessionTimeout;
    }

    public event EventHandler<CopilotTerminalEventArgs> TerminalReached;

    public void Process(CopilotEvent copilotEvent, bool isForeground)
    {
        if (copilotEvent == null)
        {
            return;
        }

        switch (copilotEvent.Kind)
        {
            case CopilotEventKind.SendStarted:
                HandleSendStarted(copilotEvent);
                break;
            case CopilotEventKind.SendCompleted:
                HandleSendCompleted(copilotEvent, isForeground);
                break;
            case CopilotEventKind.SendFailed:
                HandleSendFailed(copilotEvent, isForeground);
                break;
            case CopilotEventKind.SessionAborted:
                HandleSessionAborted(copilotEvent, isForeground);
                break;
            case CopilotEventKind.AbortObserved:
                HandleAbortObserved(copilotEvent);
                break;
            case CopilotEventKind.ToolStarted:
                HandleToolStarted(copilotEvent);
                break;
            case CopilotEventKind.ToolCompleted:
                HandleToolCompleted(copilotEvent);
                break;
            case CopilotEventKind.QuestionsAsked:
                HandleQuestionsAsked(copilotEvent);
                break;
            case CopilotEventKind.AskQuestionCompleted:
                HandleAskQuestionCompleted(copilotEvent);
                break;
            case CopilotEventKind.PermissionRequested:
                HandlePermissionRequested(copilotEvent);
                break;
            case CopilotEventKind.PermissionCompleted:
                HandlePermissionCompleted(copilotEvent);
                break;
            case CopilotEventKind.ExitPlanModeRequested:
                HandleExitPlanModeRequested(copilotEvent);
                break;
            case CopilotEventKind.ExitPlanModeCompleted:
                HandleExitPlanModeCompleted(copilotEvent);
                break;
            case CopilotEventKind.ModelCallFailed:
                HandleModelCallFailed(copilotEvent);
                break;
            case CopilotEventKind.AssistantTurnRetry:
                HandleAssistantTurnRetry(copilotEvent);
                break;
            case CopilotEventKind.ErrorObserved:
            case CopilotEventKind.SessionError:
                HandleErrorObserved(copilotEvent);
                break;
            case CopilotEventKind.SessionIdle:
            case CopilotEventKind.AssistantIdle:
                HandleIdle(copilotEvent);
                break;
        }
    }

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

            if (session.IdleSince.HasValue &&
                !HasPendingWait(session, now) &&
                now - session.IdleSince.Value >= _idleWithoutCompletionTimeout)
            {
                RemoveSession(session);
                continue;
            }

            if (!HasPendingWait(session, now) && now - session.LastActivity >= _staleSessionTimeout)
            {
                RemoveSession(session);
            }
        }
    }

    public CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now)
    {
        var activeSessions = _sessions.Values.Where(session => session.IsActive).ToList();
        if (activeSessions.Count > 0)
        {
            var activity = CopilotActivity.Busy;

            if (activeSessions.Any(session => HasPendingPermission(session, now) || HasPendingPlan(session, now)))
            {
                activity = CopilotActivity.WaitingForPermission;
            }
            else if (activeSessions.Any(HasWaitingQuestion))
            {
                activity = CopilotActivity.WaitingForAnswer;
            }

            return new CopilotStatusNotifierSnapshot(activity, activeSessions.Count, false, null);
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
        var terminalIds = _sessions.Values
            .Where(session => session.IsTerminal)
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

    public void Reset()
    {
        _sessions.Clear();
        _toolCallSessions.Clear();
        _permissionSessions.Clear();
    }

    private void HandleSendStarted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.SessionId))
        {
            return;
        }

        AcknowledgeTerminal();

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
        var session = ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.AbortPendingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleToolStarted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.ToolCallId))
        {
            return;
        }

        var session = ResolveSessionForToolCall(copilotEvent.ToolCallId);
        if (session == null)
        {
            return;
        }

        _toolCallSessions[copilotEvent.ToolCallId] = session.Id;
        session.ToolCalls.Add(copilotEvent.ToolCallId);
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.AbortPendingSince = null;

        if (string.Equals(copilotEvent.ToolName, "ask_question", StringComparison.Ordinal))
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
    }

    private void HandleToolCompleted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.ToolCallId))
        {
            return;
        }

        var session = ResolveSessionForToolCall(copilotEvent.ToolCallId);
        if (session == null)
        {
            return;
        }

        _toolCallSessions.Remove(copilotEvent.ToolCallId);
        session.ToolCalls.Remove(copilotEvent.ToolCallId);
        session.Questions.RemoveAll(question => question.ToolCallId == copilotEvent.ToolCallId);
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
        var session = ResolveSessionForToolCall(copilotEvent.ToolCallId);
        if (session == null)
        {
            return;
        }

        var question = session.Questions.LastOrDefault(
            candidate => string.Equals(candidate.ToolCallId, copilotEvent.ToolCallId, StringComparison.OrdinalIgnoreCase));

        if (question == null)
        {
            question = session.Questions.LastOrDefault(candidate => candidate.ToolCallId == null);
        }

        if (question != null)
        {
            question.IsCompleted = true;
            question.IsWaiting = false;
        }

        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandlePermissionRequested(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.RequestId))
        {
            return;
        }

        var session = ResolveSessionForToolCall(copilotEvent.ToolCallId);
        if (session == null)
        {
            return;
        }

        _permissionSessions[copilotEvent.RequestId] = session.Id;
        session.Permissions[copilotEvent.RequestId] = new PendingPermission(
            copilotEvent.RequestId,
            copilotEvent.Timestamp);
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandlePermissionCompleted(CopilotEvent copilotEvent)
    {
        if (string.IsNullOrEmpty(copilotEvent.RequestId))
        {
            return;
        }

        SessionState session = null;
        if (_permissionSessions.TryGetValue(copilotEvent.RequestId, out var sessionId))
        {
            _sessions.TryGetValue(sessionId, out session);
            _permissionSessions.Remove(copilotEvent.RequestId);
        }

        session ??= ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.Permissions.Remove(copilotEvent.RequestId);
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleExitPlanModeRequested(CopilotEvent copilotEvent)
    {
        var session = ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.PlanPending = true;
        session.PlanRequestedAt = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleExitPlanModeCompleted(CopilotEvent copilotEvent)
    {
        var session = ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.PlanPending = false;
        session.PlanRequestedAt = null;
        session.LastActivity = copilotEvent.Timestamp;
        session.IdleSince = null;
        session.ErrorPending = false;
        session.ErrorPendingSince = null;
        session.AbortPendingSince = null;
    }

    private void HandleModelCallFailed(CopilotEvent copilotEvent)
    {
        var session = ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.ErrorPending = true;
        session.ErrorPendingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleAssistantTurnRetry(CopilotEvent copilotEvent)
    {
        var session = ResolveSingleActiveSession();
        if (session == null)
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
        var session = ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.ErrorPending = true;
        session.ErrorPendingSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
    }

    private void HandleIdle(CopilotEvent copilotEvent)
    {
        var session = ResolveSingleActiveSession();
        if (session == null)
        {
            return;
        }

        session.IdleSince = copilotEvent.Timestamp;
        session.LastActivity = copilotEvent.Timestamp;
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
        session.PlanPending = false;
        session.Permissions.Clear();
        session.Questions.Clear();
        RemoveSessionMappings(session.Id);

        TerminalReached?.Invoke(this, new CopilotTerminalEventArgs(outcome));
    }

    private void RemoveSession(SessionState session)
    {
        _sessions.Remove(session.Id);
        RemoveSessionMappings(session.Id);
    }

    private void RemoveSessionMappings(string sessionId)
    {
        var toolCallIds = _toolCallSessions
            .Where(pair => string.Equals(pair.Value, sessionId, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .ToList();

        foreach (var toolCallId in toolCallIds)
        {
            _toolCallSessions.Remove(toolCallId);
        }

        var requestIds = _permissionSessions
            .Where(pair => string.Equals(pair.Value, sessionId, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .ToList();

        foreach (var requestId in requestIds)
        {
            _permissionSessions.Remove(requestId);
        }
    }

    private bool TryGetActiveSession(string sessionId, out SessionState session)
    {
        session = null;
        return !string.IsNullOrEmpty(sessionId) &&
               _sessions.TryGetValue(sessionId, out session) &&
               session.IsActive;
    }

    private SessionState ResolveSessionForToolCall(string toolCallId)
    {
        if (!string.IsNullOrEmpty(toolCallId) &&
            _toolCallSessions.TryGetValue(toolCallId, out var sessionId) &&
            _sessions.TryGetValue(sessionId, out var session) &&
            session.IsActive)
        {
            return session;
        }

        return ResolveSingleActiveSession();
    }

    private SessionState ResolveSingleActiveSession()
    {
        SessionState onlySession = null;
        foreach (var session in _sessions.Values)
        {
            if (!session.IsActive)
            {
                continue;
            }

            if (onlySession != null)
            {
                return null;
            }

            onlySession = session;
        }

        return onlySession;
    }

    private bool HasPendingWait(SessionState session, DateTimeOffset now)
        => HasPendingPermission(session, now) || HasPendingPlan(session, now) || HasWaitingQuestion(session);

    private bool HasPendingPermission(SessionState session, DateTimeOffset now)
        => session.Permissions.Values.Any(
            permission => now - permission.RequestedAt >= _permissionGracePeriod);

    private bool HasPendingPlan(SessionState session, DateTimeOffset now)
        => session.PlanPending &&
           session.PlanRequestedAt.HasValue &&
           now - session.PlanRequestedAt.Value >= _permissionGracePeriod;

    private static bool HasWaitingQuestion(SessionState session)
        => session.Questions.Any(question => question.IsWaiting && !question.IsCompleted);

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
        public bool PlanPending { get; set; }
        public DateTimeOffset? PlanRequestedAt { get; set; }
        public HashSet<string> ToolCalls { get; } = new(StringComparer.OrdinalIgnoreCase);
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
        public PendingPermission(string requestId, DateTimeOffset requestedAt)
        {
            RequestId = requestId;
            RequestedAt = requestedAt;
        }

        public string RequestId { get; }
        public DateTimeOffset RequestedAt { get; }
    }
}