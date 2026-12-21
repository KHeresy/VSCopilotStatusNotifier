namespace CopilotStatusNotifier;

internal static class CopilotStateCoreEventAdapter
{
    public static CopilotStateCoreEvent FromCopilotEvent(CopilotEvent source, bool isForeground)
    {
        if (source == null)
        {
            return null;
        }

        return new CopilotStateCoreEvent(
            source.Kind,
            source.Timestamp,
            isForeground,
            source.SessionId,
            source.ToolCallId,
            source.ToolName,
            source.RequestId,
            source.PermissionKind,
            source.Result,
            source.Success,
            source.Count,
            source.BoundaryId,
            source.EventId,
            source.ParentId,
            source.EventName,
            source.IsEphemeral,
            source.IsUserActionWait,
            source.Origin);
    }

    public static CopilotEvent ToCopilotEvent(CopilotStateCoreEvent source)
    {
        if (source == null)
        {
            return null;
        }

        return new CopilotEvent(
            source.Kind,
            source.Timestamp,
            sessionId: source.SessionId,
            toolCallId: source.ToolCallId,
            toolName: source.ToolName,
            requestId: source.RequestId,
            permissionKind: source.PermissionKind,
            result: source.Result,
            success: source.Success,
            count: source.Count,
            boundaryId: source.BoundaryId,
            eventId: source.HasEnvelope ? source.EventId : null,
            parentId: source.HasEnvelope ? source.ParentId : null,
            eventName: source.EventName,
            isEphemeral: source.IsEphemeral,
            isUserActionWait: source.IsUserActionWait,
            origin: source.Origin);
    }
}

// The existing state machine remains the authoritative reducer during P2.
// This adapter only translates inputs and collects its ordered outputs.
internal sealed class CopilotStateCoreAdapter : ICopilotStateCore
{
    private readonly CopilotStateMachine _stateMachine;
    private readonly ICopilotClock _clock;
    private readonly List<CopilotStateCoreOutput> _outputs = new();
    private bool _disposed;

    public CopilotStateCoreAdapter(CopilotStateMachine stateMachine, ICopilotClock clock = null)
    {
        _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
        _clock = clock ?? SystemCopilotClock.Instance;
        _stateMachine.TerminalReached += OnTerminalReached;
        _stateMachine.Diagnostic += OnDiagnostic;
    }

    public CopilotEventPhase Phase => _stateMachine.Phase;
    public int QuarantinedEventCount => _stateMachine.QuarantinedEventCount;
    public int HistoryImportedEventCount => _stateMachine.HistoryImportedEventCount;
    public int ReplayImportedEventCount => _stateMachine.ReplayImportedEventCount;

    public void BeginPoll()
        => _stateMachine.BeginPoll();

    public CopilotStateCoreTransition Process(CopilotStateCoreEvent input)
    {
        ThrowIfDisposed();
        var now = _clock.Now;
        return Capture(
            now,
            () => _stateMachine.Process(
                CopilotStateCoreEventAdapter.ToCopilotEvent(input),
                input?.IsForeground ?? false));
    }

    public CopilotStateCoreTransition Tick(CopilotStateCoreTick input)
    {
        ThrowIfDisposed();
        return Capture(
            input.Now,
            () => _stateMachine.Tick(input.Now, input.IsForeground));
    }

    public CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now)
    {
        ThrowIfDisposed();
        return _stateMachine.GetSnapshot(now);
    }

    public void AcknowledgeTerminal()
    {
        ThrowIfDisposed();
        _stateMachine.AcknowledgeTerminal();
    }

    public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
    {
        ThrowIfDisposed();
        _stateMachine.AcknowledgeTerminal(now, minimumAge);
    }

    public void Reset()
    {
        ThrowIfDisposed();
        _outputs.Clear();
        _stateMachine.Reset();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stateMachine.TerminalReached -= OnTerminalReached;
        _stateMachine.Diagnostic -= OnDiagnostic;
        _outputs.Clear();
    }

    private CopilotStateCoreTransition Capture(DateTimeOffset now, Action action)
    {
        _outputs.Clear();
        try
        {
            action();
            return new CopilotStateCoreTransition(_stateMachine.GetSnapshot(now), _outputs);
        }
        finally
        {
            _outputs.Clear();
        }
    }

    private void OnTerminalReached(object sender, CopilotTerminalEventArgs e)
        => _outputs.Add(CopilotStateCoreOutput.ForTerminal(e));

    private void OnDiagnostic(object sender, CopilotDiagnosticEventArgs e)
        => _outputs.Add(CopilotStateCoreOutput.ForDiagnostic(e));

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(CopilotStateCoreAdapter));
        }
    }
}
