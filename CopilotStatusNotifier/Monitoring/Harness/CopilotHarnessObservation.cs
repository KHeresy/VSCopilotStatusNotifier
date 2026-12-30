namespace CopilotStatusNotifier;

internal enum CopilotHarnessObservationKind
{
    SessionObserved,
    SessionRemoved,
    RespondingStarted,
    RespondingStopped,
    ActivityObserved,
    ResponseCompleted,
    ErrorObserved,
    SessionAborted,
    ToolStarted,
    ToolCompleted,
    PermissionRequested,
    PermissionCompleted,
    UserInputRequested,
    UserInputCompleted,
}

// De-identified observation contract. Implementations must not populate
// prompt, answer, tool argument, or other user-content fields.
internal sealed class CopilotHarnessObservation
{
    public CopilotHarnessObservationKind Kind { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string SessionId { get; set; }
    public string ToolCallId { get; set; }
    public string ToolName { get; set; }
    public ToolWaitKind WaitKind { get; set; }
    public string RequestId { get; set; }
    public string Result { get; set; }
    public bool? Success { get; set; }
    public bool IsReplacement { get; set; }
    public string SessionType { get; set; }
    public string ActivityKind { get; set; }
    public string ErrorKind { get; set; }
    public string ErrorCode { get; set; }
    public int? StatusCode { get; set; }
    public string ExceptionType { get; set; }
}

internal sealed class CopilotHarnessObservationEventArgs : EventArgs
{
    public CopilotHarnessObservationEventArgs(CopilotHarnessObservation observation)
    {
        Observation = observation ?? throw new ArgumentNullException(nameof(observation));
    }

    public CopilotHarnessObservation Observation { get; }
}

internal interface ICopilotHarnessObservationSource : IDisposable
{
    event EventHandler<CopilotHarnessObservationEventArgs> ObservationReceived;
    event EventHandler<CopilotSourceStatus> StatusChanged;

    void Start();
    void Stop();
}