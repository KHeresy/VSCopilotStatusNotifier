namespace CopilotStatusNotifier;

internal readonly struct CopilotNotificationPlan
{
    public CopilotNotificationPlan(
        CopilotActivity activity,
        CopilotActivity overlayActivity,
        bool flashEnabled,
        CopilotToastDecision toastDecision)
    {
        Activity = activity;
        OverlayActivity = overlayActivity;
        FlashEnabled = flashEnabled;
        ToastDecision = toastDecision;
    }

    public CopilotActivity Activity { get; }
    public CopilotActivity OverlayActivity { get; }
    public bool FlashEnabled { get; }
    public CopilotToastDecision ToastDecision { get; }
}

internal interface ICopilotNotificationDispatcher : IDisposable
{
    bool IsToastAvailable { get; }
    void SetOverlay(CopilotActivity activity);
    void SetFlash(CopilotActivity activity, bool enabled);
    void ShowToast(CopilotActivity activity, string visualStudioTitle);
    void DismissToasts();
    void Reset();
}

internal sealed class CopilotNotificationErrorEventArgs : EventArgs
{
    public CopilotNotificationErrorEventArgs(string channel, Exception exception)
    {
        Channel = channel;
        Exception = exception;
    }

    public string Channel { get; }
    public Exception Exception { get; }
}

internal sealed class CopilotNotificationCoordinator : IDisposable
{
    private readonly ICopilotNotificationDispatcher _dispatcher;
    private readonly CopilotNotificationPolicy _policy;

    public CopilotNotificationCoordinator(
        ICopilotNotificationDispatcher dispatcher,
        CopilotNotificationPolicy policy = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _policy = policy ?? new CopilotNotificationPolicy();
    }

    public event EventHandler<CopilotNotificationErrorEventArgs> DispatchFailed;

    public bool IsToastAvailable => _dispatcher.IsToastAvailable;

    public CopilotNotificationPlan DispatchSnapshot(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings,
        string visualStudioTitle)
        => DispatchSnapshot(activity, isForeground, settings, () => visualStudioTitle);

    public CopilotNotificationPlan DispatchSnapshot(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings,
        Func<string> visualStudioTitle)
    {
        var plan = _policy.CreatePlan(activity, isForeground, settings);

        // Keep the established channel order, but isolate platform failures so
        // one unavailable channel cannot suppress the remaining notifications.
        Dispatch("Overlay", () => _dispatcher.SetOverlay(plan.OverlayActivity));
        Dispatch("Flash", () => _dispatcher.SetFlash(plan.Activity, plan.FlashEnabled));
        if (plan.ToastDecision == CopilotToastDecision.Notify)
        {
            DispatchToast(plan.Activity, visualStudioTitle);
        }

        return plan;
    }

    public CopilotToastDecision DispatchTerminal(
        CopilotTerminalEventArgs terminal,
        CopilotNotificationSettings settings,
        string visualStudioTitle)
        => DispatchTerminal(terminal, settings, () => visualStudioTitle);

    public CopilotToastDecision DispatchTerminal(
        CopilotTerminalEventArgs terminal,
        CopilotNotificationSettings settings,
        Func<string> visualStudioTitle)
    {
        if (terminal == null)
        {
            return CopilotToastDecision.Disabled;
        }

        var activity = CopilotNotificationPolicy.ToActivity(terminal.Outcome);
        if (activity == CopilotActivity.Idle)
        {
            return CopilotToastDecision.Disabled;
        }

        var decision = _policy.EvaluateTerminal(activity, terminal.IsForeground, settings);
        if (decision == CopilotToastDecision.Notify)
        {
            DispatchToast(activity, visualStudioTitle);
        }

        return decision;
    }

    public void OnReturnedToForeground(CopilotActivity currentActivity)
    {
        _policy.OnReturnedToForeground(currentActivity);
        Dispatch("Flash", () => _dispatcher.SetFlash(currentActivity, false));
        if (_dispatcher.IsToastAvailable)
        {
            Dispatch("ToastDismiss", _dispatcher.DismissToasts);
        }
    }

    public void ApplySettings(CopilotActivity currentActivity)
        => _policy.ApplySettings(currentActivity);

    public void Reset()
    {
        _policy.Reset();
        Dispatch("Reset", _dispatcher.Reset);
    }

    public void Dispose()
        => _dispatcher.Dispose();

    private void DispatchToast(CopilotActivity activity, Func<string> visualStudioTitle)
    {
        if (!_dispatcher.IsToastAvailable)
        {
            return;
        }

        // DTE title lookup belongs inside the Toast failure boundary.
        Dispatch("Toast", () => _dispatcher.ShowToast(activity, visualStudioTitle()));
    }

    private void Dispatch(string channel, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            DispatchFailed?.Invoke(this, new CopilotNotificationErrorEventArgs(channel, ex));
        }
    }
}
