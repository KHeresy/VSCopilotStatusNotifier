using System.Diagnostics;
using System.Windows.Threading;
using EnvDTE80;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;

#pragma warning disable VSEXTPREVIEW_SETTINGS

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
    private readonly object _notificationSettingsLock = new();
    private JoinableTaskFactory _jtf;
    private TaskbarOverlayController _taskbar;
    private TaskbarAttentionController _attention;
    private CopilotToastNotificationController _notifications;
    private IDisposable _foregroundNotificationsSubscription;
    private IDisposable _backgroundNotificationsSubscription;
    private IDisposable _debugInformationSubscription;
    private IReadOnlyList<CopilotNotificationSettingItem> _foregroundNotificationItems;
    private IReadOnlyList<CopilotNotificationSettingItem> _backgroundNotificationItems;
    private VisualStudioWindowProvider _windowProvider;
    private bool? _appliedDebugInformation;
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
        _jtf = package.JoinableTaskFactory;
        await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        var shell = await package.GetServiceAsync(typeof(SVsUIShell)) as IVsUIShell;
        _windowProvider = new VisualStudioWindowProvider(shell, _log);
        _taskbar = new TaskbarOverlayController(_windowProvider.GetHandle, _log);
        _attention = new TaskbarAttentionController(_windowProvider.GetHandle, _log);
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
                _windowProvider.GetHandle,
                _log,
                _jtf);
            _notifications.RepairRegistration();
        }

        VisualStudioExtensibility extensibility = null;
        try
        {
            extensibility = await package.GetServiceAsync<VisualStudioExtensibility, VisualStudioExtensibility>();
            await ReadInitialSettingsAsync(extensibility, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            OnSettingsReadFailed("Unified Settings", ex.Message);
        }

        await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        _wasForeground = IsVisualStudioForeground();
        CopilotDebugSettingsStore.Changed += OnDebugInformationChanged;
        CopilotNotificationSettingsStore.Changed += OnNotificationSettingsChanged;
        ApplyDebugInformation(CopilotDebugSettingsStore.Current);
        ApplyNotificationSettings(CopilotNotificationSettingsStore.Current);
        _log.Started(_windowProvider.GetHandle());

        _monitor.EventsReceived += OnEventsReceived;
        _monitor.SourceAvailable += OnSourceAvailable;
        _monitor.SourceReset += OnSourceReset;
        _monitor.SourceUnavailable += OnSourceUnavailable;
        _stateMachine.TerminalReached += OnTerminalReached;
        _stateMachine.Diagnostic += OnDiagnostic;
        _timer.Tick += OnTimerTick;
        try
        {
            await SubscribeToSettingsAsync(extensibility, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.SettingsReadFailed("Unified Settings subscription", ex.Message);
        }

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
        CopilotDebugSettingsStore.Changed -= OnDebugInformationChanged;
        _foregroundNotificationsSubscription?.Dispose();
        _backgroundNotificationsSubscription?.Dispose();
        _debugInformationSubscription?.Dispose();
        _stateMachine.TerminalReached -= OnTerminalReached;
        _stateMachine.Diagnostic -= OnDiagnostic;
        _monitor.Reset();
        _stateMachine.Reset();
        _attention?.Dispose();
        _notifications?.Dispose();
        _taskbar?.Dispose();
    }

    private async Task ReadInitialSettingsAsync(
        VisualStudioExtensibility extensibility,
        CancellationToken cancellationToken)
    {
        if (extensibility == null)
        {
            OnSettingsReadFailed("Unified Settings", "The VisualStudioExtensibility service is unavailable.");
            return;
        }

        var settings = extensibility.Settings();
        var debugResult = await settings.ReadEffectiveValueAsync(
            CopilotObjectArraySettingDefinitions.DebugInformation,
            cancellationToken);
        if (debugResult.Succeeded)
        {
            CopilotDebugSettingsStore.Update(debugResult.Value);
        }
        else
        {
            OnSettingsReadFailed("copilotStatus.debugInformation", debugResult.Error?.Message);
        }

        var foregroundResult = await settings.ReadEffectiveValueAsync<CopilotNotificationSettingItem>(
            CopilotObjectArraySettingDefinitions.NotificationsForeground,
            cancellationToken);
        if (foregroundResult.Succeeded)
        {
            _foregroundNotificationItems = foregroundResult.Value;
        }
        else
        {
            OnSettingsReadFailed("copilotStatus.notificationsForeground", foregroundResult.Error?.Message);
        }

        var backgroundResult = await settings.ReadEffectiveValueAsync<CopilotNotificationSettingItem>(
            CopilotObjectArraySettingDefinitions.NotificationsBackground,
            cancellationToken);
        if (backgroundResult.Succeeded)
        {
            _backgroundNotificationItems = backgroundResult.Value;
        }
        else
        {
            OnSettingsReadFailed("copilotStatus.notificationsBackground", backgroundResult.Error?.Message);
        }

        if (_foregroundNotificationItems != null && _backgroundNotificationItems != null)
        {
            await MigrateNotificationRowsAsync(settings, cancellationToken);
        }

        TryApplyNotificationSettings();
    }

    private async Task MigrateNotificationRowsAsync(
        SettingsExtensibility settings,
        CancellationToken cancellationToken)
    {
        var foregroundItems = _foregroundNotificationItems;
        var backgroundItems = _backgroundNotificationItems;
        var foregroundRows = CopilotNotificationSettings.MigrateLegacyRows(
            foregroundItems.Select(item => item.ToRow()),
            isForeground: true,
            out var foregroundChanged);
        var backgroundRows = CopilotNotificationSettings.MigrateLegacyRows(
            backgroundItems.Select(item => item.ToRow()),
            isForeground: false,
            out var backgroundChanged);

        if (!foregroundChanged && !backgroundChanged)
        {
            return;
        }

        var migratedForegroundItems = ToSettingItems(foregroundRows);
        var migratedBackgroundItems = ToSettingItems(backgroundRows);

        var response = await settings.WriteAsync(
            batch =>
            {
                if (foregroundChanged)
                {
                    batch.WriteSetting(CopilotObjectArraySettingDefinitions.NotificationsForeground, migratedForegroundItems);
                }

                if (backgroundChanged)
                {
                    batch.WriteSetting(CopilotObjectArraySettingDefinitions.NotificationsBackground, migratedBackgroundItems);
                }
            },
            "Migrate notification rows for the current states",
            cancellationToken);

        if (response.Result != SettingsWriteResponse.ResultCode.Success)
        {
            await _jtf.SwitchToMainThreadAsync();
            OnSettingsMigrationFailed($"Settings write returned {response.Result}.");
            return;
        }

        if (foregroundChanged)
        {
            _foregroundNotificationItems = migratedForegroundItems;
        }

        if (backgroundChanged)
        {
            _backgroundNotificationItems = migratedBackgroundItems;
        }
    }

    private static CopilotNotificationSettingItem[] ToSettingItems(IEnumerable<CopilotNotificationRow> rows)
        => rows.Select(row => new CopilotNotificationSettingItem
        {
            State = row.State,
            Overlay = row.Overlay,
            Flash = row.Flash,
            Toast = row.Toast,
        }).ToArray();

    private async Task SubscribeToSettingsAsync(
        VisualStudioExtensibility extensibility,
        CancellationToken cancellationToken)
    {
        if (extensibility == null)
        {
            return;
        }

        var settings = extensibility.Settings();
        _debugInformationSubscription = await settings.SubscribeAsync(
            CopilotObjectArraySettingDefinitions.DebugInformation,
            cancellationToken,
            result =>
            {
                if (!result.Succeeded)
                {
                    OnSettingsReadFailed("copilotStatus.debugInformation", result.Error?.Message);
                    return;
                }

                CopilotDebugSettingsStore.Update(result.Value);
            });

        _foregroundNotificationsSubscription = await settings.SubscribeAsync<CopilotNotificationSettingItem>(
            CopilotObjectArraySettingDefinitions.NotificationsForeground,
            cancellationToken,
            result =>
            {
                if (!result.Succeeded)
                {
                    OnSettingsReadFailed("copilotStatus.notificationsForeground", result.Error?.Message);
                    return;
                }

                lock (_notificationSettingsLock)
                {
                    _foregroundNotificationItems = result.Value;
                }

                TryApplyNotificationSettings();
            });

        _backgroundNotificationsSubscription = await settings.SubscribeAsync<CopilotNotificationSettingItem>(
            CopilotObjectArraySettingDefinitions.NotificationsBackground,
            cancellationToken,
            result =>
            {
                if (!result.Succeeded)
                {
                    OnSettingsReadFailed("copilotStatus.notificationsBackground", result.Error?.Message);
                    return;
                }

                lock (_notificationSettingsLock)
                {
                    _backgroundNotificationItems = result.Value;
                }

                TryApplyNotificationSettings();
            });
    }

    private void TryApplyNotificationSettings()
    {
        CopilotNotificationSettings settings;
        lock (_notificationSettingsLock)
        {
            if (_foregroundNotificationItems == null || _backgroundNotificationItems == null)
            {
                return;
            }

            var foregroundRows = _foregroundNotificationItems.Select(item => item.ToRow());
            var backgroundRows = _backgroundNotificationItems.Select(item => item.ToRow());
            if (!CopilotNotificationSettings.TryCreate(foregroundRows, backgroundRows, out settings, out var error))
            {
                OnSettingsReadFailed("copilotStatus.notifications", error);
                return;
            }
        }

        CopilotNotificationSettingsStore.Update(settings);
    }

    private void OnSettingsReadFailed(string setting, string error)
    {
        var joinableTaskFactory = _jtf;
        if (joinableTaskFactory == null)
        {
            return;
        }

        joinableTaskFactory.RunAsync(() => LogSettingsReadFailedAsync(joinableTaskFactory, setting, error)).Task.Forget();
    }

    private void OnSettingsMigrationFailed(string error)
    {
        var joinableTaskFactory = _jtf;
        if (joinableTaskFactory == null)
        {
            return;
        }

        joinableTaskFactory.RunAsync(async delegate
        {
            await joinableTaskFactory.SwitchToMainThreadAsync();
            if (!_disposed)
            {
                _log.SettingsMigrationFailed(error);
            }
        }).Task.Forget();
    }

    private async Task LogSettingsReadFailedAsync(JoinableTaskFactory joinableTaskFactory, string setting, string error)
    {
        await joinableTaskFactory.SwitchToMainThreadAsync();
        if (!_disposed)
        {
            _log.SettingsReadFailed(setting, error ?? "Unknown error.");
        }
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

        _stateMachine.BeginPoll();
        _monitor.Poll();
        _stateMachine.Tick(now, _foregroundForCompletion);

        var snapshot = _stateMachine.GetSnapshot(now);
        if (isForegroundNow && snapshot.HasUnacknowledgedTerminal)
        {
            _stateMachine.AcknowledgeTerminal(now, TerminalVisibleDuration);
            snapshot = _stateMachine.GetSnapshot(now);
        }

        var activityChanged = _lastLoggedActivity != snapshot.Activity;
        if (activityChanged)
        {
            _log.ActivityChanged(snapshot.Activity, snapshot.ActiveSessionCount);
            _lastLoggedActivity = snapshot.Activity;
        }

        var overlayEnabled = _notificationSettings.IsOverlayEnabled(snapshot.Activity, isForegroundNow);
        _taskbar?.SetActivity(overlayEnabled ? snapshot.Activity : CopilotActivity.Idle);
        var flashEnabled = _notificationSettings.IsFlashEnabled(snapshot.Activity, isForegroundNow);
        _attention?.SetActivity(snapshot.Activity, flashEnabled);
        if (!_hasObservedActivity)
        {
            _hasObservedActivity = true;
            if (snapshot.Activity == CopilotActivity.Idle)
            {
                _lastNotifiedActivity = CopilotActivity.Idle;
            }
        }

        if (!CopilotNotificationPolicy.ShouldNotify(snapshot.Activity, isForegroundNow, _notificationSettings))
        {
            if (activityChanged)
            {
                _log.NotificationDecision(snapshot.Activity, isForegroundNow, "disabled by settings");
            }

            _lastNotifiedActivity = snapshot.Activity;
        }
        else if (IsTerminalActivity(snapshot.Activity))
        {
            // Terminal toasts are emitted per session when the outcome is reached so that a
            // failed/cancelled session cannot suppress another session's success notification.
            if (activityChanged)
            {
                _log.NotificationDecision(
                    snapshot.Activity,
                    isForegroundNow,
                    "terminal handled by per-session notification");
            }

            _lastNotifiedActivity = snapshot.Activity;
        }
        else if (_lastNotifiedActivity != snapshot.Activity)
        {
            _log.NotificationDecision(
                snapshot.Activity,
                isForegroundNow,
                _notifications == null ? "notification helper unavailable" : "submitting notification");
            _notifications?.Notify(snapshot.Activity, _dte.MainWindow.Caption);
            _lastNotifiedActivity = snapshot.Activity;
        }
        else if (activityChanged)
        {
            _log.NotificationDecision(snapshot.Activity, isForegroundNow, "already notified or suppressed by settings application");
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
        var joinableTaskFactory = _jtf;
        if (joinableTaskFactory == null)
        {
            return;
        }

        joinableTaskFactory.RunAsync(async () =>
        {
            await joinableTaskFactory.SwitchToMainThreadAsync();
            ApplyNotificationSettings(settings);
        }).Task.Forget();
    }

    private void OnDebugInformationChanged(bool enabled)
    {
        var joinableTaskFactory = _jtf;
        if (joinableTaskFactory == null)
        {
            return;
        }

        joinableTaskFactory.RunAsync(async () =>
        {
            await joinableTaskFactory.SwitchToMainThreadAsync();
            ApplyDebugInformation(enabled);
        }).Task.Forget();
    }

    private void ApplyDebugInformation(bool enabled)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || (_appliedDebugInformation.HasValue && _appliedDebugInformation.Value == enabled))
        {
            return;
        }

        _appliedDebugInformation = enabled;
        _log.DebugInformationChanged(enabled);
        if (enabled)
        {
            _log.NotificationSettingsApplied(_notificationSettings);
        }
    }

    private void ApplyNotificationSettings(CopilotNotificationSettings settings)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        _notificationSettings = settings;
        var currentActivity = _stateMachine.GetSnapshot(DateTimeOffset.Now).Activity;
        _lastNotifiedActivity = currentActivity;
        _hasObservedActivity = true;
        _log.NotificationSettingsApplied(settings);
        _log.NotificationDecision(currentActivity, IsVisualStudioForeground(), "suppressed because notification settings were applied");
    }

    private void OnTerminalReached(object sender, CopilotTerminalEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.TerminalObserved(e.Outcome, e.SessionId);

        if (e.Outcome == CopilotTerminalOutcome.Cancelled)
        {
            _log.CancellationObserved();
        }

        var activity = ToActivity(e.Outcome);
        if (activity == CopilotActivity.Idle)
        {
            return;
        }

        if (!CopilotNotificationPolicy.ShouldNotify(activity, e.IsForeground, _notificationSettings))
        {
            _log.NotificationDecision(activity, e.IsForeground, "disabled by settings");
            return;
        }

        if (_notifications == null)
        {
            _log.NotificationDecision(activity, e.IsForeground, "notification helper unavailable");
            return;
        }

        _log.NotificationDecision(activity, e.IsForeground, "submitting per-session terminal notification");
        _notifications.Notify(activity, _dte.MainWindow.Caption);
    }

    private void OnDiagnostic(object sender, CopilotDiagnosticEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.Diagnostic(e.Area, e.Message);
    }

    private static bool IsTerminalActivity(CopilotActivity activity)
        => activity == CopilotActivity.Succeeded ||
           activity == CopilotActivity.Cancelled ||
           activity == CopilotActivity.Failed;

    private static CopilotActivity ToActivity(CopilotTerminalOutcome outcome)
        => outcome switch
        {
            CopilotTerminalOutcome.Succeeded => CopilotActivity.Succeeded,
            CopilotTerminalOutcome.Cancelled => CopilotActivity.Cancelled,
            CopilotTerminalOutcome.Failed => CopilotActivity.Failed,
            _ => CopilotActivity.Idle,
        };

    private bool IsVisualStudioForeground()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var window = _windowProvider?.GetHandle() ?? IntPtr.Zero;
        return window != IntPtr.Zero && NativeMethods.GetForegroundWindow() == window;
    }
}