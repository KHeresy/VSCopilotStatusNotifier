namespace CopilotStatusNotifier;

internal enum CopilotEventKind
{
    SendStarted,
    SendCompleted,
    SendFailed,
    SessionAborted,
    AbortObserved,
    ToolStarted,
    ToolCompleted,
    QuestionsAsked,
    AskQuestionCompleted,
    PermissionRequested,
    PermissionCompleted,
    ExitPlanModeRequested,
    ExitPlanModeCompleted,
    ModelCallFailed,
    AssistantTurnRetry,
    ErrorObserved,
    SessionError,
    SessionIdle,
    AssistantIdle,
}

internal sealed class CopilotEvent
{
    private CopilotEvent(
        CopilotEventKind kind,
        DateTimeOffset timestamp,
        string sessionId = null,
        string toolCallId = null,
        string toolName = null,
        string requestId = null,
        string permissionKind = null,
        string result = null,
        bool? success = null)
    {
        Kind = kind;
        Timestamp = timestamp;
        SessionId = sessionId;
        ToolCallId = toolCallId;
        ToolName = toolName;
        RequestId = requestId;
        PermissionKind = permissionKind;
        Result = result;
        Success = success;
    }

    public CopilotEventKind Kind { get; }
    public DateTimeOffset Timestamp { get; }
    public string SessionId { get; }
    public string ToolCallId { get; }
    public string ToolName { get; }
    public string RequestId { get; }
    public string PermissionKind { get; }
    public string Result { get; }
    public bool? Success { get; }

    public static CopilotEvent ForSession(CopilotEventKind kind, DateTimeOffset timestamp, string sessionId)
        => new(kind, timestamp, sessionId: sessionId);

    public static CopilotEvent ForToolStart(DateTimeOffset timestamp, string toolCallId, string toolName)
        => new(CopilotEventKind.ToolStarted, timestamp, toolCallId: toolCallId, toolName: toolName);

    public static CopilotEvent ForToolComplete(DateTimeOffset timestamp, string toolCallId, bool success)
        => new(CopilotEventKind.ToolCompleted, timestamp, toolCallId: toolCallId, success: success);

    public static CopilotEvent ForQuestionsAsked(DateTimeOffset timestamp, string sessionId)
        => new(CopilotEventKind.QuestionsAsked, timestamp, sessionId: sessionId);

    public static CopilotEvent ForAskQuestionComplete(DateTimeOffset timestamp, string toolCallId)
        => new(CopilotEventKind.AskQuestionCompleted, timestamp, toolCallId: toolCallId);

    public static CopilotEvent ForPermissionRequest(
        DateTimeOffset timestamp,
        string requestId,
        string permissionKind,
        string toolCallId)
        => new(
            CopilotEventKind.PermissionRequested,
            timestamp,
            requestId: requestId,
            permissionKind: permissionKind,
            toolCallId: toolCallId);

    public static CopilotEvent ForPermissionComplete(DateTimeOffset timestamp, string requestId, string result)
        => new(CopilotEventKind.PermissionCompleted, timestamp, requestId: requestId, result: result);

    public static CopilotEvent Simple(CopilotEventKind kind, DateTimeOffset timestamp)
        => new(kind, timestamp);
}