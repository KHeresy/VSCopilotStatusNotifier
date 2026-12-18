namespace CopilotStatusNotifier;

internal sealed class CopilotNotificationSettings
{
    public static CopilotNotificationSettings Default { get; } = new(
        notifyWhenIdle: false,
        notifyWhenBusy: false,
        notifyWhenWaitingForAnswer: true,
        notifyWhenWaitingForPermission: true,
        notifyWhenSucceeded: false,
        notifyWhenCancelled: false,
        notifyWhenFailed: true);

    public CopilotNotificationSettings(
        bool notifyWhenIdle,
        bool notifyWhenBusy,
        bool notifyWhenWaitingForAnswer,
        bool notifyWhenWaitingForPermission,
        bool notifyWhenSucceeded,
        bool notifyWhenCancelled,
        bool notifyWhenFailed)
    {
        NotifyWhenIdle = notifyWhenIdle;
        NotifyWhenBusy = notifyWhenBusy;
        NotifyWhenWaitingForAnswer = notifyWhenWaitingForAnswer;
        NotifyWhenWaitingForPermission = notifyWhenWaitingForPermission;
        NotifyWhenSucceeded = notifyWhenSucceeded;
        NotifyWhenCancelled = notifyWhenCancelled;
        NotifyWhenFailed = notifyWhenFailed;
    }

    public bool NotifyWhenIdle { get; }
    public bool NotifyWhenBusy { get; }
    public bool NotifyWhenWaitingForAnswer { get; }
    public bool NotifyWhenWaitingForPermission { get; }
    public bool NotifyWhenSucceeded { get; }
    public bool NotifyWhenCancelled { get; }
    public bool NotifyWhenFailed { get; }

    public static bool TryCreate(
        IEnumerable<KeyValuePair<string, bool>> rows,
        out CopilotNotificationSettings settings,
        out string error)
    {
        var values = new Dictionary<CopilotActivity, bool>();
        foreach (var row in rows)
        {
            var activity = row.Key switch
            {
                "Idle" => CopilotActivity.Idle,
                "Working" => CopilotActivity.Busy,
                "Waiting for an answer" => CopilotActivity.WaitingForAnswer,
                "Waiting for permission" => CopilotActivity.WaitingForPermission,
                "Succeeded" => CopilotActivity.Succeeded,
                "Cancelled" => CopilotActivity.Cancelled,
                "Failed" => CopilotActivity.Failed,
                _ => (CopilotActivity?)null,
            };

            if (!activity.HasValue)
            {
                settings = null;
                error = $"Unrecognized Copilot state '{row.Key}'.";
                return false;
            }

            if (values.ContainsKey(activity.Value))
            {
                settings = null;
                error = $"Copilot state '{row.Key}' appears more than once.";
                return false;
            }

            values.Add(activity.Value, row.Value);
        }

        if (values.Count != 7)
        {
            settings = null;
            error = $"Expected settings for 7 Copilot states, but received {values.Count}.";
            return false;
        }

        settings = new CopilotNotificationSettings(
            values[CopilotActivity.Idle],
            values[CopilotActivity.Busy],
            values[CopilotActivity.WaitingForAnswer],
            values[CopilotActivity.WaitingForPermission],
            values[CopilotActivity.Succeeded],
            values[CopilotActivity.Cancelled],
            values[CopilotActivity.Failed]);
        error = null;
        return true;
    }

    public bool IsEnabled(CopilotActivity activity)
        => activity switch
        {
            CopilotActivity.Idle => NotifyWhenIdle,
            CopilotActivity.Busy => NotifyWhenBusy,
            CopilotActivity.WaitingForAnswer => NotifyWhenWaitingForAnswer,
            CopilotActivity.WaitingForPermission => NotifyWhenWaitingForPermission,
            CopilotActivity.Succeeded => NotifyWhenSucceeded,
            CopilotActivity.Cancelled => NotifyWhenCancelled,
            CopilotActivity.Failed => NotifyWhenFailed,
            _ => false,
        };
}

internal static class CopilotNotificationPolicy
{
    public static bool ShouldNotify(CopilotActivity activity, CopilotNotificationSettings settings)
        => settings.IsEnabled(activity);
}
