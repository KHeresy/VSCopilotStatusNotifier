using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class TaskbarAttentionController : IDisposable
{
    private readonly Func<IntPtr> _windowHandleProvider;
    private readonly CopilotStatusNotifierLog _log;
    private readonly TaskbarAttentionPolicy _policy = new();
    private bool _disposed;

    public TaskbarAttentionController(Func<IntPtr> windowHandleProvider, CopilotStatusNotifierLog log = null)
    {
        _windowHandleProvider = windowHandleProvider;
        _log = log;
    }

    public void SetActivity(CopilotActivity activity, bool flashEnabled)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        Apply(_policy.Update(activity, flashEnabled), activity);
    }

    public void Reset()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        Apply(_policy.Reset(), CopilotActivity.Idle);
    }

    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        Apply(_policy.Reset(), CopilotActivity.Idle);
        _disposed = true;
    }

    private void Apply(TaskbarFlashRequest? request, CopilotActivity activity)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!request.HasValue)
        {
            return;
        }

        var windowHandle = _windowHandleProvider();
        if (windowHandle == IntPtr.Zero)
        {
            return;
        }

        var value = request.Value;
        var flashInfo = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = windowHandle,
            dwFlags = value.Flags,
            uCount = value.Count,
            dwTimeout = 0,
        };

        try
        {
            NativeMethods.FlashWindowEx(ref flashInfo);
            _log?.AttentionUpdated(activity, windowHandle, value.Flags, value.Count);
        }
        catch (Exception ex)
        {
            _log?.Error("FlashWindowEx", ex);
        }
    }
}
