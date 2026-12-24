namespace CopilotStatusNotifier;

internal static class CopilotHarnessShadowFeature
{
    public const string EnvironmentVariableName = "COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW";

    public static bool IsEnabled
        => Parse(Environment.GetEnvironmentVariable(EnvironmentVariableName));

    internal static bool Parse(string value)
        => string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
}