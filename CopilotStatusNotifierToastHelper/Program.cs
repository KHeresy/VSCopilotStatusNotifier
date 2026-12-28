using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CopilotStatusNotifier;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace CopilotStatusNotifierToastHelper;

internal static class Program
{
    private const string AppUserModelIdPrefix = "Heresy.CopilotStatusNotifier.Toast";
    private const string NotificationDisplayName = "Copilot Status Notifier";
    private const string VisualStudioTitleEnvironmentVariable = "COPILOT_STATUS_VS_TITLE";
    private const string NotificationActivationArgumentPrefix = "----AppNotificationActivated:";
    private const string LocalServer32CommandSuffix = " ----AppNotificationActivated:";
    private const string AppUserModelIdRegistryPath = @"Software\Classes\AppUserModelId\";
    private const string ComClassRegistryPath = @"Software\Classes\CLSID\";
    private const string ActivatorExecutablePathValueName = "CopilotStatusNotifierToastHelperPath";
    private static readonly TimeSpan ActivationWaitTimeout = TimeSpan.FromSeconds(10);
    private const int ShowWindowRestore = 9;
    private const uint QsAllInput = 0x04FF;
    private const uint MwmoInputAvailable = 0x0004;
    private const uint PmRemove = 0x0001;
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;
    private static int _activationHandled;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr WindowHandle;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int PointX;
        public int PointY;
        public uint Private;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appUserModelId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint MsgWaitForMultipleObjectsEx(
        uint count,
        IntPtr[] handles,
        uint milliseconds,
        uint wakeMask,
        uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(
        out NativeMessage message,
        IntPtr windowHandle,
        uint minimumMessage,
        uint maximumMessage,
        uint removeMessage);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref NativeMessage message);

    [STAThread]
    private static int Main(string[] args)
    {
        DispatcherQueueController? dispatcherQueueController = null;
        try
        {
            Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(GetAppUserModelId()));
            dispatcherQueueController = DispatcherQueueController.CreateOnCurrentThread();

            var manager = AppNotificationManager.Default;
            var notificationActivationCompleted = new ManualResetEventSlim();
            var notificationActivationExitCode = 0;
            manager.NotificationInvoked += (_, notificationArgs) =>
            {
                try
                {
                    HandleActivation(manager, notificationArgs);
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Notification activation failed: {exception.GetType().Name}; HRESULT=0x{exception.HResult:X8}.");
                    notificationActivationExitCode = 2;
                }
                finally
                {
                    notificationActivationCompleted.Set();
                }
            };
            RegisterNotifications(manager);

            var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activatedArgs.Kind == ExtendedActivationKind.AppNotification)
            {
                HandleActivation(manager, (AppNotificationActivatedEventArgs)activatedArgs.Data);
                manager.Unregister();
                return 0;
            }

            if (args.Any(static argument => argument.StartsWith(
                    NotificationActivationArgumentPrefix,
                    StringComparison.Ordinal)))
            {
                if (!WaitForNotificationActivation(notificationActivationCompleted, ActivationWaitTimeout))
                {
                    Console.Error.WriteLine("Timed out waiting for the notification activation event.");
                    manager.Unregister();
                    return 3;
                }

                manager.Unregister();
                return notificationActivationExitCode;
            }

            if (args.Length == 1 && string.Equals(args[0], "--unregister", StringComparison.Ordinal))
            {
                manager.Unregister();
                return 0;
            }

            if (args.Length == 1 && string.Equals(args[0], "--repair", StringComparison.Ordinal))
            {
                CleanupStaleNotifications(manager);
                return 0;
            }

            if (args.Length == 2 && string.Equals(args[0], "--clear", StringComparison.Ordinal))
            {
                return ClearGroup(manager, args[1]);
            }

            if (args.Length == 2 && string.Equals(args[0], "--dismiss", StringComparison.Ordinal))
            {
                return DismissGroup(manager, args[1]);
            }

            if (args.Length < 5 || args.Length > 7 || !string.Equals(args[0], "--notify", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Expected --notify <activity> <devenv-path> <process-id> <window-handle> [<group> [<process-start-time>]], --clear <group>, --dismiss <group>, --repair, or --unregister.");
                return 1;
            }

            return ShowNotification(manager, args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"{exception.GetType().Name}; HRESULT=0x{exception.HResult:X8}.");
            return 2;
        }
        finally
        {
            dispatcherQueueController?.ShutdownQueue();
        }
    }

    private static bool WaitForNotificationActivation(ManualResetEventSlim completed, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        var handles = new[] { completed.WaitHandle.SafeWaitHandle.DangerousGetHandle() };
        while (!completed.IsSet)
        {
            var remaining = timeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            var waitMilliseconds = (uint)Math.Ceiling(remaining.TotalMilliseconds);
            var waitResult = MsgWaitForMultipleObjectsEx(
                1,
                handles,
                waitMilliseconds,
                QsAllInput,
                MwmoInputAvailable);
            if (waitResult == WaitObject0)
            {
                return true;
            }

            if (waitResult == WaitTimeout)
            {
                return completed.IsSet;
            }

            if (waitResult != WaitObject0 + 1)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            while (PeekMessage(out var message, IntPtr.Zero, 0, 0, PmRemove))
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }

        return true;
    }

    private static void HandleActivation(AppNotificationManager manager, AppNotificationActivatedEventArgs args)
    {
        if (!args.Arguments.TryGetValue(CopilotToastNotificationProtocol.VisualStudioPathArgument, out var visualStudioPath) ||
            !string.Equals(Path.GetFileName(visualStudioPath), "devenv.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(visualStudioPath))
        {
            RemoveStaleGroup(manager, args);
            return;
        }

        if (Interlocked.Exchange(ref _activationHandled, 1) != 0)
        {
            return;
        }

        var decision = TryActivateExistingInstance(args, visualStudioPath);
        if (decision == CopilotToastActivationDecision.InstanceGone)
        {
            RemoveStaleGroup(manager, args);
        }
    }

    private static void RemoveStaleGroup(AppNotificationManager manager, AppNotificationActivatedEventArgs args)
    {
        if (args.Arguments.TryGetValue(CopilotToastNotificationProtocol.NotificationGroupArgument, out var group) &&
            !string.IsNullOrEmpty(group))
        {
            try
            {
                manager.RemoveByGroupAsync(group).AsTask().GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Unable to remove stale notification group: {exception.GetType().Name}.");
            }

            if (CopilotToastNotificationProtocol.TryParseGroupId(group, out var groupProcessId))
            {
                RemoveLegacyNotificationsForProcess(manager, groupProcessId);
            }

            return;
        }

        if (args.Arguments.TryGetValue(CopilotToastNotificationProtocol.VisualStudioProcessIdArgument, out var processIdValue) &&
            int.TryParse(processIdValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId) &&
            processId > 0)
        {
            RemoveLegacyNotificationsForProcess(manager, processId);
        }
    }

    private static void RemoveLegacyNotificationsForProcess(AppNotificationManager manager, int processId)
    {
        try
        {
            var notifications = manager.GetAllAsync().AsTask().GetAwaiter().GetResult();
            foreach (var notification in notifications)
            {
                if (!string.IsNullOrEmpty(notification.Group) ||
                    !CopilotToastNotificationProtocol.TryGetLegacyProcessId(notification.Payload, out var legacyProcessId) ||
                    legacyProcessId != processId)
                {
                    continue;
                }

                try
                {
                    manager.RemoveByIdAsync(notification.Id).AsTask().GetAwaiter().GetResult();
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Unable to remove stale notification: {exception.GetType().Name}.");
                }
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Unable to inspect notifications: {exception.GetType().Name}.");
        }
    }

    private static CopilotToastActivationDecision TryActivateExistingInstance(
        AppNotificationActivatedEventArgs args,
        string visualStudioPath)
    {
        if (!args.Arguments.TryGetValue(CopilotToastNotificationProtocol.VisualStudioProcessIdArgument, out var processIdValue) ||
            !int.TryParse(processIdValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId) ||
            processId <= 0)
        {
            return CopilotToastActivationDecision.InstanceGone;
        }

        Process visualStudioProcess;
        try
        {
            visualStudioProcess = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return CopilotToastActivationDecision.InstanceGone;
        }

        using (visualStudioProcess)
        {
            bool processExists;
            try
            {
                processExists = !visualStudioProcess.HasExited;
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                return CopilotToastActivationDecision.InstanceGone;
            }

            if (!processExists)
            {
                return CopilotToastActivationDecision.InstanceGone;
            }

            bool processPathMatches;
            try
            {
                var mainModulePath = visualStudioProcess.MainModule?.FileName;
                processPathMatches = !string.IsNullOrEmpty(mainModulePath) &&
                    string.Equals(
                        Path.GetFullPath(mainModulePath),
                        Path.GetFullPath(visualStudioPath),
                        StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception || exception is ArgumentException || exception is NotSupportedException || exception is PathTooLongException)
            {
                return CopilotToastActivationDecision.ActivationFailed;
            }

            var processStartTimeMatches = true;
            if (args.Arguments.TryGetValue(CopilotToastNotificationProtocol.VisualStudioProcessStartTimeArgument, out var startTimeValue) &&
                long.TryParse(startTimeValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expectedStartTimeTicks) &&
                expectedStartTimeTicks > 0)
            {
                try
                {
                    processStartTimeMatches = visualStudioProcess.StartTime.ToUniversalTime().Ticks == expectedStartTimeTicks;
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return CopilotToastActivationDecision.ActivationFailed;
                }
            }

            var hasStoredWindowHandle = false;
            var storedWindowHandle = IntPtr.Zero;
            if (args.Arguments.TryGetValue(CopilotToastNotificationProtocol.VisualStudioWindowHandleArgument, out var windowHandleValue) &&
                long.TryParse(windowHandleValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var windowHandleNumber) &&
                windowHandleNumber != 0)
            {
                hasStoredWindowHandle = true;
                storedWindowHandle = new IntPtr(windowHandleNumber);
            }

            var storedWindowOwned = hasStoredWindowHandle && IsOwnedWindow(storedWindowHandle, processId);
            var mainWindowOwned = false;
            if (!hasStoredWindowHandle)
            {
                try
                {
                    mainWindowOwned = IsOwnedWindow(visualStudioProcess.MainWindowHandle, processId);
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    mainWindowOwned = false;
                }
            }

            var decision = CopilotToastActivationPolicy.Decide(
                true,
                processPathMatches,
                processStartTimeMatches,
                hasStoredWindowHandle,
                storedWindowOwned,
                mainWindowOwned);
            if (decision != CopilotToastActivationDecision.ActivateWindow)
            {
                return decision;
            }

            IntPtr windowHandle;
            if (hasStoredWindowHandle)
            {
                windowHandle = storedWindowHandle;
            }
            else
            {
                try
                {
                    windowHandle = visualStudioProcess.MainWindowHandle;
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return CopilotToastActivationDecision.ActivationFailed;
                }
            }

            // Only restore when minimized; SW_RESTORE on a maximized window un-maximizes it,
            // which would change the Visual Studio window size when activating from a notification.
            if (IsIconic(windowHandle))
            {
                ShowWindow(windowHandle, ShowWindowRestore);
            }

            return SetForegroundWindow(windowHandle)
                ? CopilotToastActivationDecision.ActivateWindow
                : CopilotToastActivationDecision.ActivationFailed;
        }
    }

    private static int ShowNotification(AppNotificationManager manager, string[] args)
    {
        var message = GetMessage(args[1]);
        if (message == null)
        {
            Console.Error.WriteLine("Unsupported notification activity.");
            return 1;
        }

        var visualStudioTitle = Environment.GetEnvironmentVariable(VisualStudioTitleEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(visualStudioTitle))
        {
            Console.Error.WriteLine("The Visual Studio window title is unavailable.");
            return 1;
        }

        var visualStudioPath = args[2];
        if (!int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId) || processId <= 0)
        {
            Console.Error.WriteLine("The Visual Studio process identifier is invalid.");
            return 1;
        }

        if (!long.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var windowHandleValue))
        {
            Console.Error.WriteLine("The Visual Studio window handle is invalid.");
            return 1;
        }

        var group = args.Length >= 6 ? args[5] : null;
        var processStartTimeTicks = 0L;
        if (args.Length >= 7 &&
            !long.TryParse(args[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out processStartTimeTicks))
        {
            Console.Error.WriteLine("The Visual Studio process start time is invalid.");
            return 1;
        }

        if (!string.IsNullOrEmpty(group))
        {
            var closedEvent = OpenClosedEvent(group);
            try
            {
                if (closedEvent != null && closedEvent.WaitOne(0))
                {
                    return CopilotToastNotificationProtocol.SkippedExitCode;
                }

                using var mutex = new Mutex(false, CopilotToastNotificationProtocol.GetGroupMutexName(group));
                if (!TryAcquireMutex(mutex, CopilotToastNotificationProtocol.NotifyMutexTimeoutMilliseconds))
                {
                    return CopilotToastNotificationProtocol.SkippedExitCode;
                }

                try
                {
                    if (closedEvent == null)
                    {
                        closedEvent = OpenClosedEvent(group);
                    }

                    if (closedEvent != null && closedEvent.WaitOne(0))
                    {
                        return CopilotToastNotificationProtocol.SkippedExitCode;
                    }

                    if (!IsVisualStudioProcessAlive(processId, visualStudioPath, processStartTimeTicks))
                    {
                        return CopilotToastNotificationProtocol.SkippedExitCode;
                    }

                    manager.Show(BuildNotification(
                        args[1],
                        visualStudioPath,
                        processId,
                        windowHandleValue,
                        visualStudioTitle,
                        message,
                        group,
                        processStartTimeTicks));

                    closedEvent ??= OpenClosedEvent(group);
                    if (closedEvent != null && closedEvent.WaitOne(0))
                    {
                        try
                        {
                            manager.RemoveByGroupAsync(group).AsTask().GetAwaiter().GetResult();
                        }
                        catch (Exception exception)
                        {
                            Console.Error.WriteLine($"Unable to remove notification group: {exception.GetType().Name}.");
                        }
                    }

                    return 0;
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
            finally
            {
                closedEvent?.Dispose();
            }
        }

        manager.Show(BuildNotification(
            args[1],
            visualStudioPath,
            processId,
            windowHandleValue,
            visualStudioTitle,
            message,
            null,
            0));
        return 0;
    }

    private static AppNotification BuildNotification(
        string activity,
        string visualStudioPath,
        int processId,
        long windowHandleValue,
        string visualStudioTitle,
        string message,
        string? group,
        long processStartTimeTicks)
    {
        var builder = new AppNotificationBuilder()
            .AddArgument(CopilotToastNotificationProtocol.VisualStudioPathArgument, visualStudioPath)
            .AddArgument(CopilotToastNotificationProtocol.VisualStudioProcessIdArgument, processId.ToString(CultureInfo.InvariantCulture))
            .AddArgument(CopilotToastNotificationProtocol.VisualStudioWindowHandleArgument, windowHandleValue.ToString(CultureInfo.InvariantCulture))
            .AddText("Copilot Status Notifier")
            .AddText(visualStudioTitle)
            .AddText(message);

        if (!string.IsNullOrEmpty(group))
        {
            builder.AddArgument(CopilotToastNotificationProtocol.NotificationGroupArgument, group);
        }

        if (processStartTimeTicks > 0)
        {
            builder.AddArgument(
                CopilotToastNotificationProtocol.VisualStudioProcessStartTimeArgument,
                processStartTimeTicks.ToString(CultureInfo.InvariantCulture));
        }

        var iconPath = GetIconPath(activity);
        if (iconPath != null && File.Exists(iconPath))
        {
            builder.SetAppLogoOverride(
                new Uri(iconPath),
                AppNotificationImageCrop.Default,
                "Copilot status");
        }

        var notification = builder.BuildNotification();
        if (!string.IsNullOrEmpty(group))
        {
            notification.Group = group;
        }

        return notification;
    }

    private static EventWaitHandle? OpenClosedEvent(string group)
    {
        try
        {
            return EventWaitHandle.OpenExisting(CopilotToastNotificationProtocol.GetClosedEventName(group));
        }
        catch (Exception exception) when (exception is WaitHandleCannotBeOpenedException || exception is UnauthorizedAccessException || exception is IOException || exception is ArgumentException)
        {
            return null;
        }
    }

    private static bool TryAcquireMutex(Mutex mutex, int timeoutMilliseconds)
    {
        try
        {
            return mutex.WaitOne(timeoutMilliseconds);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private static int ClearGroup(AppNotificationManager manager, string group)
        => RemoveGroupNotifications(manager, group, signalClosed: true);

    private static int DismissGroup(AppNotificationManager manager, string group)
        => RemoveGroupNotifications(manager, group, signalClosed: false);

    private static int RemoveGroupNotifications(AppNotificationManager manager, string group, bool signalClosed)
    {
        if (string.IsNullOrEmpty(group))
        {
            Console.Error.WriteLine("The notification group is invalid.");
            return 1;
        }

        if (signalClosed)
        {
            try
            {
                using var closedEvent = new EventWaitHandle(
                    false,
                    EventResetMode.ManualReset,
                    CopilotToastNotificationProtocol.GetClosedEventName(group));
                closedEvent.Set();
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException || exception is IOException || exception is ArgumentException)
            {
                Console.Error.WriteLine($"Unable to signal notification group closure: {exception.GetType().Name}.");
            }
        }

        using var mutex = new Mutex(false, CopilotToastNotificationProtocol.GetGroupMutexName(group));
        var acquired = TryAcquireMutex(mutex, CopilotToastNotificationProtocol.ClearMutexTimeoutMilliseconds);
        try
        {
            manager.RemoveByGroupAsync(group).AsTask().GetAwaiter().GetResult();
            if (CopilotToastNotificationProtocol.TryParseGroupId(group, out var processId))
            {
                RemoveLegacyNotificationsForProcess(manager, processId);
            }

            return 0;
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static void CleanupStaleNotifications(AppNotificationManager manager)
    {
        try
        {
            var notifications = manager.GetAllAsync().AsTask().GetAwaiter().GetResult();
            var staleGroups = new HashSet<string>(StringComparer.Ordinal);
            var staleIds = new List<uint>();
            foreach (var notification in notifications)
            {
                try
                {
                    var group = notification.Group;
                    if (!string.IsNullOrEmpty(group))
                    {
                        if (CopilotToastNotificationProtocol.TryParseGroupId(group, out var processId) &&
                            !IsVisualStudioProcessAlive(processId, null, GetNotificationProcessStartTime(notification)))
                        {
                            staleGroups.Add(group);
                        }

                        continue;
                    }

                    if (CopilotToastNotificationProtocol.TryGetLegacyProcessId(notification.Payload, out var legacyProcessId) &&
                        !IsVisualStudioProcessAlive(legacyProcessId, null, GetNotificationProcessStartTime(notification)))
                    {
                        staleIds.Add(notification.Id);
                    }
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Unable to inspect a notification: {exception.GetType().Name}.");
                }
            }

            foreach (var group in staleGroups)
            {
                try
                {
                    manager.RemoveByGroupAsync(group).AsTask().GetAwaiter().GetResult();
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Unable to remove stale notification group: {exception.GetType().Name}.");
                }
            }

            foreach (var id in staleIds)
            {
                try
                {
                    manager.RemoveByIdAsync(id).AsTask().GetAwaiter().GetResult();
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Unable to remove stale notification: {exception.GetType().Name}.");
                }
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Unable to clean up stale notifications: {exception.GetType().Name}.");
        }
    }

    private static long GetNotificationProcessStartTime(AppNotification notification)
        => CopilotToastNotificationProtocol.TryGetProcessStartTime(notification.Payload, out var startTimeTicks)
            ? startTimeTicks
            : 0;

    private static bool IsVisualStudioProcessAlive(int processId, string? visualStudioPath, long expectedStartTimeTicks = 0)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            try
            {
                if (process.HasExited)
                {
                    return false;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(visualStudioPath))
            {
                try
                {
                    var mainModulePath = process.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(mainModulePath) &&
                        !string.Equals(
                            Path.GetFullPath(mainModulePath),
                            Path.GetFullPath(visualStudioPath),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return false;
                }
            }
            else
            {
                try
                {
                    if (!string.Equals(process.ProcessName, "devenv", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return false;
                }
            }

            if (expectedStartTimeTicks > 0)
            {
                try
                {
                    if (process.StartTime.ToUniversalTime().Ticks != expectedStartTimeTicks)
                    {
                        return false;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return false;
                }
            }

            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool IsOwnedWindow(IntPtr windowHandle, int processId)
        => windowHandle != IntPtr.Zero &&
           IsWindow(windowHandle) &&
           GetWindowThreadProcessId(windowHandle, out var ownerProcessId) != 0 &&
           ownerProcessId == (uint)processId;

    private static void RegisterNotifications(AppNotificationManager manager)
    {
        var executablePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            try
            {
                // Continuous deployment and extension updates unpack the helper into a new
                // random extension directory. Windows App SDK reuses the CLSID persisted in the
                // AUMID registration even when LocalServer32 still points at a previous folder,
                // and rewrite updates to LocalServer32 alone do not refresh COM's cached server path.
                // Recreating the activator through a fresh CLSID is therefore required when the
                // helper executable path changes.
                if (NeedsActivatorRecreation(executablePath))
                {
                    DeleteRegisteredActivator();
                }
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Unable to inspect the notification activator path: {exception.GetType().Name}.");
            }
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "CopilotStatusNotifier.ico");
        if (File.Exists(iconPath))
        {
            manager.Register(NotificationDisplayName, new Uri(iconPath));
        }
        else
        {
            manager.Register();
        }

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            try
            {
                using var appKey = Registry.CurrentUser.OpenSubKey(
                    AppUserModelIdRegistryPath + GetAppUserModelId(),
                    writable: true);
                appKey?.SetValue(ActivatorExecutablePathValueName, executablePath, RegistryValueKind.String);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Unable to persist the notification activator path: {exception.GetType().Name}.");
            }
        }
    }

    private static bool NeedsActivatorRecreation(string executablePath)
    {
        using var appKey = Registry.CurrentUser.OpenSubKey(AppUserModelIdRegistryPath + GetAppUserModelId());
        if (appKey == null)
        {
            return false;
        }

        var comActivatorGuid = appKey.GetValue("CustomActivator") as string;
        if (string.IsNullOrWhiteSpace(comActivatorGuid))
        {
            return false;
        }

        var recordedExecutablePath = appKey.GetValue(ActivatorExecutablePathValueName) as string;
        if (!string.Equals(recordedExecutablePath, executablePath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        using var localServerKey = Registry.CurrentUser.OpenSubKey(
            ComClassRegistryPath + comActivatorGuid + @"\LocalServer32");
        var expectedCommand = $"\"{executablePath}\"{LocalServer32CommandSuffix}";
        var actualCommand = localServerKey?.GetValue(string.Empty) as string;
        return !string.Equals(actualCommand, expectedCommand, StringComparison.OrdinalIgnoreCase);
    }

    private static void DeleteRegisteredActivator()
    {
        using var appKey = Registry.CurrentUser.OpenSubKey(AppUserModelIdRegistryPath + GetAppUserModelId());
        var comActivatorGuid = appKey?.GetValue("CustomActivator") as string;
        if (string.IsNullOrWhiteSpace(comActivatorGuid) || !Guid.TryParse(comActivatorGuid, out _))
        {
            return;
        }

        Registry.CurrentUser.DeleteSubKeyTree(
            ComClassRegistryPath + comActivatorGuid,
            throwOnMissingSubKey: false);
    }

    private static string GetAppUserModelId()
    {
        var executablePath = Environment.ProcessPath
            ?? Path.Combine(AppContext.BaseDirectory, "CopilotStatusNotifierToastHelper.exe");
        var extensionsDirectoryMarker = $"{Path.DirectorySeparatorChar}Extensions{Path.DirectorySeparatorChar}";
        var markerIndex = executablePath.LastIndexOf(extensionsDirectoryMarker, StringComparison.OrdinalIgnoreCase);
        var profilePath = markerIndex > 0
            ? executablePath[..markerIndex]
            : Path.GetDirectoryName(executablePath) ?? executablePath;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(profilePath.ToUpperInvariant()));
        var suffix = Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
        return $"{AppUserModelIdPrefix}.{suffix}";
    }

    private static string? GetIconPath(string activity)
    {
        var iconFileName = activity switch
        {
            "Busy" => "busy.png",
            "WaitingForAnswer" => "ask.png",
            "WaitingForPermission" => "request.png",
            "WaitingForAction" => "action.png",
            "Failed" => "error.png",
            "Succeeded" => "successeded.png",
            "Cancelled" => "canceled.png",
            _ => null,
        };

        return iconFileName == null
            ? null
            : Path.Combine(AppContext.BaseDirectory, "Assets", iconFileName);
    }

    private static string? GetMessage(string activity)
    {
        var isTraditionalChinese = string.Equals(
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            "zh",
            StringComparison.OrdinalIgnoreCase);

        return activity switch
        {
            "Busy" => isTraditionalChinese
                ? "Copilot 正在處理工作。"
                : "Copilot is working.",
            "WaitingForAnswer" => isTraditionalChinese
                ? "Copilot 正在等待你的回答。"
                : "Copilot is waiting for your answer.",
            "WaitingForPermission" => isTraditionalChinese
                ? "Copilot 正在等待權限核准。"
                : "Copilot is waiting for permission.",
            "WaitingForAction" => isTraditionalChinese
                ? "Copilot 正在等待你執行操作。"
                : "Copilot is waiting for you to perform an action.",
            "Failed" => isTraditionalChinese
                ? "Copilot 工作失敗。"
                : "Copilot encountered an error.",
            "Succeeded" => isTraditionalChinese
                ? "Copilot 工作已成功完成。"
                : "Copilot completed successfully.",
            "Cancelled" => isTraditionalChinese
                ? "Copilot 工作已取消。"
                : "Copilot work was cancelled.",
            _ => null,
        };
    }
}
