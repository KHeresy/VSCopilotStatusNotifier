namespace CopilotStatusNotifier;

internal enum CopilotPrimarySourceKind
{
    Output,
    Harness,
}

internal static class CopilotPrimarySourceFeature
{
    public const string EnvironmentVariableName = "COPILOT_STATUS_NOTIFIER_PRIMARY";

    public static CopilotPrimarySourceKind SelectedSource =>
        Parse(Environment.GetEnvironmentVariable(EnvironmentVariableName));

    internal static CopilotPrimarySourceKind Parse(string value)
    {
        if (string.Equals(value, "harness", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "mef", StringComparison.OrdinalIgnoreCase))
        {
            return CopilotPrimarySourceKind.Harness;
        }

        return CopilotPrimarySourceKind.Output;
    }
}