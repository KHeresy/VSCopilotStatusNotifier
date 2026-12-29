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
        if (string.Equals(value, OutputSettingValue, StringComparison.OrdinalIgnoreCase))
        {
            return CopilotPrimarySourceKind.Output;
        }

        return CopilotPrimarySourceKind.Harness;
    }
}