namespace CopilotStatusNotifier;

internal interface ICopilotClock
{
    DateTimeOffset Now { get; }
}

internal sealed class SystemCopilotClock : ICopilotClock
{
    public static SystemCopilotClock Instance { get; } = new();

    private SystemCopilotClock()
    {
    }

    public DateTimeOffset Now => DateTimeOffset.Now;
}
