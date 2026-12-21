namespace CopilotStatusNotifier;

internal sealed class CopilotNotificationDispatcher : ICopilotNotificationDispatcher
{
    private readonly TaskbarOverlayController _overlay;
    private readonly TaskbarAttentionController _attention;
    private readonly CopilotToastNotificationController _toast;

    public CopilotNotificationDispatcher(
        TaskbarOverlayController overlay,
        TaskbarAttentionController attention,
        CopilotToastNotificationController toast)
    {
        _overlay = overlay;
        _attention = attention;
        _toast = toast;
    }

    public bool IsToastAvailable => _toast != null;

    public void SetOverlay(CopilotActivity activity)
        => _overlay?.SetActivity(activity);

    public void SetFlash(CopilotActivity activity, bool enabled)
        => _attention?.SetActivity(activity, enabled);

    public void ShowToast(CopilotActivity activity, string visualStudioTitle)
        => _toast?.Notify(activity, visualStudioTitle);

    public void Reset()
    {
        try
        {
            _attention?.Reset();
        }
        finally
        {
            _overlay?.SetActivity(CopilotActivity.Idle);
        }
    }

    public void Dispose()
    {
        _attention?.Dispose();
        _toast?.Dispose();
        _overlay?.Dispose();
    }
}
