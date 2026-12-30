namespace CopilotStatusNotifier;

// Converts de-identified Harness observations into the existing state-machine
// input contract. It keeps only correlation state; it never sees user content.
internal sealed class CopilotHarnessEventMapper
{
    private readonly Dictionary<string, SessionCorrelation> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<CopilotEvent> Map(CopilotHarnessObservation observation)
    {
        if (observation == null || string.IsNullOrEmpty(observation.SessionId))
        {
            return Array.Empty<CopilotEvent>();
        }

        var session = GetSession(observation.SessionId);
        var events = new List<CopilotEvent>();
        switch (observation.Kind)
        {
            case CopilotHarnessObservationKind.SessionObserved:
                if (observation.IsReplacement)
                {
                    if (session.HasActiveTurn)
                    {
                        events.Add(CopilotEvent.ForSession(
                            CopilotEventKind.SessionAborted,
                            observation.Timestamp,
                            observation.SessionId));
                    }

                    session.Reset();
                }

                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.SessionOpened,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.SessionRemoved:
                if (session.HasActiveTurn)
                {
                    events.Add(CopilotEvent.ForSession(
                        CopilotEventKind.SessionAborted,
                        observation.Timestamp,
                        observation.SessionId));
                }

                _sessions.Remove(observation.SessionId);
                break;

            case CopilotHarnessObservationKind.RespondingStarted:
                session.HasActiveTurn = true;
                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.SendStarted,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.RespondingStopped:
                session.HasActiveTurn = false;
                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.SessionIdle,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.ActivityObserved:
                session.HasActiveTurn = true;
                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.ActivityObserved,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.ResponseCompleted:
                session.HasActiveTurn = false;
                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.SendCompleted,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.ErrorObserved:
                session.HasActiveTurn = true;
                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.ErrorObserved,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.SessionAborted:
                session.HasActiveTurn = false;
                events.Add(CopilotEvent.ForSession(
                    CopilotEventKind.AbortObserved,
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.ToolStarted:
                if (string.IsNullOrEmpty(observation.ToolCallId) ||
                    !session.ActiveToolCalls.Add(observation.ToolCallId))
                {
                    break;
                }

                session.HasActiveTurn = true;
                if (IsAskQuestion(observation.ToolName))
                {
                    session.PendingAskQuestionToolCalls.Add(observation.ToolCallId);
                }

                events.Add(CopilotEvent.ForToolStart(
                    observation.Timestamp,
                    observation.ToolCallId,
                    observation.ToolName,
                    IsAskQuestion(observation.ToolName) ? ToolWaitKind.Answer : observation.WaitKind)
                    .WithSession(observation.SessionId));
                break;

            case CopilotHarnessObservationKind.ToolCompleted:
                if (string.IsNullOrEmpty(observation.ToolCallId) ||
                    !session.ActiveToolCalls.Remove(observation.ToolCallId))
                {
                    break;
                }

                session.PendingAskQuestionToolCalls.Remove(observation.ToolCallId);
                events.Add(CopilotEvent.ForToolComplete(
                    observation.Timestamp,
                    observation.ToolCallId,
                    observation.Success ?? string.Equals(observation.Result, "Succeeded", StringComparison.OrdinalIgnoreCase))
                    .WithSession(observation.SessionId));

                CompleteOrphanedSyntheticUserInputs(session, observation, events);

                if (string.Equals(observation.Result, "Abandoned", StringComparison.OrdinalIgnoreCase))
                {
                    session.HasActiveTurn = true;
                    events.Add(CopilotEvent.ForSession(
                        CopilotEventKind.AbortObserved,
                        observation.Timestamp,
                        observation.SessionId));
                }

                break;

            case CopilotHarnessObservationKind.PermissionRequested:
                if (string.IsNullOrEmpty(observation.RequestId) ||
                    !session.PendingPermissions.Add(observation.RequestId))
                {
                    break;
                }

                session.HasActiveTurn = true;
                events.Add(CopilotEvent.ForPermissionSurfaced(
                    observation.Timestamp,
                    observation.RequestId,
                    observation.ToolName)
                    .WithSession(observation.SessionId));
                break;

            case CopilotHarnessObservationKind.PermissionCompleted:
                if (string.IsNullOrEmpty(observation.RequestId) ||
                    !session.PendingPermissions.Remove(observation.RequestId))
                {
                    break;
                }

                events.Add(CopilotEvent.ForPermissionComplete(
                    observation.Timestamp,
                    observation.RequestId,
                    observation.Result,
                    observation.ToolCallId)
                    .WithSession(observation.SessionId));
                break;

            case CopilotHarnessObservationKind.UserInputRequested:
                if (string.IsNullOrEmpty(observation.RequestId) ||
                    session.PendingUserInputs.ContainsKey(observation.RequestId))
                {
                    break;
                }

                var toolCallId = ResolveUserInputToolCallId(session, observation);
                session.PendingUserInputs.Add(observation.RequestId, toolCallId);
                session.HasActiveTurn = true;
                if (!session.ActiveToolCalls.Contains(toolCallId))
                {
                    session.SyntheticUserInputTools.Add(observation.RequestId);
                    if (session.ActiveToolCalls.Count > 0)
                    {
                        session.SyntheticUserInputOwnerTools[observation.RequestId] =
                            new HashSet<string>(session.ActiveToolCalls, StringComparer.OrdinalIgnoreCase);
                    }

                    events.Add(CopilotEvent.ForToolStart(
                        observation.Timestamp,
                        toolCallId,
                        "ask_question",
                        ToolWaitKind.Answer)
                        .WithSession(observation.SessionId));
                }

                events.Add(CopilotEvent.ForQuestionsAsked(
                    observation.Timestamp,
                    observation.SessionId));
                break;

            case CopilotHarnessObservationKind.UserInputCompleted:
                if (string.IsNullOrEmpty(observation.RequestId) ||
                    !session.PendingUserInputs.TryGetValue(observation.RequestId, out var completedToolCallId))
                {
                    break;
                }

                session.PendingUserInputs.Remove(observation.RequestId);
                session.SyntheticUserInputOwnerTools.Remove(observation.RequestId);
                events.Add(CopilotEvent.ForAskQuestionComplete(
                    observation.Timestamp,
                    completedToolCallId)
                    .WithSession(observation.SessionId));
                if (session.SyntheticUserInputTools.Remove(observation.RequestId))
                {
                    events.Add(CopilotEvent.ForToolComplete(
                        observation.Timestamp,
                        completedToolCallId,
                        string.Equals(observation.Result, "Answered", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(observation.Result, "Accepted", StringComparison.OrdinalIgnoreCase))
                        .WithSession(observation.SessionId));
                }

                if (string.Equals(observation.Result, "Cancelled", StringComparison.OrdinalIgnoreCase))
                {
                    session.HasActiveTurn = true;
                    events.Add(CopilotEvent.ForSession(
                        CopilotEventKind.AbortObserved,
                        observation.Timestamp,
                        observation.SessionId));
                }

                break;
        }

        return events;
    }

    public void Reset()
        => _sessions.Clear();

    private SessionCorrelation GetSession(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var session))
        {
            session = new SessionCorrelation();
            _sessions.Add(sessionId, session);
        }

        return session;
    }

    private static string ResolveUserInputToolCallId(
        SessionCorrelation session,
        CopilotHarnessObservation observation)
    {
        if (!string.IsNullOrEmpty(observation.ToolCallId))
        {
            return observation.ToolCallId;
        }

        if (session.PendingAskQuestionToolCalls.Count > 0)
        {
            var toolCallId = session.PendingAskQuestionToolCalls[0];
            session.PendingAskQuestionToolCalls.RemoveAt(0);
            return toolCallId;
        }

        return "input:" + observation.RequestId;
    }

    private static bool IsAskQuestion(string toolName)
        => string.Equals(toolName, "ask_question", StringComparison.OrdinalIgnoreCase);

    private static void CompleteOrphanedSyntheticUserInputs(
        SessionCorrelation session,
        CopilotHarnessObservation observation,
        List<CopilotEvent> events)
    {
        if (session.SyntheticUserInputOwnerTools.Count == 0)
        {
            return;
        }

        List<string> orphanedRequestIds = null;
        foreach (var entry in session.SyntheticUserInputOwnerTools)
        {
            if (entry.Value.Remove(observation.ToolCallId) && entry.Value.Count == 0)
            {
                orphanedRequestIds ??= new List<string>();
                orphanedRequestIds.Add(entry.Key);
            }
        }

        if (orphanedRequestIds == null)
        {
            return;
        }

        foreach (var requestId in orphanedRequestIds)
        {
            session.SyntheticUserInputOwnerTools.Remove(requestId);
            session.SyntheticUserInputTools.Remove(requestId);
            if (!session.PendingUserInputs.TryGetValue(requestId, out var completedToolCallId))
            {
                continue;
            }

            session.PendingUserInputs.Remove(requestId);
            events.Add(CopilotEvent.ForAskQuestionComplete(
                observation.Timestamp,
                completedToolCallId)
                .WithSession(observation.SessionId));
            events.Add(CopilotEvent.ForToolComplete(
                observation.Timestamp,
                completedToolCallId,
                true)
                .WithSession(observation.SessionId));
        }
    }

    private sealed class SessionCorrelation
    {
        public bool HasActiveTurn { get; set; }
        public HashSet<string> ActiveToolCalls { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> PendingAskQuestionToolCalls { get; } = new();
        public HashSet<string> PendingPermissions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> PendingUserInputs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SyntheticUserInputTools { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, HashSet<string>> SyntheticUserInputOwnerTools { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Reset()
        {
            HasActiveTurn = false;
            ActiveToolCalls.Clear();
            PendingAskQuestionToolCalls.Clear();
            PendingPermissions.Clear();
            PendingUserInputs.Clear();
            SyntheticUserInputTools.Clear();
            SyntheticUserInputOwnerTools.Clear();
        }
    }
}