using System.Runtime.InteropServices;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Process = System.Diagnostics.Process;

namespace CopilotStatusNotifier;

internal sealed class CopilotStatusNotifierLog
{
    private const string PaneName = "Copilot Status Notifier";
    private readonly DTE2 _dte;
    private OutputWindowPane _pane;
    private bool _debugInformationEnabled;

    public CopilotStatusNotifierLog(DTE2 dte)
    {
        _dte = dte;
    }

    public void DebugInformationChanged(bool enabled)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _debugInformationEnabled = enabled;
        Write($"Debug information {(enabled ? "enabled" : "disabled")}.");

        if (enabled)
        {
            var assembly = typeof(CopilotStatusNotifierLog).Assembly;
            WriteDebug($"Debug context; PID={Process.GetCurrentProcess().Id}; AppDomain={AppDomain.CurrentDomain.FriendlyName}; assembly={assembly.Location}.");
        }
    }

    public void Started(IntPtr windowHandle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write("Monitor started.");

        var version = typeof(CopilotStatusNotifierLog).Assembly.GetName().Version?.ToString(3)
            ?? throw new InvalidOperationException("The extension informational version is not defined.");
        WriteDebug($"Monitor details; version={version}; PID={Process.GetCurrentProcess().Id}; Visual Studio HWND=0x{windowHandle.ToInt64():X}.");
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

        WriteDebug($"Event={copilotEvent.Kind}; session={ShortId(copilotEvent.SessionId)}; eventId={ShortId(copilotEvent.EventId)}; parent={ShortId(copilotEvent.ParentId)}; origin={copilotEvent.Origin}; tool={toolName}; toolCall={ShortId(copilotEvent.ToolCallId)}.");
    }

    public void ActivityChanged(CopilotActivity activity, int activeSessionCount)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Overlay state={activity}; activeSessions={activeSessionCount}.");
    }

    public void TerminalObserved(CopilotTerminalOutcome outcome)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        TerminalObserved(outcome, null);
    }

    public void TerminalObserved(CopilotTerminalOutcome outcome, string sessionId)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Copilot terminal outcome={outcome}; session={ShortId(sessionId)}.");
    }

    public void Diagnostic(string area, string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Diagnostic; area={area}; {message}.");
    }

    public void ShadowDiagnostic(string area, string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Shadow; area={area}; {message}.");
    }

    public void OverlayUpdated(CopilotActivity activity, IntPtr windowHandle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        WriteDebug($"SetOverlayIcon succeeded; state={activity}; Visual Studio HWND=0x{windowHandle.ToInt64():X}.");
    }

    public void WindowResolved(IntPtr windowHandle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        WriteDebug($"Visual Studio window resolved; HWND=0x{windowHandle.ToInt64():X}.");
    }

    public void AttentionUpdated(CopilotActivity activity, IntPtr windowHandle, uint flags, uint count)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        WriteDebug($"FlashWindowEx called; state={activity}; Visual Studio HWND=0x{windowHandle.ToInt64():X}; flags=0x{flags:X}; count={count}.");
    }

    public void Error(string area, Exception exception)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"{area} failed: {exception.GetType().Name}; HRESULT=0x{exception.HResult:X8}.");
        WriteDebug($"{area} error details: {exception}");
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

    public void SettingsReadFailed(string setting, string error)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Setting read failed; setting={setting}; error={error}");
    }

    public void SettingsMigrationFailed(string error)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Write($"Legacy notification settings migration failed; error={error}");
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

    public void NotificationSettingsApplied(CopilotNotificationSettings settings)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        WriteDebug($"Notification settings applied; {settings.Describe()}.");
    }

    public void NotificationDecision(CopilotActivity activity, bool isForeground, string decision)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        WriteDebug($"Notification decision; state={activity}; foreground={isForeground}; decision={decision}.");
    }

    public void NotificationLaunch(CopilotActivity activity, string helperPath, int processId, IntPtr windowHandle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        WriteDebug($"Toast helper launch; state={activity}; PID={processId}; Visual Studio HWND=0x{windowHandle.ToInt64():X}; helper={helperPath}.");
    }

    private void WriteDebug(string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (_debugInformationEnabled)
        {
            Write(message);
        }
    }

    private void Write(string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        ActivityLog.LogInformation(PaneName, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}");

        try
        {
            var pane = GetPane();
            pane.OutputString($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch (COMException exception)
        {
            _pane = null;
            ActivityLog.LogError(PaneName, $"Output window logging failed: {exception.GetType().Name}; HRESULT=0x{exception.HResult:X8}.");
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