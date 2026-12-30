namespace CopilotStatusNotifier;

internal static class HarnessObservationPolicy
{
    public static bool ShouldObserveTool(bool isReplayed)
        => !isReplayed;

    public static bool ShouldSurfaceInitialState(string state)
        => string.Equals(state, "Pending", StringComparison.Ordinal);
}