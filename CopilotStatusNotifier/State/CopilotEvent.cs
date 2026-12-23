namespace CopilotStatusNotifier;

internal enum ToolWaitKind { None, Answer, UserAction }

internal readonly struct CopilotToolCall
{
    public CopilotToolCall(string id, string name = null, ToolWaitKind waitKind = ToolWaitKind.None)
    {
        Id = id;
        Name = name;
        WaitKind = waitKind;
    }

    public string Id { get; }
    public string Name { get; }
    public ToolWaitKind WaitKind { get; }
}

internal sealed class CopilotEvent
{
    internal CopilotEvent(
        CopilotEventKind kind,
        DateTimeOffset timestamp,
        string sessionId = null,
        CopilotToolCall tool = default,
        string requestId = null,
        string permissionKind = null,
        string result = null,
        bool? success = null,
        int count = 0,
        string boundaryId = null,
        string eventId = null,
        string parentId = null,
        string eventName = null,
        bool isEphemeral = false,
        CopilotEventOrigin origin = CopilotEventOrigin.Live)
    {
        Kind = kind;
        Timestamp = timestamp;
        SessionId = sessionId;
        Tool = tool;
        RequestId = requestId;
        PermissionKind = permissionKind;
        Result = result;
        Success = success;
        Count = count;
        BoundaryId = boundaryId;
        _eventId = eventId;
        _parentId = parentId;
        _eventName = eventName;
        _isEphemeral = isEphemeral;
        Origin = origin;
    }

    public CopilotEventKind Kind { get; }
    public DateTimeOffset Timestamp { get; }
    public string SessionId { get; }
    public CopilotToolCall Tool { get; }
    public string ToolCallId => Tool.Id;
    public string ToolName => Tool.Name;
    public string RequestId { get; }
    public string PermissionKind { get; }
    public string Result { get; }
    public bool? Success { get; }
    public int Count { get; }
    public string BoundaryId { get; }
    public string EventId => _eventId;
    public string ParentId => _parentId;
    public string EventName => _eventName;
    public bool IsEphemeral => _isEphemeral;
    public CopilotEventOrigin Origin { get; }
    public bool HasEnvelope => !string.IsNullOrEmpty(_eventId);

    internal void AttachEnvelope(string eventId, string parentId, string eventName, bool isEphemeral)
    {
        if (string.IsNullOrEmpty(eventId))
        {
            return;
        }

        _eventId = eventId;
        _parentId = parentId;
        _eventName = eventName;
        _isEphemeral = isEphemeral;
    }

    private string _eventId;
    private string _parentId;
    private string _eventName;
    private bool _isEphemeral;

    public static CopilotEvent ForSession(CopilotEventKind kind, DateTimeOffset timestamp, string sessionId)
        => new(kind, timestamp, sessionId: sessionId);

    public static CopilotEvent ForToolStart(
        DateTimeOffset timestamp,
        string toolCallId,
        string toolName,
        ToolWaitKind waitKind = ToolWaitKind.None)
        => new(
            CopilotEventKind.ToolStarted,
            timestamp,
            tool: new CopilotToolCall(toolCallId, toolName, waitKind));

    public static CopilotEvent ForToolComplete(DateTimeOffset timestamp, string toolCallId, bool success)
        => new(CopilotEventKind.ToolCompleted, timestamp, tool: new CopilotToolCall(toolCallId), success: success);

    public static CopilotEvent ForQuestionsAsked(DateTimeOffset timestamp, string sessionId)
        => new(CopilotEventKind.QuestionsAsked, timestamp, sessionId: sessionId);

    public static CopilotEvent ForAskQuestionComplete(DateTimeOffset timestamp, string toolCallId)
        => new(CopilotEventKind.AskQuestionCompleted, timestamp, tool: new CopilotToolCall(toolCallId));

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
            tool: new CopilotToolCall(toolCallId));

    public static CopilotEvent ForPermissionSurfaced(
        DateTimeOffset timestamp,
        string brokerCallId,
        string toolName)
        => new(
            CopilotEventKind.PermissionRequested,
            timestamp,
            requestId: brokerCallId,
            permissionKind: toolName,
            tool: new CopilotToolCall(brokerCallId));

    public static CopilotEvent ForPermissionComplete(
        DateTimeOffset timestamp,
        string requestId,
        string result,
        string toolCallId = null)
        => new(
            CopilotEventKind.PermissionCompleted,
            timestamp,
            requestId: requestId,
            result: result,
            tool: new CopilotToolCall(toolCallId));

    public static CopilotEvent ForReplayStarted(DateTimeOffset timestamp, int count)
        => new(CopilotEventKind.ReplayStarted, timestamp, count: count);

    public static CopilotEvent ForRestoreTruncated(DateTimeOffset timestamp, string sessionId, int count)
        => new(CopilotEventKind.RestoreTruncated, timestamp, sessionId: sessionId, count: count);

    public static CopilotEvent ForRewindBoundary(DateTimeOffset timestamp, string boundaryId)
        => new(CopilotEventKind.SessionRewindTo, timestamp, boundaryId: boundaryId);

    public static CopilotEvent ForSnapshotRewindRemoved(DateTimeOffset timestamp, string boundaryId, int count)
        => new(CopilotEventKind.SnapshotRewindRemoved, timestamp, count: count, boundaryId: boundaryId);

    public static CopilotEvent ForEnvelope(DateTimeOffset timestamp)
        => new(CopilotEventKind.Envelope, timestamp);

    public static CopilotEvent Simple(CopilotEventKind kind, DateTimeOffset timestamp)
        => new(kind, timestamp);

    internal CopilotEvent WithSession(string sessionId)
    {
        if (string.Equals(SessionId, sessionId, StringComparison.Ordinal))
        {
            return this;
        }

        return new CopilotEvent(
            Kind,
            Timestamp,
            sessionId: sessionId,
            tool: Tool,
            requestId: RequestId,
            permissionKind: PermissionKind,
            result: Result,
            success: Success,
            count: Count,
            boundaryId: BoundaryId,
            eventId: HasEnvelope ? EventId : null,
            parentId: HasEnvelope ? ParentId : null,
            eventName: EventName,
            isEphemeral: IsEphemeral,
            origin: Origin);
    }

    internal CopilotEvent WithOrigin(CopilotEventOrigin origin)
    {
        if (Origin == origin)
        {
            return this;
        }

        return new CopilotEvent(
            Kind,
            Timestamp,
            sessionId: SessionId,
            tool: Tool,
            requestId: RequestId,
            permissionKind: PermissionKind,
            result: Result,
            success: Success,
            count: Count,
            boundaryId: BoundaryId,
            eventId: HasEnvelope ? EventId : null,
            parentId: HasEnvelope ? ParentId : null,
            eventName: EventName,
            isEphemeral: IsEphemeral,
            origin: origin);
    }
}
