namespace CopilotStatusNotifier;

internal enum CopilotSourceRole
{
    Primary,
    Shadow,
}

internal enum CopilotSourceStatus
{
    Available,
    Reset,
    Unavailable,
}

internal sealed class CopilotSourceEventsEventArgs : EventArgs
{
    public CopilotSourceEventsEventArgs(long generation, IReadOnlyList<CopilotEvent> events)
    {
        Generation = generation;
        Events = events ?? throw new ArgumentNullException(nameof(events));
    }

    public long Generation { get; }
    public IReadOnlyList<CopilotEvent> Events { get; }
}

internal sealed class CopilotSourceStatusEventArgs : EventArgs
{
    public CopilotSourceStatusEventArgs(long generation, CopilotSourceStatus status)
    {
        Generation = generation;
        Status = status;
    }

    public long Generation { get; }
    public CopilotSourceStatus Status { get; }
}

internal sealed class CopilotSourceTransitionEventArgs : EventArgs
{
    public CopilotSourceTransitionEventArgs(
        long generation,
        CopilotEvent copilotEvent,
        CopilotStateCoreTransition transition)
    {
        Generation = generation;
        Event = copilotEvent ?? throw new ArgumentNullException(nameof(copilotEvent));
        Transition = transition ?? throw new ArgumentNullException(nameof(transition));
    }

    public long Generation { get; }
    public CopilotEvent Event { get; }
    public CopilotStateCoreTransition Transition { get; }
}

internal interface ICopilotSourceAdapter : IDisposable
{
    event EventHandler<CopilotSourceEventsEventArgs> EventsReceived;
    event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

    CopilotSourceHealth Health { get; }

    void Start(long generation);
    void Poll(bool isForeground);
    bool ProcessStatus(long generation, CopilotSourceStatus status);
    void Stop();
}

internal interface ICopilotSourceCoordinator : IDisposable
{
    event EventHandler<CopilotSourceTransitionEventArgs> TransitionReceived;
    event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

    CopilotSourceRole Role { get; }
    CopilotSourceHealth Health { get; }
    long Generation { get; }
    bool IsRunning { get; }

    long Start();
    void Poll(bool isForeground);
    CopilotStateCoreTransition Tick(CopilotStateCoreTick input);
    CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now);
    void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge);
    void Stop();
}

internal sealed class CopilotPrimarySourceChangedEventArgs : EventArgs
{
    public CopilotPrimarySourceChangedEventArgs(
        CopilotPrimarySourceKind previous,
        CopilotPrimarySourceKind current,
        string reason)
    {
        Previous = previous;
        Current = current;
        Reason = reason ?? string.Empty;
    }

    public CopilotPrimarySourceKind Previous { get; }
    public CopilotPrimarySourceKind Current { get; }
    public string Reason { get; }
}
