using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
    private const int ShowWindowRestore = 9;
    private static int _activationHandled;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appUserModelId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(GetAppUserModelId()));

            var manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnNotificationInvoked;
            RegisterNotifications(manager);

            var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activatedArgs.Kind == ExtendedActivationKind.AppNotification)
            {
                HandleActivation((AppNotificationActivatedEventArgs)activatedArgs.Data);
                manager.Unregister();
                return 0;
            }

            if (args.Length == 1 && string.Equals(args[0], "--unregister", StringComparison.Ordinal))
            {
                manager.Unregister();
                return 0;
            }

            if (args.Length != 5 || !string.Equals(args[0], "--notify", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Expected --notify <activity> <devenv-path> <process-id> <window-handle> or --unregister.");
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
    }

    private static void OnNotificationInvoked(
        AppNotificationManager sender,
        AppNotificationActivatedEventArgs args)
    {
        HandleActivation(args);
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
                    ShowWindowAsync(windowHandle, ShowWindowRestore);
                }

                SetForegroundWindow(windowHandle);
            }

            return true;
        }
    }

    private static bool IsOwnedWindow(IntPtr windowHandle, int processId)
        => windowHandle != IntPtr.Zero &&
           IsWindow(windowHandle) &&
           GetWindowThreadProcessId(windowHandle, out var ownerProcessId) != 0 &&
           ownerProcessId == (uint)processId;

    private static void RegisterNotifications(AppNotificationManager manager)
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "CopilotStatusNotifier.ico");
        if (File.Exists(iconPath))
        {
            manager.Register(NotificationDisplayName, new Uri(iconPath));
        }
        else
        {
            manager.Register();
        }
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
