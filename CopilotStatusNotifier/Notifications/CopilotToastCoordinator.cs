namespace CopilotStatusNotifier;

internal enum CopilotToastDecision
{
    Notify,
    Disabled,
    TerminalHandledPerSession,
    AlreadyNotified,
}

internal sealed class CopilotToastCoordinator
{
    private CopilotActivity? _lastNotifiedActivity;
    private bool _hasObservedActivity;

    public CopilotToastDecision Evaluate(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings)
    {
        if (!_hasObservedActivity)
        {
            _hasObservedActivity = true;
            if (activity == CopilotActivity.Idle)
            {
                _lastNotifiedActivity = CopilotActivity.Idle;
            }
        }

        if (!CopilotNotificationPolicy.ShouldNotify(activity, isForeground, settings))
        {
            _lastNotifiedActivity = activity;
            return CopilotToastDecision.Disabled;
        }

        if (IsTerminalActivity(activity))
        {
            // Terminal toasts are emitted per session when the outcome is reached so that a
            // failed/cancelled session cannot suppress another session's success notification.
            _lastNotifiedActivity = activity;
            return CopilotToastDecision.TerminalHandledPerSession;
        }

        if (_lastNotifiedActivity != activity)
        {
            _lastNotifiedActivity = activity;
            return CopilotToastDecision.Notify;
        }

        return CopilotToastDecision.AlreadyNotified;
    }

    public void ApplySettings(CopilotActivity currentActivity)
    {
        _lastNotifiedActivity = currentActivity;
        _hasObservedActivity = true;
    }

    public void Reset()
    {
        _lastNotifiedActivity = null;
        _hasObservedActivity = false;
    }

    private static bool IsTerminalActivity(CopilotActivity activity)
        => activity == CopilotActivity.Succeeded ||
           activity == CopilotActivity.Cancelled ||
           activity == CopilotActivity.Failed;
}
