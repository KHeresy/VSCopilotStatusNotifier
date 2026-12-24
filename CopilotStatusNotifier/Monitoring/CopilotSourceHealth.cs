namespace CopilotStatusNotifier;

internal enum CopilotSourceHealth
{
    Unknown,
    Healthy,
    Unavailable,
}

internal sealed class CopilotSourceHealthTracker
{
    public CopilotSourceHealth Health { get; private set; } = CopilotSourceHealth.Unknown;
    public int ResetCount { get; private set; }
    public DateTimeOffset? LastObservedAt { get; private set; }

    public void Reset()
    {
        Health = CopilotSourceHealth.Unknown;
        ResetCount = 0;
        LastObservedAt = null;
    }

    public void MarkAvailable(DateTimeOffset observedAt)
    {
        Health = CopilotSourceHealth.Healthy;
        LastObservedAt = observedAt;
    }

    public void MarkReset(DateTimeOffset observedAt)
    {
        Health = CopilotSourceHealth.Healthy;
        ResetCount++;
        LastObservedAt = observedAt;
    }

    public void MarkUnavailable(DateTimeOffset observedAt)
    {
        Health = CopilotSourceHealth.Unavailable;
        LastObservedAt = observedAt;
    }
}
