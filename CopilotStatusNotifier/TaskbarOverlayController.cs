using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class TaskbarOverlayController : IDisposable
{
    private readonly IntPtr _windowHandle;
    private readonly OverlayIconFactory _iconFactory = new();
    private readonly CopilotStatusNotifierLog _log;
    private ITaskbarList3 _taskbar;
    private CopilotActivity? _currentActivity;
    private bool _disposed;

    public TaskbarOverlayController(IntPtr windowHandle, CopilotStatusNotifierLog log = null)
    {
        _windowHandle = windowHandle;
        _log = log;
    }

    public void SetActivity(CopilotActivity activity)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || _windowHandle == IntPtr.Zero)
        {
            return;
        }

        if (_currentActivity == activity)
        {
            return;
        }

        try
        {
            EnsureTaskbar();
            var icon = _iconFactory.GetIcon(activity);
            _taskbar.SetOverlayIcon(_windowHandle, icon, GetDescription(activity));
            _currentActivity = activity;
            _log?.OverlayUpdated(activity);
        }
        catch (COMException ex)
        {
            _log?.Error("SetOverlayIcon", ex);
            ResetTaskbar();
        }
        catch (InvalidCastException ex)
        {
            _log?.Error("SetOverlayIcon", ex);
            ResetTaskbar();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (_taskbar != null && _windowHandle != IntPtr.Zero)
            {
                _taskbar.SetOverlayIcon(_windowHandle, IntPtr.Zero, string.Empty);
            }
        }
        catch (COMException)
        {
        }
        catch (InvalidCastException)
        {
        }

        ResetTaskbar();
        _iconFactory.Dispose();
    }

    private void EnsureTaskbar()
    {
        if (_taskbar != null)
        {
            return;
        }

        _taskbar = (ITaskbarList3)new TaskbarList();
        _taskbar.HrInit();
    }

    private void ResetTaskbar()
    {
        if (_taskbar != null)
        {
            Marshal.ReleaseComObject(_taskbar);
            _taskbar = null;
        }

        _currentActivity = null;
    }

    private static string GetDescription(CopilotActivity activity)
        => activity switch
        {
            CopilotActivity.Busy => "GitHub Copilot is working",
            CopilotActivity.WaitingForAnswer => "GitHub Copilot is waiting for your answer",
            CopilotActivity.WaitingForPermission => "GitHub Copilot is waiting for approval",
            CopilotActivity.Succeeded => "GitHub Copilot completed",
            CopilotActivity.Cancelled => "GitHub Copilot cancelled",
            CopilotActivity.Failed => "GitHub Copilot failed",
            _ => string.Empty,
        };
}