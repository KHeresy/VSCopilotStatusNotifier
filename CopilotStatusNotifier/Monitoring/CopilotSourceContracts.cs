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
    CopilotStateCoreTransition ProcessEvent(long generation, CopilotEvent copilotEvent);
    bool ProcessStatus(long generation, CopilotSourceStatus status);
    void Stop();
}
