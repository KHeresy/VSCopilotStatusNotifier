using System.Diagnostics;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CopilotStatusNotifier;

internal sealed class VisualStudioWindowProvider
{
    private readonly IVsUIShell _shell;
    private readonly CopilotStatusNotifierLog _log;
    private IntPtr _handle;

    public VisualStudioWindowProvider(IVsUIShell shell, CopilotStatusNotifierLog log = null)
    {
        _shell = shell;
        _log = log;
    }

    public IntPtr GetHandle()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (IsUsable(_handle))
        {
            return _handle;
        }

        var handle = Resolve();
        if (handle != _handle)
        {
            _handle = handle;
            _log?.WindowResolved(handle);
        }

        return _handle;
    }

    private IntPtr Resolve()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var handle = GetProcessMainWindow();
        if (IsUsable(handle))
        {
            return handle;
        }

        if (_shell != null)
        {
            _shell.GetDialogOwnerHwnd(out handle);
            if (IsUsable(handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    private static IntPtr GetProcessMainWindow()
    {
        using var process = Process.GetCurrentProcess();
        return process.MainWindowHandle;
    }

    private static bool IsUsable(IntPtr handle)
        => handle != IntPtr.Zero &&
           NativeMethods.IsWindow(handle) &&
           NativeMethods.IsWindowVisible(handle) &&
           NativeMethods.GetAncestor(handle, NativeMethods.GaRoot) == handle;
}
