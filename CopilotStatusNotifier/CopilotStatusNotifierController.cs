using System.Diagnostics;
using System.Windows.Threading;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CopilotStatusNotifier;

internal sealed class CopilotStatusNotifierController : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan TerminalVisibleDuration = TimeSpan.FromSeconds(1);

    private readonly DTE2 _dte;
    private readonly CopilotOutputMonitor _monitor;
    private readonly CopilotStateMachine _stateMachine = new();
    private readonly CopilotStatusNotifierLog _log;
    private readonly DispatcherTimer _timer;
    private TaskbarOverlayController _taskbar;
    private TaskbarAttentionController _attention;
    private CopilotToastNotificationController _notifications;
    private IntPtr _visualStudioWindow;
    private bool _wasForeground;
    private bool _foregroundForCompletion;
    private CopilotActivity? _lastLoggedActivity;
    private CopilotActivity? _lastNotifiedActivity;
    private CopilotNotificationSettings _notificationSettings;
    private bool _hasObservedActivity;
    private bool _disposed;

    public CopilotStatusNotifierController(DTE2 dte)
    {
        _dte = dte;
        _notificationSettings = CopilotNotificationSettingsStore.Current;
        _log = new CopilotStatusNotifierLog(dte);
        _monitor = new CopilotOutputMonitor(dte, _log);
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = PollInterval,
        };
    }

    public async Task StartAsync(AsyncPackage package, CancellationToken cancellationToken)
    {
        await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        _visualStudioWindow = await GetVisualStudioWindowAsync(package);
        _taskbar = new TaskbarOverlayController(_visualStudioWindow, _log);
        _attention = new TaskbarAttentionController(_visualStudioWindow, _log);
        var visualStudioPath = Process.GetCurrentProcess().MainModule?.FileName;
        var extensionDirectory = Path.GetDirectoryName(typeof(CopilotStatusNotifierController).Assembly.Location);
        if (string.IsNullOrEmpty(visualStudioPath) || string.IsNullOrEmpty(extensionDirectory))
        {
            _log.NotificationUnavailable("Could not resolve the Visual Studio or extension path.");
        }
        else
        {
            var helperPath = Path.Combine(extensionDirectory, "Notifications", "CopilotStatusNotifierToastHelper.exe");
            _notifications = new CopilotToastNotificationController(
                helperPath,
                visualStudioPath,
                _visualStudioWindow,
                _log);
        }
        _wasForeground = IsVisualStudioForeground();
        _log.Started(_visualStudioWindow);

        _monitor.EventsReceived += OnEventsReceived;
        _monitor.SourceAvailable += OnSourceAvailable;
        _monitor.SourceReset += OnSourceReset;
        _monitor.SourceUnavailable += OnSourceUnavailable;
        CopilotNotificationSettingsStore.Changed += OnNotificationSettingsChanged;
        ApplyNotificationSettings(CopilotNotificationSettingsStore.Current);
        _stateMachine.TerminalReached += OnTerminalReached;
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _monitor.EventsReceived -= OnEventsReceived;
        _monitor.SourceAvailable -= OnSourceAvailable;
        _monitor.SourceReset -= OnSourceReset;
        _monitor.SourceUnavailable -= OnSourceUnavailable;
        CopilotNotificationSettingsStore.Changed -= OnNotificationSettingsChanged;
        _stateMachine.TerminalReached -= OnTerminalReached;
        _monitor.Reset();
        _stateMachine.Reset();
        _attention?.Dispose();
        _notifications?.Dispose();
        _taskbar?.Dispose();
    }

    private void OnTimerTick(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var isForegroundNow = IsVisualStudioForeground();
        _foregroundForCompletion = _wasForeground && isForegroundNow;

        _monitor.Poll();
        _stateMachine.Tick(now, _foregroundForCompletion);

        var snapshot = _stateMachine.GetSnapshot(now);
        if (isForegroundNow &&
            snapshot.HasUnacknowledgedTerminal &&
            snapshot.TerminalSince.HasValue &&
            now - snapshot.TerminalSince.Value >= TerminalVisibleDuration)
        {
            _stateMachine.AcknowledgeTerminal();
            snapshot = _stateMachine.GetSnapshot(now);
        }

        if (_lastLoggedActivity != snapshot.Activity)
        {
            _log.ActivityChanged(snapshot.Activity, snapshot.ActiveSessionCount);
            _lastLoggedActivity = snapshot.Activity;
        }

        _taskbar?.SetActivity(snapshot.Activity);
        _attention?.SetActivity(snapshot.Activity, isForegroundNow);
        if (!_hasObservedActivity)
        {
            _hasObservedActivity = true;
            if (snapshot.Activity == CopilotActivity.Idle)
            {
                _lastNotifiedActivity = CopilotActivity.Idle;
            }
        }

        if (!CopilotNotificationPolicy.ShouldNotify(snapshot.Activity, _notificationSettings))
        {
            _lastNotifiedActivity = null;
        }
        else if (_lastNotifiedActivity != snapshot.Activity)
        {
            _notifications?.Notify(snapshot.Activity, _dte.MainWindow.Caption);
            _lastNotifiedActivity = snapshot.Activity;
        }

        _wasForeground = isForegroundNow;
    }

    private void OnEventsReceived(object sender, CopilotEventsReceivedEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        foreach (var copilotEvent in e.Events)
        {
            _log.EventObserved(copilotEvent);
            _stateMachine.Process(copilotEvent, _foregroundForCompletion);
        }
    }

    private void OnSourceAvailable(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.SourceAvailable();
    }

    private void OnSourceReset(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        _stateMachine.Reset();
        _lastNotifiedActivity = null;
        _hasObservedActivity = false;
        _attention?.Reset();
        _taskbar?.SetActivity(CopilotActivity.Idle);
        _log.SourceReset();
    }

    private void OnSourceUnavailable(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        _stateMachine.Reset();
        _lastNotifiedActivity = null;
        _hasObservedActivity = false;
        _attention?.Reset();
        _taskbar?.SetActivity(CopilotActivity.Idle);
        _log.SourceUnavailable();
    }

    private void OnNotificationSettingsChanged(CopilotNotificationSettings settings)
    {
        _timer.Dispatcher.BeginInvoke(new Action(() => ApplyNotificationSettings(settings)));
    }

    private void ApplyNotificationSettings(CopilotNotificationSettings settings)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        _notificationSettings = settings;
        _lastNotifiedActivity = _stateMachine.GetSnapshot(DateTimeOffset.Now).Activity;
        _hasObservedActivity = true;
    }

    private void OnTerminalReached(object sender, CopilotTerminalEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.TerminalObserved(e.Outcome);

        if (e.Outcome == CopilotTerminalOutcome.Cancelled)
        {
            _log.CancellationObserved();
        }
    }

    private bool IsVisualStudioForeground()
        => _visualStudioWindow != IntPtr.Zero &&
           NativeMethods.GetForegroundWindow() == _visualStudioWindow;

    private static async Task<IntPtr> GetVisualStudioWindowAsync(AsyncPackage package)
    {
        await package.JoinableTaskFactory.SwitchToMainThreadAsync();

                var shell = await package.GetServiceAsync(typeof(SVsUIShell)) as IVsUIShell;
        if (shell != null)
        {
            shell.GetDialogOwnerHwnd(out var hwnd);
            if (hwnd != IntPtr.Zero)
            {
                return hwnd;
            }
        }

        return Process.GetCurrentProcess().MainWindowHandle;
    }
}