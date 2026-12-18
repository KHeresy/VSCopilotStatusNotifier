using System.Runtime.InteropServices;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class CopilotStatusNotifierLog
{
    private const string PaneName = "Copilot Status";
    private readonly DTE2 _dte;
    private OutputWindowPane _pane;

    public CopilotStatusNotifierLog(DTE2 dte)
    {
        _dte = dte;
    }

    public void Started(IntPtr windowHandle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var version = typeof(CopilotStatusNotifierLog).Assembly.GetName().Version?.ToString(3)
            ?? throw new InvalidOperationException("The extension informational version is not defined.");
        Write($"Monitor started; version={version}; Visual Studio HWND=0x{windowHandle.ToInt64():X}.");
    }

    public void SourceAvailable()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write("GitHub Copilot Output attached; only newly appended output is monitored.");
    }

    public void EventObserved(CopilotEvent copilotEvent)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var toolName = string.IsNullOrEmpty(copilotEvent.ToolName) ? "-" : copilotEvent.ToolName;
        if (toolName.Length > 64)
        {
            toolName = toolName.Substring(0, 64);
        }

        Write($"Event={copilotEvent.Kind}; session={ShortId(copilotEvent.SessionId)}; tool={toolName}; toolCall={ShortId(copilotEvent.ToolCallId)}.");
    }

    public void ActivityChanged(CopilotActivity activity, int activeSessionCount)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Overlay state={activity}; activeSessions={activeSessionCount}.");
    }

    public void TerminalObserved(CopilotTerminalOutcome outcome)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Copilot terminal outcome={outcome}.");
    }

    public void OverlayUpdated(CopilotActivity activity)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"SetOverlayIcon succeeded; state={activity}.");
    }

    public void AttentionUpdated(CopilotActivity activity, uint flags, uint count)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"FlashWindowEx called; state={activity}; flags=0x{flags:X}; count={count}.");
    }

    public void Error(string area, Exception exception)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"{area} failed: {exception.GetType().Name}; HRESULT=0x{exception.HResult:X8}.");
    }

    public void CancellationObserved()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write("GitHub Copilot work cancelled.");
    }

    public void SourceUnavailable()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write("GitHub Copilot Output source is unavailable; status cleared.");
    }

    public void SourceReset()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write("GitHub Copilot Output was cleared or truncated; status resynchronized.");
    }

    public void NotificationUnavailable(string reason)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Toast notifications unavailable: {reason}");
    }

    public void NotificationShown(CopilotActivity activity)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Toast notification submitted; state={activity}.");
    }

    public void NotificationFailed(CopilotActivity activity, int exitCode)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Toast notification failed; state={activity}; helperExitCode={exitCode}.");
    }

    public void NotificationCleanupFailed(string reason)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Toast notification cleanup failed: {reason}");
    }

    private void Write(string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        ActivityLog.LogInformation("Copilot Status", $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}");

        try
        {
            var pane = GetPane();
            pane.OutputString($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch (COMException exception)
        {
            _pane = null;
            ActivityLog.LogError("Copilot Status", $"Output window logging failed: {exception.GetType().Name}; HRESULT=0x{exception.HResult:X8}.");
        }
    }

    private static string ShortId(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "-";
        }

        return value.Length <= 8 ? value : value.Substring(0, 8);
    }

    private OutputWindowPane GetPane()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_pane != null)
        {
            return _pane;
        }

        var outputWindow = _dte.ToolWindows.OutputWindow;
        foreach (OutputWindowPane pane in outputWindow.OutputWindowPanes)
        {
            if (string.Equals(pane.Name, PaneName, StringComparison.OrdinalIgnoreCase))
            {
                _pane = pane;
                return _pane;
            }
        }

        _pane = outputWindow.OutputWindowPanes.Add(PaneName);
        return _pane;
    }

}