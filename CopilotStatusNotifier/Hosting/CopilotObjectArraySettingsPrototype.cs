using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Settings;
using static CopilotStatusNotifier.CopilotNotificationStateDefinitions;

#pragma warning disable VSEXTPREVIEW_SETTINGS

namespace CopilotStatusNotifier;

[VisualStudioContribution]
internal sealed class CopilotStatusNotifierExtensibility : Extension
{
    public override ExtensionConfiguration ExtensionConfiguration => new()
    {
        RequiresInProcessHosting = true,
    };
}

internal static class CopilotObjectArraySettingDefinitions
{
    [VisualStudioContribution]
    internal static SettingCategory Category { get; } = new(
        "copilotStatus",
        "%CopilotStatusNotifier.Settings.Category.DisplayName%");

    // Stable English identifiers are stored in settings; display names are localized via string resources.
    private static readonly EnumSettingEntry[] CopilotStateValues =
    [
        new(IdleKey, "%CopilotStatusNotifier.Settings.State.Idle%"),
        new(Working.Key, "%CopilotStatusNotifier.Settings.State." + Working.ResourceName + "%"),
        new(WaitingForAnswer.Key, "%CopilotStatusNotifier.Settings.State." + WaitingForAnswer.ResourceName + "%"),
        new(WaitingForPermission.Key, "%CopilotStatusNotifier.Settings.State." + WaitingForPermission.ResourceName + "%"),
        new(WaitingForAction.Key, "%CopilotStatusNotifier.Settings.State." + WaitingForAction.ResourceName + "%"),
        new(Succeeded.Key, "%CopilotStatusNotifier.Settings.State." + Succeeded.ResourceName + "%"),
        new(Cancelled.Key, "%CopilotStatusNotifier.Settings.State." + Cancelled.ResourceName + "%"),
        new(Failed.Key, "%CopilotStatusNotifier.Settings.State." + Failed.ResourceName + "%"),
    ];

    [VisualStudioContribution]
    internal static Setting.ObjectArray NotificationsForeground { get; } = new(
        "notificationsForeground",
        "%CopilotStatusNotifier.Settings.NotificationsForeground.DisplayName%",
        Category,
        [
            new ArraySettingItemProperty.Enum("state", "%CopilotStatusNotifier.Settings.Notifications.State%", CopilotStateValues, Working.Key) { IsEditable = false },
            new ArraySettingItemProperty.Boolean("overlay", "%CopilotStatusNotifier.Settings.Notifications.Overlay%", false),
            new ArraySettingItemProperty.Boolean("flash", "%CopilotStatusNotifier.Settings.Notifications.Flash%", false),
            new ArraySettingItemProperty.Boolean("toast", "%CopilotStatusNotifier.Settings.Notifications.Toast%", false),
        ],
        [
            new(new Dictionary<string, object> { ["state"] = Working.Key, ["overlay"] = Working.ForegroundOverlay, ["flash"] = Working.ForegroundFlash, ["toast"] = Working.ForegroundToast }),
            new(new Dictionary<string, object> { ["state"] = WaitingForAnswer.Key, ["overlay"] = WaitingForAnswer.ForegroundOverlay, ["flash"] = WaitingForAnswer.ForegroundFlash, ["toast"] = WaitingForAnswer.ForegroundToast }),
            new(new Dictionary<string, object> { ["state"] = WaitingForPermission.Key, ["overlay"] = WaitingForPermission.ForegroundOverlay, ["flash"] = WaitingForPermission.ForegroundFlash, ["toast"] = WaitingForPermission.ForegroundToast }),
            new(new Dictionary<string, object> { ["state"] = WaitingForAction.Key, ["overlay"] = WaitingForAction.ForegroundOverlay, ["flash"] = WaitingForAction.ForegroundFlash, ["toast"] = WaitingForAction.ForegroundToast }),
            new(new Dictionary<string, object> { ["state"] = Succeeded.Key, ["overlay"] = Succeeded.ForegroundOverlay, ["flash"] = Succeeded.ForegroundFlash, ["toast"] = Succeeded.ForegroundToast }),
            new(new Dictionary<string, object> { ["state"] = Cancelled.Key, ["overlay"] = Cancelled.ForegroundOverlay, ["flash"] = Cancelled.ForegroundFlash, ["toast"] = Cancelled.ForegroundToast }),
            new(new Dictionary<string, object> { ["state"] = Failed.Key, ["overlay"] = Failed.ForegroundOverlay, ["flash"] = Failed.ForegroundFlash, ["toast"] = Failed.ForegroundToast }),
        ])
    {
        Description = "%CopilotStatusNotifier.Settings.NotificationsForeground.Description%",
        AllowAdditionsAndRemovals = false,
        AllowItemEditing = true,
        Order = 1,
    };

    [VisualStudioContribution]
    internal static Setting.ObjectArray NotificationsBackground { get; } = new(
        "notificationsBackground",
        "%CopilotStatusNotifier.Settings.NotificationsBackground.DisplayName%",
        Category,
        [
            new ArraySettingItemProperty.Enum("state", "%CopilotStatusNotifier.Settings.Notifications.State%", CopilotStateValues, Working.Key) { IsEditable = false },
            new ArraySettingItemProperty.Boolean("overlay", "%CopilotStatusNotifier.Settings.Notifications.Overlay%", false),
            new ArraySettingItemProperty.Boolean("flash", "%CopilotStatusNotifier.Settings.Notifications.Flash%", false),
            new ArraySettingItemProperty.Boolean("toast", "%CopilotStatusNotifier.Settings.Notifications.Toast%", false),
        ],
        [
            new(new Dictionary<string, object> { ["state"] = Working.Key, ["overlay"] = Working.BackgroundOverlay, ["flash"] = Working.BackgroundFlash, ["toast"] = Working.BackgroundToast }),
            new(new Dictionary<string, object> { ["state"] = WaitingForAnswer.Key, ["overlay"] = WaitingForAnswer.BackgroundOverlay, ["flash"] = WaitingForAnswer.BackgroundFlash, ["toast"] = WaitingForAnswer.BackgroundToast }),
            new(new Dictionary<string, object> { ["state"] = WaitingForPermission.Key, ["overlay"] = WaitingForPermission.BackgroundOverlay, ["flash"] = WaitingForPermission.BackgroundFlash, ["toast"] = WaitingForPermission.BackgroundToast }),
            new(new Dictionary<string, object> { ["state"] = WaitingForAction.Key, ["overlay"] = WaitingForAction.BackgroundOverlay, ["flash"] = WaitingForAction.BackgroundFlash, ["toast"] = WaitingForAction.BackgroundToast }),
            new(new Dictionary<string, object> { ["state"] = Succeeded.Key, ["overlay"] = Succeeded.BackgroundOverlay, ["flash"] = Succeeded.BackgroundFlash, ["toast"] = Succeeded.BackgroundToast }),
            new(new Dictionary<string, object> { ["state"] = Cancelled.Key, ["overlay"] = Cancelled.BackgroundOverlay, ["flash"] = Cancelled.BackgroundFlash, ["toast"] = Cancelled.BackgroundToast }),
            new(new Dictionary<string, object> { ["state"] = Failed.Key, ["overlay"] = Failed.BackgroundOverlay, ["flash"] = Failed.BackgroundFlash, ["toast"] = Failed.BackgroundToast }),
        ])
    {
        Description = "%CopilotStatusNotifier.Settings.NotificationsBackground.Description%",
        AllowAdditionsAndRemovals = false,
        AllowItemEditing = true,
        Order = 2,
    };

    [VisualStudioContribution]
    internal static Setting.Boolean DebugInformation { get; } = new(
        "debugInformation",
        "%CopilotStatusNotifier.Settings.DebugInformation.DisplayName%",
        Category,
        defaultValue: false)
    {
        Description = "%CopilotStatusNotifier.Settings.DebugInformation.Description%",
        Order = 3,
    };

    [VisualStudioContribution]
    internal static Setting.Enum PrimarySource { get; } = new(
        "primarySource",
        "%CopilotStatusNotifier.Settings.PrimarySource.DisplayName%",
        Category,
        [
            new(CopilotPrimarySourceFeature.OutputSettingValue, "%CopilotStatusNotifier.Settings.PrimarySource.Output%"),
            new(CopilotPrimarySourceFeature.HarnessSettingValue, "%CopilotStatusNotifier.Settings.PrimarySource.Harness%"),
        ],
        CopilotPrimarySourceFeature.OutputSettingValue)
    {
        Description = "%CopilotStatusNotifier.Settings.PrimarySource.Description%",
        Order = 4,
        RequiresRestart = false,
    };

}

internal sealed class CopilotNotificationSettingItem : IArraySettingItemConvertible
{
    public CopilotNotificationSettingItem()
    {
    }

    public string State { get; set; }
    public bool Overlay { get; set; }
    public bool Flash { get; set; }
    public bool Toast { get; set; }

    public CopilotNotificationRow ToRow() => new(State, Overlay, Flash, Toast);

    public void ReadArraySettingItem(ArraySettingItem value)
    {
        State = value.GetValue<string>("state");
        Overlay = value.GetValue<bool>("overlay");
        Flash = value.GetValue<bool>("flash");
        Toast = value.GetValue<bool>("toast");
    }

    public ArraySettingItem WriteArraySettingItem()
        => new(new Dictionary<string, object>
        {
            ["state"] = State,
            ["overlay"] = Overlay,
            ["flash"] = Flash,
            ["toast"] = Toast,
        });
}

internal static class CopilotNotificationSettingsStore
{
    private static CopilotNotificationSettings _current = CopilotNotificationSettings.Default;

    public static event Action<CopilotNotificationSettings> Changed;

    public static CopilotNotificationSettings Current => Volatile.Read(ref _current);

    public static void Update(CopilotNotificationSettings settings)
    {
        Volatile.Write(ref _current, settings);
        Changed?.Invoke(settings);
    }
}

internal static class CopilotDebugSettingsStore
{
    private static bool _current;

    public static event Action<bool> Changed;

    public static bool Current => Volatile.Read(ref _current);

    public static void Update(bool enabled)
    {
        Volatile.Write(ref _current, enabled);
        Changed?.Invoke(enabled);
    }
}

internal static class CopilotPrimarySourceSettingsStore
{
    private static int _current = (int)CopilotPrimarySourceKind.Output;

    public static event Action<CopilotPrimarySourceKind> Changed;

    public static CopilotPrimarySourceKind Current =>
        (CopilotPrimarySourceKind)Volatile.Read(ref _current);

    public static void Update(CopilotPrimarySourceKind source)
    {
        var previous = Interlocked.Exchange(ref _current, (int)source);
        if (previous != (int)source)
        {
            Changed?.Invoke(source);
        }
    }
}
