using Microsoft.VisualStudio.Shell;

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
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _overlay?.SetActivity(activity);
    }

    public void SetFlash(CopilotActivity activity, bool enabled)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _attention?.SetActivity(activity, enabled);
    }

    public void ShowToast(CopilotActivity activity, string visualStudioTitle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _toast?.Notify(activity, visualStudioTitle);
    }

    public void DismissToasts()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _toast?.DismissAll();
    }

    public void Reset()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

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
        ThreadHelper.ThrowIfNotOnUIThread();
        _attention?.Dispose();
        _toast?.Dispose();
        _overlay?.Dispose();
    }
}
