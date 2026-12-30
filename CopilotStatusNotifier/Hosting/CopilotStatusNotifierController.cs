using System.Diagnostics;
using System.Windows.Threading;
using EnvDTE80;
using Microsoft.VisualStudio.ComponentModelHost;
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
    private readonly uint _currentProcessId = unchecked((uint)Process.GetCurrentProcess().Id);
    private readonly CopilotSourceCoordinator _sourceCoordinator;
    private readonly ICopilotClock _clock;
    private AsyncPackage _package;
    private CopilotPrimarySourceHost _primaryHost;
    private CopilotSourceCoordinator _harnessPrimaryCoordinator;
    private CopilotSourceCoordinator _shadowCoordinator;
    private CopilotShadowDiagnostics _shadowDiagnostics;
    private readonly CopilotStatusNotifierLog _log;
    private readonly DispatcherTimer _timer;
    private readonly object _notificationSettingsLock = new();
    private JoinableTaskFactory _jtf;
    private CopilotNotificationCoordinator _notificationCoordinator;
    private IDisposable _foregroundNotificationsSubscription;
    private IDisposable _backgroundNotificationsSubscription;
    private IDisposable _debugInformationSubscription;
    private IDisposable _primarySourceSubscription;
    private bool _primarySourceChangeInProgress;
    private CopilotPrimarySourceKind? _pendingPrimarySource;
    private IReadOnlyList<CopilotNotificationSettingItem> _foregroundNotificationItems;
    private IReadOnlyList<CopilotNotificationSettingItem> _backgroundNotificationItems;
    private VisualStudioWindowProvider _windowProvider;
    private bool? _appliedDebugInformation;
    private bool _wasForeground;
    private bool _foregroundForCompletion;
    private CopilotActivity? _lastLoggedActivity;
    private CopilotNotificationSettings _notificationSettings;
    private bool _disposed;

    public CopilotStatusNotifierController(DTE2 dte, ICopilotClock clock = null)
    {
        _dte = dte;
        _clock = clock ?? SystemCopilotClock.Instance;
        var stateCore = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: _clock), _clock);
        _notificationSettings = CopilotNotificationSettingsStore.Current;
        _log = new CopilotStatusNotifierLog(dte);
        var monitor = new CopilotOutputMonitor(dte, _log, _clock);
        var sourceAdapter = new CopilotOutputSourceAdapter(monitor, _clock, _log);
        _sourceCoordinator = new CopilotSourceCoordinator(sourceAdapter, stateCore, log: _log);
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = PollInterval,
        };
    }

    public async Task StartAsync(AsyncPackage package, CancellationToken cancellationToken)
    {
        _package = package;
        _jtf = package.JoinableTaskFactory;
        await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        var shell = await package.GetServiceAsync(typeof(SVsUIShell)) as IVsUIShell;
        _windowProvider = new VisualStudioWindowProvider(shell, _log);
        var taskbar = new TaskbarOverlayController(_windowProvider.GetHandle, _log);
        var attention = new TaskbarAttentionController(_windowProvider.GetHandle, _log);
        CopilotToastNotificationController notifications = null;
        var visualStudioPath = Process.GetCurrentProcess().MainModule?.FileName;
        var extensionDirectory = Path.GetDirectoryName(typeof(CopilotStatusNotifierController).Assembly.Location);
        if (string.IsNullOrEmpty(visualStudioPath) || string.IsNullOrEmpty(extensionDirectory))
        {
            _log.NotificationUnavailable("Could not resolve the Visual Studio or extension path.");
        }
        else
        {
            var helperPath = Path.Combine(extensionDirectory, "Notifications", "CopilotStatusNotifierToastHelper.exe");
            notifications = new CopilotToastNotificationController(
                helperPath,
                visualStudioPath,
                _windowProvider.GetHandle,
                _log,
                _jtf);
            notifications.RepairRegistration();
        }

        _notificationCoordinator = new CopilotNotificationCoordinator(
            new CopilotNotificationDispatcher(taskbar, attention, notifications));
        _notificationCoordinator.DispatchFailed += OnNotificationDispatchFailed;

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

        _timer.Tick += OnTimerTick;
        try
        {
            await SubscribeToSettingsAsync(extensibility, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.SettingsReadFailed("Unified Settings subscription", ex.Message);
        }

        var requestedPrimary = CopilotPrimarySourceSettingsStore.Current;
        if (requestedPrimary == CopilotPrimarySourceKind.Harness)
        {
            _harnessPrimaryCoordinator = await CreateHarnessPrimaryAsync(package, cancellationToken);
            if (_harnessPrimaryCoordinator == null)
            {
                _log.Diagnostic("PrimarySource", "Harness primary unavailable; using Output.");
                requestedPrimary = CopilotPrimarySourceKind.Output;
            }
        }

        _primaryHost = new CopilotPrimarySourceHost(
            _sourceCoordinator,
            _harnessPrimaryCoordinator,
            requestedPrimary,
            (area, exception) => _log.Error(area, exception));
        _primaryHost.TransitionReceived += OnSourceTransitionReceived;
        _primaryHost.StatusChanged += OnSourceStatusChanged;
        _primaryHost.ActiveSourceChanged += OnPrimarySourceChanged;
        _primaryHost.Start();
        _timer.Start();
        _log.Diagnostic(
            "PrimarySource",
            $"Requested={requestedPrimary}; Active={_primaryHost.ActiveSource}; RebuildPending={_primaryHost.IsRebuildPending}.");

        if (requestedPrimary == CopilotPrimarySourceKind.Output)
        {
            await StartHarnessShadowAsync(package, cancellationToken);
        }
        else
        {
            _log.Diagnostic("PrimarySource", "Harness primary active; shadow monitor not started.");
        }

        try
        {
            await SubscribePrimarySourceAsync(extensibility, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.SettingsReadFailed("copilotStatus.primarySource subscription", ex.Message);
        }
    }

    private async Task<CopilotSourceCoordinator> CreateHarnessPrimaryAsync(
        AsyncPackage package,
        CancellationToken cancellationToken)
    {
        try
        {
            var adapter = await CreateHarnessAdapterAsync(package, cancellationToken, CopilotSourceRole.Primary);
            if (adapter == null)
            {
                return null;
            }

            try
            {
                var stateCore = new CopilotStateCoreAdapter(
                    new CopilotStateMachine(clock: _clock),
                    _clock);
                return new CopilotSourceCoordinator(
                    adapter,
                    stateCore,
                    CopilotSourceRole.Primary,
                    _log);
            }
            catch
            {
                adapter.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();
            _log.Error("Harness primary startup", ex);
            return null;
        }
    }

    private async Task<CopilotHarnessSourceAdapter> CreateHarnessAdapterAsync(
        AsyncPackage package,
        CancellationToken cancellationToken,
        CopilotSourceRole role)
    {
        var isShadow = role == CopilotSourceRole.Shadow;
        var area = isShadow ? "HarnessShadow" : "HarnessPrimary";
        var dispatchArea = isShadow ? "HarnessShadowDispatch" : "HarnessPrimaryDispatch";
        var diagnosticPrefix = isShadow ? "Harness shadow" : "Harness primary";
        Action<string, string> writeDiagnostic = isShadow ? _log.ShadowDiagnostic : _log.Diagnostic;

        var componentModel = await package.GetServiceAsync(typeof(SComponentModel)) as IComponentModel;
        await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        if (componentModel == null)
        {
            writeDiagnostic(area, "SComponentModel is unavailable.");
            return null;
        }

        var source = new CopilotHarnessMefObservationSource(
            componentModel,
            _jtf,
            _clock,
            (diagnosticArea, message) => DispatchHarness(
                () => writeDiagnostic(diagnosticArea, message),
                writeDiagnostic,
                dispatchArea));
        return new CopilotHarnessSourceAdapter(
            source,
            _clock,
            _log,
            action => DispatchHarness(action, writeDiagnostic, dispatchArea),
            diagnosticPrefix);
    }

    private async Task StartHarnessShadowAsync(AsyncPackage package, CancellationToken cancellationToken)
    {
        if (!CopilotHarnessShadowFeature.IsEnabled)
        {
            return;
        }

        CopilotHarnessSourceAdapter adapter = null;
        try
        {
            adapter = await CreateHarnessAdapterAsync(package, cancellationToken, CopilotSourceRole.Shadow);
            if (adapter == null)
            {
                return;
            }

            var shadowStateCore = new CopilotStateCoreAdapter(
                new CopilotStateMachine(clock: _clock),
                _clock);
            _shadowDiagnostics = new CopilotShadowDiagnostics(
                shadowStateCore,
                _clock,
                (area, message) => _log.ShadowDiagnostic(area, message),
                ownsStateCore: false);
            _shadowCoordinator = new CopilotSourceCoordinator(
                adapter,
                shadowStateCore,
                CopilotSourceRole.Shadow,
                _log);
            _shadowCoordinator.ShadowEventsReceived += OnShadowEventsReceived;
            _shadowCoordinator.StatusChanged += OnShadowStatusChanged;
            _shadowCoordinator.Start();
            _log.ShadowDiagnostic("HarnessShadow", "started");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();
            _log.Error("Harness shadow startup", ex);
            if (_shadowCoordinator == null)
            {
                adapter?.Dispose();
            }

            DisposeHarnessShadow();
        }
    }

    private void DispatchHarness(Action action, Action<string, string> writeDiagnostic, string dispatchArea)
    {
        var joinableTaskFactory = _jtf;
        if (joinableTaskFactory == null)
        {
            return;
        }

        try
        {
            joinableTaskFactory.RunAsync(async delegate
            {
                try
                {
                    await joinableTaskFactory.SwitchToMainThreadAsync();
                    if (!_disposed)
                    {
                        action();
                    }
                }
                catch (Exception ex)
                {
                    try
                    {
                        await joinableTaskFactory.SwitchToMainThreadAsync();
                        if (!_disposed)
                        {
                            writeDiagnostic(dispatchArea, ex.GetType().Name);
                        }
                    }
                    catch
                    {
                    }
                }
            }).Task.Forget();
        }
        catch (Exception ex)
        {
            try
            {
                writeDiagnostic(dispatchArea, ex.GetType().Name);
            }
            catch
            {
            }
        }
    }

    private void OnShadowEventsReceived(object sender, CopilotSourceEventsEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || _shadowDiagnostics == null)
        {
            return;
        }

        var now = _clock.Now;
        _shadowDiagnostics.ProcessEvents(
            e.Events,
            _foregroundForCompletion,
            now,
            _primaryHost?.GetSnapshot(now) ?? _sourceCoordinator.GetSnapshot(now));
    }

    private void OnShadowStatusChanged(object sender, CopilotSourceStatusEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!_disposed)
        {
            _log.ShadowDiagnostic("HarnessShadowStatus", e.Status.ToString());
        }
    }

    private void DisposeHarnessShadow()
    {
        if (_shadowCoordinator != null)
        {
            _shadowCoordinator.ShadowEventsReceived -= OnShadowEventsReceived;
            _shadowCoordinator.StatusChanged -= OnShadowStatusChanged;
        }

        _shadowDiagnostics?.Dispose();
        _shadowDiagnostics = null;
        _shadowCoordinator?.Dispose();
        _shadowCoordinator = null;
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
        if (_primaryHost != null)
        {
            _primaryHost.TransitionReceived -= OnSourceTransitionReceived;
            _primaryHost.StatusChanged -= OnSourceStatusChanged;
            _primaryHost.ActiveSourceChanged -= OnPrimarySourceChanged;
            _primaryHost.Dispose();
            _primaryHost = null;
        }
        else
        {
            _sourceCoordinator.Dispose();
            _harnessPrimaryCoordinator?.Dispose();
        }

        _harnessPrimaryCoordinator = null;
        CopilotNotificationSettingsStore.Changed -= OnNotificationSettingsChanged;
        CopilotDebugSettingsStore.Changed -= OnDebugInformationChanged;
        CopilotPrimarySourceSettingsStore.Changed -= OnPrimarySourceSettingChanged;
        _foregroundNotificationsSubscription?.Dispose();
        _backgroundNotificationsSubscription?.Dispose();
        _debugInformationSubscription?.Dispose();
        _primarySourceSubscription?.Dispose();
        DisposeHarnessShadow();
        if (_notificationCoordinator != null)
        {
            _notificationCoordinator.DispatchFailed -= OnNotificationDispatchFailed;
            _notificationCoordinator.Dispose();
        }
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
            CopilotSettingDefinitions.DebugInformation,
            cancellationToken);
        if (debugResult.Succeeded)
        {
            CopilotDebugSettingsStore.Update(debugResult.Value);
        }
        else
        {
            OnSettingsReadFailed("copilotStatus.debugInformation", debugResult.Error?.Message);
        }

        var primarySourceResult = await settings.ReadEffectiveValueAsync(
            CopilotSettingDefinitions.PrimarySource,
            cancellationToken);
        if (primarySourceResult.Succeeded)
        {
            CopilotPrimarySourceSettingsStore.Update(
                CopilotPrimarySourceFeature.Parse(primarySourceResult.Value));
        }
        else
        {
            OnSettingsReadFailed("copilotStatus.primarySource", primarySourceResult.Error?.Message);
        }

        var foregroundResult = await settings.ReadEffectiveValueAsync<CopilotNotificationSettingItem>(
            CopilotSettingDefinitions.NotificationsForeground,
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
            CopilotSettingDefinitions.NotificationsBackground,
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
        if (!CopilotNotificationSettings.TryMigrateTables(
            foregroundItems.Select(item => item?.ToRow() ?? default),
            backgroundItems.Select(item => item?.ToRow() ?? default),
            out var foregroundRows,
            out var backgroundRows,
            out var foregroundChanged,
            out var backgroundChanged,
            out var error))
        {
            OnSettingsMigrationFailed(error);
            return;
        }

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
                    batch.WriteSetting(CopilotSettingDefinitions.NotificationsForeground, migratedForegroundItems);
                }

                if (backgroundChanged)
                {
                    batch.WriteSetting(CopilotSettingDefinitions.NotificationsBackground, migratedBackgroundItems);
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
            CopilotSettingDefinitions.DebugInformation,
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
            CopilotSettingDefinitions.NotificationsForeground,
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
            CopilotSettingDefinitions.NotificationsBackground,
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

    private async Task SubscribePrimarySourceAsync(
        VisualStudioExtensibility extensibility,
        CancellationToken cancellationToken)
    {
        if (extensibility == null)
        {
            return;
        }

        CopilotPrimarySourceSettingsStore.Changed += OnPrimarySourceSettingChanged;
        var settings = extensibility.Settings();
        _primarySourceSubscription = await settings.SubscribeAsync(
            CopilotSettingDefinitions.PrimarySource,
            cancellationToken,
            result =>
            {
                if (!result.Succeeded)
                {
                    OnSettingsReadFailed("copilotStatus.primarySource", result.Error?.Message);
                    return;
                }

                CopilotPrimarySourceSettingsStore.Update(
                    CopilotPrimarySourceFeature.Parse(result.Value));
            });
    }

    private void OnPrimarySourceSettingChanged(CopilotPrimarySourceKind source)
    {
        var joinableTaskFactory = _jtf;
        if (joinableTaskFactory == null)
        {
            return;
        }

        joinableTaskFactory.RunAsync(async () =>
        {
            await joinableTaskFactory.SwitchToMainThreadAsync();
            if (_disposed)
            {
                return;
            }

            _pendingPrimarySource = source;
            if (_primarySourceChangeInProgress)
            {
                return;
            }

            _primarySourceChangeInProgress = true;
            try
            {
                while (_pendingPrimarySource.HasValue)
                {
                    var next = _pendingPrimarySource.Value;
                    _pendingPrimarySource = null;
                    try
                    {
                        await ApplyPrimarySourceAsync(joinableTaskFactory, next);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _log.Error("Primary source setting", ex);
                    }
                }
            }
            finally
            {
                _primarySourceChangeInProgress = false;
            }
        }).Task.Forget();
    }

    private async Task ApplyPrimarySourceAsync(JoinableTaskFactory joinableTaskFactory, CopilotPrimarySourceKind requested)
    {
        await joinableTaskFactory.SwitchToMainThreadAsync();
        var host = _primaryHost;
        if (_disposed || host == null)
        {
            return;
        }

        if (requested == CopilotPrimarySourceKind.Harness && _harnessPrimaryCoordinator == null)
        {
            var package = _package;
            if (package == null)
            {
                return;
            }

            var coordinator = await CreateHarnessPrimaryAsync(package, CancellationToken.None);
            if (_disposed || _primaryHost == null)
            {
                coordinator?.Dispose();
                return;
            }

            if (coordinator == null)
            {
                _log.Diagnostic("PrimarySource", "Harness primary unavailable; keeping Output.");
                return;
            }

            _harnessPrimaryCoordinator = coordinator;
            host.SetHarnessCoordinator(coordinator);
        }

        host.SwitchTo(requested, "setting-changed");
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

            var foregroundRows = _foregroundNotificationItems.Select(item => item?.ToRow() ?? default);
            var backgroundRows = _backgroundNotificationItems.Select(item => item?.ToRow() ?? default);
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

        var primaryHost = _primaryHost;
        if (primaryHost == null)
        {
            return;
        }

        var now = _clock.Now;
        var isForegroundNow = IsVisualStudioForeground();
        var returnedToForeground = !_wasForeground && isForegroundNow;
        _foregroundForCompletion = _wasForeground && isForegroundNow;

        primaryHost.Poll(_foregroundForCompletion);
        var tickTransition = primaryHost.Tick(new CopilotStateCoreTick(now, _foregroundForCompletion));
        var suppressNotifications = primaryHost.IsRebuildPending;
        PublishTransition(tickTransition, suppressNotifications);

        var snapshot = tickTransition.Snapshot;
        var shouldAcknowledgeTerminal = isForegroundNow && snapshot.HasUnacknowledgedTerminal;
        if (shouldAcknowledgeTerminal)
        {
            primaryHost.AcknowledgeTerminal(now, TerminalVisibleDuration);
            snapshot = primaryHost.GetSnapshot(now);
        }

        if (shouldAcknowledgeTerminal)
        {
            _shadowDiagnostics?.AcknowledgeTerminal(now, TerminalVisibleDuration);
        }

        _shadowDiagnostics?.Tick(now, _foregroundForCompletion, snapshot);

        var activityChanged = _lastLoggedActivity != snapshot.Activity;
        if (activityChanged)
        {
            _log.ActivityChanged(snapshot.Activity, snapshot.ActiveSessionCount);
            _lastLoggedActivity = snapshot.Activity;
        }

        try
        {
            if (returnedToForeground)
            {
                _notificationCoordinator.OnReturnedToForeground(snapshot.Activity);
            }

            if (suppressNotifications)
            {
                if (activityChanged)
                {
                    _log.NotificationDecision(
                        snapshot.Activity,
                        isForegroundNow,
                        "suppressed while rebuilding primary source state");
                }

                return;
            }

            var notificationPlan = _notificationCoordinator.DispatchSnapshot(
                snapshot.Activity,
                isForegroundNow,
                _notificationSettings,
                GetVisualStudioTitle);
            if (notificationPlan.ToastDecision == CopilotToastDecision.Notify)
            {
                _log.NotificationDecision(
                    snapshot.Activity,
                    isForegroundNow,
                    _notificationCoordinator.IsToastAvailable ? "submitting notification" : "notification helper unavailable");
            }
            else if (activityChanged)
            {
                var reason = notificationPlan.ToastDecision switch
                {
                    CopilotToastDecision.Disabled => "disabled by settings",
                    CopilotToastDecision.TerminalHandledPerSession => "terminal handled by per-session notification",
                    _ => "already notified or suppressed by settings application",
                };
                _log.NotificationDecision(snapshot.Activity, isForegroundNow, reason);
            }
        }
        finally
        {
            if (suppressNotifications)
            {
                primaryHost.CompleteRebuild();
            }

            _wasForeground = isForegroundNow;
        }
    }

    private void OnSourceTransitionReceived(object sender, CopilotSourceTransitionEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        _log.EventObserved(e.Event);
        try
        {
            PublishTransition(e.Transition, _primaryHost?.IsRebuildPending == true);
        }
        catch (Exception ex)
        {
            // A side-effect failure must not skip later events in this batch.
            _log.Error("Copilot event transition", ex);
        }
    }

    private void OnSourceStatusChanged(object sender, CopilotSourceStatusEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var isHarnessPrimary = _primaryHost?.ActiveSource == CopilotPrimarySourceKind.Harness;
        switch (e.Status)
        {
            case CopilotSourceStatus.Available:
                if (isHarnessPrimary)
                {
                    _log.Diagnostic("PrimarySource", "Harness primary available.");
                }
                else
                {
                    _log.SourceAvailable();
                }

                break;
            case CopilotSourceStatus.Reset:
                ResetNotificationState();
                if (isHarnessPrimary)
                {
                    _log.Diagnostic("PrimarySource", "Harness primary reset.");
                }
                else
                {
                    _log.SourceReset();
                }

                break;
            case CopilotSourceStatus.Unavailable:
                ResetNotificationState();
                if (isHarnessPrimary)
                {
                    _log.Diagnostic("PrimarySource", "Harness primary unavailable.");
                }
                else
                {
                    _log.SourceUnavailable();
                }

                break;
        }
    }

    private void OnPrimarySourceChanged(object sender, CopilotPrimarySourceChangedEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        ResetNotificationState();
        _lastLoggedActivity = null;
        if (e.Current == CopilotPrimarySourceKind.Harness)
        {
            DisposeHarnessShadow();
        }

        _log.Diagnostic(
            "PrimarySource",
            $"{e.Previous}->{e.Current}; reason={e.Reason}; rebuild pending.");
    }

    private void ResetNotificationState()
    {
        // The coordinator has already cleared the projection without a terminal outcome.
        _notificationCoordinator?.Reset();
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
        var currentActivity = (_primaryHost?.GetSnapshot(_clock.Now)
            ?? _sourceCoordinator.GetSnapshot(_clock.Now)).Activity;
        _notificationCoordinator?.ApplySettings(currentActivity);
        _log.NotificationSettingsApplied(settings);
        _log.NotificationDecision(currentActivity, IsVisualStudioForeground(), "suppressed because notification settings were applied");
    }

    private void PublishTransition(CopilotStateCoreTransition transition, bool suppressNotifications = false)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        foreach (var output in transition.Outputs)
        {
            if (output.Kind == CopilotStateCoreOutputKind.Diagnostic)
            {
                OnDiagnostic(this, output.Diagnostic);
            }
            else if (output.Kind == CopilotStateCoreOutputKind.TerminalReached)
            {
                OnTerminalReached(this, output.Terminal, suppressNotifications);
            }
        }
    }

    private void OnTerminalReached(
        object sender,
        CopilotTerminalEventArgs e,
        bool suppressNotification = false)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.TerminalObserved(e.Outcome, e.SessionId);

        if (e.Outcome == CopilotTerminalOutcome.Cancelled)
        {
            _log.CancellationObserved();
        }

        if (e.Outcome == CopilotTerminalOutcome.None)
        {
            return;
        }

        var activity = CopilotNotificationPolicy.ToActivity(e.Outcome);
        if (suppressNotification)
        {
            _log.NotificationDecision(
                activity,
                e.IsForeground,
                "suppressed while rebuilding primary source state");
            return;
        }

        var decision = _notificationCoordinator.DispatchTerminal(
            e,
            _notificationSettings,
            GetVisualStudioTitle);
        if (decision == CopilotToastDecision.Disabled)
        {
            _log.NotificationDecision(activity, e.IsForeground, "disabled by settings");
        }
        else if (!_notificationCoordinator.IsToastAvailable)
        {
            _log.NotificationDecision(activity, e.IsForeground, "notification helper unavailable");
        }
        else
        {
            _log.NotificationDecision(activity, e.IsForeground, "submitting per-session terminal notification");
        }
    }

    private void OnNotificationDispatchFailed(object sender, CopilotNotificationErrorEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.Error($"Notification {e.Channel}", e.Exception);
    }

    private void OnDiagnostic(object sender, CopilotDiagnosticEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _log.Diagnostic(e.Area, e.Message);
    }

    private string GetVisualStudioTitle()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return _dte.MainWindow.Caption;
    }

    private bool IsVisualStudioForeground()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var foregroundWindow = NativeMethods.GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero)
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(foregroundWindow, out var foregroundProcessId);
        if (foregroundProcessId == _currentProcessId)
        {
            return true;
        }

        var window = _windowProvider?.GetHandle() ?? IntPtr.Zero;
        return window != IntPtr.Zero && foregroundWindow == window;
    }
}