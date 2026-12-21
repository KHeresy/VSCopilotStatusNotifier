using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Settings;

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
        new("Idle", "%CopilotStatusNotifier.Settings.State.Idle%"),
        new("Working", "%CopilotStatusNotifier.Settings.State.Working%"),
        new("Waiting for an answer", "%CopilotStatusNotifier.Settings.State.WaitingForAnswer%"),
        new("Waiting for permission", "%CopilotStatusNotifier.Settings.State.WaitingForPermission%"),
        new("Waiting for user action", "%CopilotStatusNotifier.Settings.State.WaitingForAction%"),
        new("Succeeded", "%CopilotStatusNotifier.Settings.State.Succeeded%"),
        new("Cancelled", "%CopilotStatusNotifier.Settings.State.Cancelled%"),
        new("Failed", "%CopilotStatusNotifier.Settings.State.Failed%"),
    ];

    [VisualStudioContribution]
    internal static Setting.ObjectArray NotificationsForeground { get; } = new(
        "notificationsForeground",
        "%CopilotStatusNotifier.Settings.NotificationsForeground.DisplayName%",
        Category,
        [
            new ArraySettingItemProperty.Enum("state", "%CopilotStatusNotifier.Settings.Notifications.State%", CopilotStateValues, "Working") { IsEditable = false },
            new ArraySettingItemProperty.Boolean("overlay", "%CopilotStatusNotifier.Settings.Notifications.Overlay%", false),
            new ArraySettingItemProperty.Boolean("flash", "%CopilotStatusNotifier.Settings.Notifications.Flash%", false),
            new ArraySettingItemProperty.Boolean("toast", "%CopilotStatusNotifier.Settings.Notifications.Toast%", false),
        ],
        [
            new(new Dictionary<string, object> { ["state"] = "Working", ["overlay"] = true, ["flash"] = false, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for an answer", ["overlay"] = true, ["flash"] = true, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for permission", ["overlay"] = true, ["flash"] = true, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for user action", ["overlay"] = true, ["flash"] = true, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Succeeded", ["overlay"] = true, ["flash"] = false, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Cancelled", ["overlay"] = true, ["flash"] = false, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Failed", ["overlay"] = true, ["flash"] = false, ["toast"] = true }),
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
            new ArraySettingItemProperty.Enum("state", "%CopilotStatusNotifier.Settings.Notifications.State%", CopilotStateValues, "Working") { IsEditable = false },
            new ArraySettingItemProperty.Boolean("overlay", "%CopilotStatusNotifier.Settings.Notifications.Overlay%", false),
            new ArraySettingItemProperty.Boolean("flash", "%CopilotStatusNotifier.Settings.Notifications.Flash%", false),
            new ArraySettingItemProperty.Boolean("toast", "%CopilotStatusNotifier.Settings.Notifications.Toast%", false),
        ],
        [
            new(new Dictionary<string, object> { ["state"] = "Working", ["overlay"] = true, ["flash"] = false, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for an answer", ["overlay"] = true, ["flash"] = true, ["toast"] = true }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for permission", ["overlay"] = true, ["flash"] = true, ["toast"] = true }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for user action", ["overlay"] = true, ["flash"] = true, ["toast"] = true }),
            new(new Dictionary<string, object> { ["state"] = "Succeeded", ["overlay"] = true, ["flash"] = false, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Cancelled", ["overlay"] = true, ["flash"] = false, ["toast"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Failed", ["overlay"] = true, ["flash"] = true, ["toast"] = true }),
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
