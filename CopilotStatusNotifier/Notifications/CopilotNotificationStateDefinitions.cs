namespace CopilotStatusNotifier;

internal readonly struct CopilotNotificationChannels
{
    public CopilotNotificationChannels(bool overlay, bool flash, bool toast)
    {
        Overlay = overlay;
        Flash = flash;
        Toast = toast;
    }

    public bool Overlay { get; }
    public bool Flash { get; }
    public bool Toast { get; }
}

internal sealed class CopilotNotificationStateDefinition
{
    public CopilotNotificationStateDefinition(
        CopilotActivity activity,
        string key,
        string resourceName,
        int introducedVersion,
        CopilotNotificationChannels foreground,
        CopilotNotificationChannels background,
        bool continuousFlash)
    {
        Activity = activity;
        Key = key;
        ResourceName = resourceName;
        IntroducedVersion = introducedVersion;
        Foreground = foreground;
        Background = background;
        ContinuousFlash = continuousFlash;
    }

    public CopilotActivity Activity { get; }
    public string Key { get; }
    public string ResourceName { get; }
    public int IntroducedVersion { get; }
    public CopilotNotificationChannels Foreground { get; }
    public CopilotNotificationChannels Background { get; }
    public bool ContinuousFlash { get; }

    public CopilotNotificationRow DefaultRow(bool isForeground)
    {
        var channels = isForeground ? Foreground : Background;
        return new CopilotNotificationRow(Key, channels.Overlay, channels.Flash, channels.Toast);
    }
}

internal static class CopilotNotificationStateDefinitions
{
    public const string IdleKey = "Idle";

    // Visual Studio's contribution generator can evaluate constants, but not user-defined methods.
    internal static class Working
    {
        public const string Key = "Working", ResourceName = "Working";
        public const bool ForegroundOverlay = true, ForegroundFlash = false, ForegroundToast = false;
        public const bool BackgroundOverlay = true, BackgroundFlash = false, BackgroundToast = false;
    }

    internal static class WaitingForAnswer
    {
        public const string Key = "Waiting for an answer", ResourceName = "WaitingForAnswer";
        public const bool ForegroundOverlay = true, ForegroundFlash = true, ForegroundToast = false;
        public const bool BackgroundOverlay = true, BackgroundFlash = true, BackgroundToast = true;
    }

    internal static class WaitingForPermission
    {
        public const string Key = "Waiting for permission", ResourceName = "WaitingForPermission";
        public const bool ForegroundOverlay = true, ForegroundFlash = true, ForegroundToast = false;
        public const bool BackgroundOverlay = true, BackgroundFlash = true, BackgroundToast = true;
    }

    internal static class WaitingForAction
    {
        public const string Key = "Waiting for user action", ResourceName = "WaitingForAction";
        public const bool ForegroundOverlay = true, ForegroundFlash = true, ForegroundToast = false;
        public const bool BackgroundOverlay = true, BackgroundFlash = true, BackgroundToast = true;
    }

    internal static class Succeeded
    {
        public const string Key = "Succeeded", ResourceName = "Succeeded";
        public const bool ForegroundOverlay = true, ForegroundFlash = false, ForegroundToast = false;
        public const bool BackgroundOverlay = true, BackgroundFlash = false, BackgroundToast = false;
    }

    internal static class Cancelled
    {
        public const string Key = "Cancelled", ResourceName = "Cancelled";
        public const bool ForegroundOverlay = true, ForegroundFlash = false, ForegroundToast = false;
        public const bool BackgroundOverlay = true, BackgroundFlash = false, BackgroundToast = false;
    }

    internal static class Failed
    {
        public const string Key = "Failed", ResourceName = "Failed";
        public const bool ForegroundOverlay = true, ForegroundFlash = false, ForegroundToast = true;
        public const bool BackgroundOverlay = true, BackgroundFlash = true, BackgroundToast = true;
    }

    public static IReadOnlyList<int> SupportedSchemaVersions { get; } = Array.AsReadOnly(new[] { 1, 2 });

    public static IReadOnlyList<CopilotNotificationStateDefinition> All { get; } = Array.AsReadOnly(new[]
    {
        new CopilotNotificationStateDefinition(CopilotActivity.Busy, Working.Key, Working.ResourceName, 1,
            new(Working.ForegroundOverlay, Working.ForegroundFlash, Working.ForegroundToast),
            new(Working.BackgroundOverlay, Working.BackgroundFlash, Working.BackgroundToast), false),
        new CopilotNotificationStateDefinition(CopilotActivity.WaitingForAnswer, WaitingForAnswer.Key, WaitingForAnswer.ResourceName, 1,
            new(WaitingForAnswer.ForegroundOverlay, WaitingForAnswer.ForegroundFlash, WaitingForAnswer.ForegroundToast),
            new(WaitingForAnswer.BackgroundOverlay, WaitingForAnswer.BackgroundFlash, WaitingForAnswer.BackgroundToast), true),
        new CopilotNotificationStateDefinition(CopilotActivity.WaitingForPermission, WaitingForPermission.Key, WaitingForPermission.ResourceName, 1,
            new(WaitingForPermission.ForegroundOverlay, WaitingForPermission.ForegroundFlash, WaitingForPermission.ForegroundToast),
            new(WaitingForPermission.BackgroundOverlay, WaitingForPermission.BackgroundFlash, WaitingForPermission.BackgroundToast), true),
        new CopilotNotificationStateDefinition(CopilotActivity.WaitingForAction, WaitingForAction.Key, WaitingForAction.ResourceName, 2,
            new(WaitingForAction.ForegroundOverlay, WaitingForAction.ForegroundFlash, WaitingForAction.ForegroundToast),
            new(WaitingForAction.BackgroundOverlay, WaitingForAction.BackgroundFlash, WaitingForAction.BackgroundToast), true),
        new CopilotNotificationStateDefinition(CopilotActivity.Succeeded, Succeeded.Key, Succeeded.ResourceName, 1,
            new(Succeeded.ForegroundOverlay, Succeeded.ForegroundFlash, Succeeded.ForegroundToast),
            new(Succeeded.BackgroundOverlay, Succeeded.BackgroundFlash, Succeeded.BackgroundToast), false),
        new CopilotNotificationStateDefinition(CopilotActivity.Cancelled, Cancelled.Key, Cancelled.ResourceName, 1,
            new(Cancelled.ForegroundOverlay, Cancelled.ForegroundFlash, Cancelled.ForegroundToast),
            new(Cancelled.BackgroundOverlay, Cancelled.BackgroundFlash, Cancelled.BackgroundToast), false),
        new CopilotNotificationStateDefinition(CopilotActivity.Failed, Failed.Key, Failed.ResourceName, 1,
            new(Failed.ForegroundOverlay, Failed.ForegroundFlash, Failed.ForegroundToast),
            new(Failed.BackgroundOverlay, Failed.BackgroundFlash, Failed.BackgroundToast), false),
    });

    public static CopilotNotificationRow[] DefaultRows(bool isForeground)
        => All.Select(definition => definition.DefaultRow(isForeground)).ToArray();

    public static bool UsesContinuousFlash(CopilotActivity activity)
        => All.Any(definition => definition.Activity == activity && definition.ContinuousFlash);
}