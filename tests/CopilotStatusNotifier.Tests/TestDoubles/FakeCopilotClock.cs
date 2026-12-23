namespace CopilotStatusNotifier.Tests;

internal sealed class FakeCopilotClock : ICopilotClock
{
    public FakeCopilotClock(DateTimeOffset now)
    {
        Now = now;
    }

    public DateTimeOffset Now { get; set; }
}
