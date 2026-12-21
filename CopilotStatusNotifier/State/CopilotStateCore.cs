namespace CopilotStatusNotifier;

internal enum CopilotEventOrigin
{
    Live,
    Replay,
}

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
    SessionOpened,
    HydratingSession,
    RestoreResuming,
    Reload,
    ReplayStarted,
    SilentResume,
    SessionStart,
    SessionRewind,
    SessionRewindTo,
    SnapshotRewindRemoved,
    RestoreTruncated,
    ActivityObserved,
    Envelope,
}

internal enum CopilotEventPhase
{
    Live,
    Replay,
}

// Source adapters translate their own event representation into this immutable
// input. The core does not need to know about Output lines or parser objects.
internal sealed class CopilotStateCoreEvent
{
    public CopilotStateCoreEvent(
        CopilotEventKind kind,
        DateTimeOffset timestamp,
        bool isForeground = false,
        string sessionId = null,
        string toolCallId = null,
        string toolName = null,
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
        bool isUserActionWait = false,
        CopilotEventOrigin origin = CopilotEventOrigin.Live)
    {
        Kind = kind;
        Timestamp = timestamp;
        IsForeground = isForeground;
        SessionId = sessionId;
        ToolCallId = toolCallId;
        ToolName = toolName;
        RequestId = requestId;
        PermissionKind = permissionKind;
        Result = result;
        Success = success;
        Count = count;
        BoundaryId = boundaryId;
        EventId = eventId;
        ParentId = parentId;
        EventName = eventName;
        IsEphemeral = isEphemeral;
        IsUserActionWait = isUserActionWait;
        Origin = origin;
    }

    public CopilotEventKind Kind { get; }
    public DateTimeOffset Timestamp { get; }
    public bool IsForeground { get; }
    public string SessionId { get; }
    public string ToolCallId { get; }
    public string ToolName { get; }
    public bool IsUserActionWait { get; }
    public string RequestId { get; }
    public string PermissionKind { get; }
    public string Result { get; }
    public bool? Success { get; }
    public int Count { get; }
    public string BoundaryId { get; }
    public string EventId { get; }
    public string ParentId { get; }
    public string EventName { get; }
    public bool IsEphemeral { get; }
    public CopilotEventOrigin Origin { get; }
    public bool HasEnvelope => !string.IsNullOrEmpty(EventId);
}

internal readonly struct CopilotStateCoreTick
{
    public CopilotStateCoreTick(DateTimeOffset now, bool isForeground)
    {
        Now = now;
        IsForeground = isForeground;
    }

    public DateTimeOffset Now { get; }
    public bool IsForeground { get; }
}

internal enum CopilotStateCoreOutputKind
{
    Diagnostic,
    TerminalReached,
}

internal sealed class CopilotStateCoreOutput
{
    private CopilotStateCoreOutput(
        CopilotStateCoreOutputKind kind,
        CopilotDiagnosticEventArgs diagnostic,
        CopilotTerminalEventArgs terminal)
    {
        Kind = kind;
        Diagnostic = diagnostic;
        Terminal = terminal;
    }

    public CopilotStateCoreOutputKind Kind { get; }
    public CopilotDiagnosticEventArgs Diagnostic { get; }
    public CopilotTerminalEventArgs Terminal { get; }

    public static CopilotStateCoreOutput ForDiagnostic(CopilotDiagnosticEventArgs diagnostic)
        => new(CopilotStateCoreOutputKind.Diagnostic, diagnostic, null);

    public static CopilotStateCoreOutput ForTerminal(CopilotTerminalEventArgs terminal)
        => new(CopilotStateCoreOutputKind.TerminalReached, null, terminal);
}

// Outputs are ordered as observed from the legacy reducer. This preserves the
// boundary between state reduction and consumers such as logging and Toast.
internal sealed class CopilotStateCoreTransition
{
    public CopilotStateCoreTransition(
        CopilotStatusNotifierSnapshot snapshot,
        IReadOnlyList<CopilotStateCoreOutput> outputs)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        Outputs = outputs == null
            ? Array.Empty<CopilotStateCoreOutput>()
            : outputs.ToArray();
    }

    public CopilotStatusNotifierSnapshot Snapshot { get; }
    public IReadOnlyList<CopilotStateCoreOutput> Outputs { get; }
}

internal interface ICopilotStateCore : IDisposable
{
    CopilotEventPhase Phase { get; }
    int QuarantinedEventCount { get; }
    int HistoryImportedEventCount { get; }
    int ReplayImportedEventCount { get; }

    void BeginPoll();
    CopilotStateCoreTransition Process(CopilotStateCoreEvent input);
    CopilotStateCoreTransition Tick(CopilotStateCoreTick input);
    CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now);
    void AcknowledgeTerminal();
    void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge);
    void Reset();
}
