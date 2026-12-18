using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Settings;

#pragma warning disable VSEXTPREVIEW_SETTINGS

namespace CopilotStatusNotifier;

[VisualStudioContribution]
internal sealed class CopilotStatusNotifierExtensibility : Extension
{
    public override ExtensionConfiguration? ExtensionConfiguration => new()
    {
        RequiresInProcessHosting = true,
    };
}

internal static class CopilotObjectArraySettingDefinitions
{
    [VisualStudioContribution]
    internal static SettingCategory Category { get; } = new(
        "copilotStatus",
        "Copilot Status Notifier");

    [VisualStudioContribution]
    internal static Setting.Boolean DebugInformation { get; } = new(
        "debugInformation",
        "Debug information",
        Category,
        defaultValue: false)
    {
        Description = "Write detailed diagnostic logs to the Copilot Status Notifier Output pane.",
    };

    [VisualStudioContribution]
    internal static Setting.ObjectArray Notifications { get; } = new(
        "notifications",
        "Notifications",
        Category,
        [
            new ArraySettingItemProperty.String("state", "Copilot state", "") { IsEditable = false },
            new ArraySettingItemProperty.Boolean("enabled", "Enable notification", false),
        ],
        [
            new(new Dictionary<string, object> { ["state"] = "Idle", ["enabled"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Working", ["enabled"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for an answer", ["enabled"] = true }),
            new(new Dictionary<string, object> { ["state"] = "Waiting for permission", ["enabled"] = true }),
            new(new Dictionary<string, object> { ["state"] = "Succeeded", ["enabled"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Cancelled", ["enabled"] = false }),
            new(new Dictionary<string, object> { ["state"] = "Failed", ["enabled"] = true }),
        ])
    {
        AllowAdditionsAndRemovals = false,
        AllowItemEditing = true,
    };

}

internal sealed class CopilotNotificationSettingItem : IArraySettingItemConvertible
{
    public CopilotNotificationSettingItem()
    {
    }

    public string State { get; set; }
    public bool Enabled { get; set; }

    public void ReadArraySettingItem(ArraySettingItem value)
    {
        State = value.GetValue<string>("state");
        Enabled = value.GetValue<bool>("enabled");
    }

    public ArraySettingItem WriteArraySettingItem()
        => new(new Dictionary<string, object>
        {
            ["state"] = State,
            ["enabled"] = Enabled,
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
