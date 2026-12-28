namespace CopilotStatusNotifier;

internal enum CopilotPrimarySourceKind
{
    Output,
    Harness,
}

internal static class CopilotPrimarySourceFeature
{
    public const string OutputSettingValue = "output";
    public const string HarnessSettingValue = "harness";

    internal static CopilotPrimarySourceKind Parse(string value)
    {
        if (string.Equals(value, HarnessSettingValue, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "mef", StringComparison.OrdinalIgnoreCase))
        {
            return CopilotPrimarySourceKind.Harness;
        }

        return CopilotPrimarySourceKind.Output;
    }
}