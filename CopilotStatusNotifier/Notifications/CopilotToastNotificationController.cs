using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;

namespace CopilotStatusNotifier;

internal sealed class CopilotToastNotificationController : IDisposable
{
    private readonly string _helperPath;
    private readonly string _visualStudioPath;
    private readonly Func<IntPtr> _visualStudioWindowProvider;
    private readonly CopilotStatusNotifierLog _log;
    private readonly JoinableTaskFactory _joinableTaskFactory;
    private bool _registrationMayExist;
    private bool _disposed;

    public CopilotToastNotificationController(
        string helperPath,
        string visualStudioPath,
        Func<IntPtr> visualStudioWindowProvider,
        CopilotStatusNotifierLog log,
        JoinableTaskFactory joinableTaskFactory)
    {
        _helperPath = helperPath;
        _visualStudioPath = visualStudioPath;
        _visualStudioWindowProvider = visualStudioWindowProvider;
        _log = log;
        _joinableTaskFactory = joinableTaskFactory;
    }

    public void Notify(CopilotActivity activity, string visualStudioTitle)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(visualStudioTitle))
        {
            _log.NotificationUnavailable("The Visual Studio window title is unavailable.");
            return;
        }

        try
        {
            StartNotificationProcess(activity, visualStudioTitle);
            _registrationMayExist = true;
        }
        catch (Win32Exception exception)
        {
            _log.Error("Toast notification launch", exception);
        }
        catch (InvalidOperationException exception)
        {
            _log.Error("Toast notification launch", exception);
        }
        catch (ArgumentException exception)
        {
            _log.Error("Toast notification launch", exception);
        }
    }

    public void RepairRegistration()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || !File.Exists(_helperPath))
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(_helperPath, "--repair")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });

            if (process == null)
            {
                _log.NotificationUnavailable("The toast helper process could not be started to refresh the notification registration.");
            }
        }
        catch (Win32Exception exception)
        {
            _log.Error("Toast notification registration repair", exception);
        }
        catch (InvalidOperationException exception)
        {
            _log.Error("Toast notification registration repair", exception);
        }
        catch (ArgumentException exception)
        {
            _log.Error("Toast notification registration repair", exception);
        }
    }

    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_registrationMayExist)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(_helperPath, "--unregister")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });

            if (process == null)
            {
                throw new InvalidOperationException("The toast helper process could not be started.");
            }

            if (!process.WaitForExit(5000))
            {
                _log.NotificationCleanupFailed("The toast helper did not unregister within five seconds.");
                return;
            }

            if (process.ExitCode != 0)
            {
                _log.NotificationCleanupFailed($"The toast helper exited with code {process.ExitCode}.");
            }
        }
        catch (Win32Exception exception)
        {
            _log.Error("Toast notification cleanup", exception);
        }
        catch (InvalidOperationException exception)
        {
            _log.Error("Toast notification cleanup", exception);
        }
        catch (ArgumentException exception)
        {
            _log.Error("Toast notification cleanup", exception);
        }
    }

    private void StartNotificationProcess(CopilotActivity activity, string visualStudioTitle)
    {
        var visualStudioProcessId = Process.GetCurrentProcess().Id;
        var visualStudioWindow = _visualStudioWindowProvider();
        _log.NotificationLaunch(activity, _helperPath, visualStudioProcessId, visualStudioWindow);
        var arguments = $"--notify {activity} \"{_visualStudioPath}\" {visualStudioProcessId} {visualStudioWindow.ToInt64()}";
        var startInfo = new ProcessStartInfo(_helperPath, arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        startInfo.EnvironmentVariables["COPILOT_STATUS_VS_TITLE"] = visualStudioTitle;

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true,
        };

        process.Exited += (_, _) =>
        {
            var exitCode = process.ExitCode;
            process.Dispose();
            _joinableTaskFactory.RunAsync(async delegate
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (exitCode == 0)
                {
                    _log.NotificationShown(activity);
                }
                else
                {
                    _log.NotificationFailed(activity, exitCode);
                }
            }).Task.Forget();
        };

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("The toast helper process could not be started.");
            }
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }
}
