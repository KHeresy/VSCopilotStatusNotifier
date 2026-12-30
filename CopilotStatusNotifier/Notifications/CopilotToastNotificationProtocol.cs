#nullable enable

using System;
using System.Globalization;
using System.Xml;

namespace CopilotStatusNotifier;

internal static class CopilotToastNotificationProtocol
{
    public const string NotificationGroupArgument = "notificationGroup";
    public const string VisualStudioPathArgument = "visualStudioPath";
    public const string VisualStudioProcessIdArgument = "visualStudioProcessId";
    public const string VisualStudioWindowHandleArgument = "visualStudioWindowHandle";
    public const string VisualStudioProcessStartTimeArgument = "visualStudioProcessStartTime";
    public const string GroupPrefix = "vs-";
    public const int SkippedExitCode = 4;
    public const int NotifyMutexTimeoutMilliseconds = 2000;
    public const int ClearMutexTimeoutMilliseconds = 3000;
    private const string ClosedEventNamePrefix = @"Local\CopilotStatusNotifier.Toast.Closed.";
    private const string GroupMutexNamePrefix = @"Local\CopilotStatusNotifier.Toast.Group.";

    public static string CreateGroupId(int processId)
        => CreateGroupId(processId, Guid.NewGuid());

    public static string CreateGroupId(int processId, Guid instanceId)
    {
        if (processId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(processId));
        }

        return $"{GroupPrefix}{processId.ToString(CultureInfo.InvariantCulture)}-{instanceId:N}";
    }

    public static bool TryParseGroupId(string? group, out int processId)
    {
        processId = 0;
        if (string.IsNullOrEmpty(group) || !group!.StartsWith(GroupPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var remainder = group.Substring(GroupPrefix.Length);
        var separatorIndex = remainder.IndexOf('-');
        if (separatorIndex <= 0 || separatorIndex != remainder.Length - 1 - 32)
        {
            return false;
        }

        var processIdText = remainder.Substring(0, separatorIndex);
        var instanceIdText = remainder.Substring(separatorIndex + 1);
        if (!int.TryParse(processIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedProcessId) ||
            parsedProcessId <= 0 ||
            !Guid.TryParseExact(instanceIdText, "N", out _))
        {
            return false;
        }

        processId = parsedProcessId;
        return true;
    }

    public static string GetClosedEventName(string group)
        => ClosedEventNamePrefix + group;

    public static string GetGroupMutexName(string group)
        => GroupMutexNamePrefix + group;

    public static string BuildNotifyArguments(
        string activity,
        string visualStudioPath,
        int processId,
        IntPtr windowHandle,
        string group,
        long processStartTimeTicks)
        => $"--notify {activity} \"{visualStudioPath}\" {processId.ToString(CultureInfo.InvariantCulture)} {windowHandle.ToInt64().ToString(CultureInfo.InvariantCulture)} \"{group}\" {processStartTimeTicks.ToString(CultureInfo.InvariantCulture)}";

    public static string BuildClearArguments(string group)
        => $"--clear \"{group}\"";

    public static string BuildDismissArguments(string group)
        => $"--dismiss \"{group}\"";

    public static string BuildRepairArguments() => "--repair";

    public static string BuildUnregisterArguments() => "--unregister";

    public static bool TryGetPayloadArgument(string? payload, string argumentName, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrEmpty(payload) || string.IsNullOrEmpty(argumentName))
        {
            return false;
        }

        string? launch;
        try
        {
            var document = new XmlDocument
            {
                XmlResolver = null,
            };
            document.LoadXml(payload!);
            launch = document.DocumentElement?.GetAttribute("launch");
        }
        catch (XmlException)
        {
            return false;
        }

        if (string.IsNullOrEmpty(launch))
        {
            return false;
        }

        foreach (var pair in launch!.Split(';'))
        {
            var separatorIndex = pair.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            if (string.Equals(pair.Substring(0, separatorIndex), argumentName, StringComparison.Ordinal))
            {
                value = pair.Substring(separatorIndex + 1);
                return true;
            }
        }

        return false;
    }

    public static bool TryGetLegacyProcessId(string? payload, out int processId)
    {
        processId = 0;
        return TryGetPayloadArgument(payload, VisualStudioProcessIdArgument, out var value) &&
               int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out processId) &&
               processId > 0;
    }

    public static bool TryGetProcessStartTime(string? payload, out long processStartTimeTicks)
    {
        processStartTimeTicks = 0;
        return TryGetPayloadArgument(payload, VisualStudioProcessStartTimeArgument, out var value) &&
               long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out processStartTimeTicks) &&
               processStartTimeTicks > 0;
    }
}

internal enum CopilotToastActivationDecision
{
    ActivateWindow,
    InstanceGone,
    ActivationFailed,
}

internal static class CopilotToastActivationPolicy
{
    public static CopilotToastActivationDecision Decide(
        bool processExists,
        bool processPathMatches,
        bool processStartTimeMatches,
        bool hasStoredWindowHandle,
        bool storedWindowOwned,
        bool mainWindowOwned)
    {
        if (!processExists || !processPathMatches || !processStartTimeMatches)
        {
            return CopilotToastActivationDecision.InstanceGone;
        }

        if (hasStoredWindowHandle)
        {
            return storedWindowOwned
                ? CopilotToastActivationDecision.ActivateWindow
                : CopilotToastActivationDecision.ActivationFailed;
        }

        return mainWindowOwned
            ? CopilotToastActivationDecision.ActivateWindow
            : CopilotToastActivationDecision.ActivationFailed;
    }
}
