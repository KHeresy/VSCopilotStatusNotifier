using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
    private const string VisualStudioPathArgument = "visualStudioPath";
    private const string VisualStudioProcessIdArgument = "visualStudioProcessId";
    private const string VisualStudioWindowHandleArgument = "visualStudioWindowHandle";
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
                    HandleActivation(notificationArgs);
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
                HandleActivation((AppNotificationActivatedEventArgs)activatedArgs.Data);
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
                return 0;
            }

            if (args.Length != 5 || !string.Equals(args[0], "--notify", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Expected --notify <activity> <devenv-path> <process-id> <window-handle>, --repair, or --unregister.");
                return 1;
            }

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

            var builder = new AppNotificationBuilder()
                .AddArgument(VisualStudioPathArgument, args[2])
                .AddArgument(VisualStudioProcessIdArgument, args[3])
                .AddArgument(VisualStudioWindowHandleArgument, args[4])
                .AddText("Copilot Status Notifier")
                .AddText(visualStudioTitle)
                .AddText(message);

            var iconPath = GetIconPath(args[1]);
            if (iconPath != null && File.Exists(iconPath))
            {
                builder.SetAppLogoOverride(
                    new Uri(iconPath),
                    AppNotificationImageCrop.Default,
                    "Copilot status");
            }

            manager.Show(builder.BuildNotification());
            return 0;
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

    private static void HandleActivation(AppNotificationActivatedEventArgs args)
    {
        if (!args.Arguments.TryGetValue(VisualStudioPathArgument, out var visualStudioPath) ||
            !string.Equals(Path.GetFileName(visualStudioPath), "devenv.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(visualStudioPath))
        {
            return;
        }

        if (Interlocked.Exchange(ref _activationHandled, 1) != 0)
        {
            return;
        }

        if (TryActivateExistingInstance(args, visualStudioPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(visualStudioPath)
        {
            UseShellExecute = true,
        });
    }

    private static bool TryActivateExistingInstance(
        AppNotificationActivatedEventArgs args,
        string visualStudioPath)
    {
        if (!args.Arguments.TryGetValue(VisualStudioProcessIdArgument, out var processIdValue) ||
            !int.TryParse(processIdValue, out var processId) ||
            processId <= 0)
        {
            return false;
        }

        Process visualStudioProcess;
        try
        {
            visualStudioProcess = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return false;
        }

        using (visualStudioProcess)
        {
            if (visualStudioProcess.HasExited ||
                !string.Equals(
                    Path.GetFullPath(visualStudioProcess.MainModule?.FileName ?? string.Empty),
                    Path.GetFullPath(visualStudioPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var windowHandle = IntPtr.Zero;
            if (args.Arguments.TryGetValue(VisualStudioWindowHandleArgument, out var windowHandleValue) &&
                long.TryParse(windowHandleValue, out var windowHandleNumber))
            {
                windowHandle = new IntPtr(windowHandleNumber);
            }

            if (!IsOwnedWindow(windowHandle, processId))
            {
                windowHandle = visualStudioProcess.MainWindowHandle;
            }

            if (IsOwnedWindow(windowHandle, processId))
            {
                // Only restore when minimized; SW_RESTORE on a maximized window un-maximizes it,
                // which would change the Visual Studio window size when activating from a notification.
                if (IsIconic(windowHandle))
                {
                    ShowWindow(windowHandle, ShowWindowRestore);
                }

                return SetForegroundWindow(windowHandle);
            }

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
