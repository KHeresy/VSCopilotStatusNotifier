namespace CopilotStatus;

internal static class CopilotNotificationPolicy
{
    public static bool ShouldNotify(CopilotActivity activity)
        => activity is CopilotActivity.WaitingForAnswer or
            CopilotActivity.WaitingForPermission or
            CopilotActivity.Failed;
}
