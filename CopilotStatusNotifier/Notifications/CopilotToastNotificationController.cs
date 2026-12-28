using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;

namespace CopilotStatusNotifier;

internal sealed class CopilotToastNotificationController : IDisposable
{
    private static readonly List<EventWaitHandle> RetainedClosedEvents = new();
    private readonly string _helperPath;
    private readonly string _visualStudioPath;
    private readonly Func<IntPtr> _visualStudioWindowProvider;
    private readonly CopilotStatusNotifierLog _log;
    private readonly JoinableTaskFactory _joinableTaskFactory;
    private readonly string _notificationGroup;
    private readonly long _processStartTimeTicks;
    private EventWaitHandle _closedEvent;
    private bool _registrationMayExist;
    private bool _hasActiveNotifications;
    private int _pendingNotifyCount;
    private bool _dismissPending;
    private bool _dismissInFlight;
    private bool _disposed;

    public CopilotToastNotificationController(
        string helperPath,
        string visualStudioPath,
        Func<IntPtr> visualStudioWindowProvider,
        CopilotStatusNotifierLog log,
        JoinableTaskFactory joinableTaskFactory)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        _helperPath = helperPath;
        _visualStudioPath = visualStudioPath;
        _visualStudioWindowProvider = visualStudioWindowProvider;
        _log = log;
        _joinableTaskFactory = joinableTaskFactory;
        _notificationGroup = CopilotToastNotificationProtocol.CreateGroupId(GetCurrentProcessId());
        _processStartTimeTicks = GetProcessStartTimeTicks();
        _closedEvent = CreateClosedEvent(_notificationGroup);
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
            using var process = Process.Start(new ProcessStartInfo(
                _helperPath,
                CopilotToastNotificationProtocol.BuildRepairArguments())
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

    public void DismissAll()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || (!_hasActiveNotifications && _pendingNotifyCount == 0))
        {
            return;
        }

        _hasActiveNotifications = false;
        if (_pendingNotifyCount > 0)
        {
            _dismissPending = true;
        }

        if (_dismissInFlight)
        {
            _dismissPending = true;
            return;
        }

        StartDismissProcess();
    }

    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SignalClosedEvent();
        if (!_registrationMayExist)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(
                _helperPath,
                CopilotToastNotificationProtocol.BuildClearArguments(_notificationGroup))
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
                _log.NotificationCleanupFailed("The toast helper did not clear the notification group within five seconds.");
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
        var visualStudioProcessId = GetCurrentProcessId();
        var visualStudioWindow = _visualStudioWindowProvider();
        _log.NotificationLaunch(activity, _helperPath, visualStudioProcessId, visualStudioWindow);
        var arguments = CopilotToastNotificationProtocol.BuildNotifyArguments(
            activity.ToString(),
            _visualStudioPath,
            visualStudioProcessId,
            visualStudioWindow,
            _notificationGroup,
            _processStartTimeTicks);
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

        _pendingNotifyCount++;
        _hasActiveNotifications = true;
        _dismissPending = false;

        process.Exited += (_, _) =>
        {
            var exitCode = process.ExitCode;
            process.Dispose();
            _joinableTaskFactory.RunAsync(async delegate
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (_pendingNotifyCount > 0)
                {
                    _pendingNotifyCount--;
                }

                if (exitCode == 0)
                {
                    _log.NotificationShown(activity);
                }
                else if (exitCode == CopilotToastNotificationProtocol.SkippedExitCode)
                {
                    _log.NotificationUnavailable("The Visual Studio instance is closing.");
                }
                else
                {
                    _log.NotificationFailed(activity, exitCode);
                }

                TryRunPendingDismiss();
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
            if (_pendingNotifyCount > 0)
            {
                _pendingNotifyCount--;
            }

            process.Dispose();
            throw;
        }
    }

    private void TryRunPendingDismiss()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || !_dismissPending || _dismissInFlight || _pendingNotifyCount > 0)
        {
            return;
        }

        _dismissPending = false;
        StartDismissProcess();
    }

    private void StartDismissProcess()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_disposed || !File.Exists(_helperPath))
        {
            return;
        }

        var process = new Process
        {
            StartInfo = new ProcessStartInfo(
                _helperPath,
                CopilotToastNotificationProtocol.BuildDismissArguments(_notificationGroup))
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            },
            EnableRaisingEvents = true,
        };

        _dismissInFlight = true;
        process.Exited += (_, _) =>
        {
            var exitCode = process.ExitCode;
            process.Dispose();
            _joinableTaskFactory.RunAsync(async delegate
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                _dismissInFlight = false;
                if (exitCode != 0)
                {
                    _log.NotificationCleanupFailed($"The toast helper exited with code {exitCode}.");
                }

                TryRunPendingDismiss();
            }).Task.Forget();
        };

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("The toast helper process could not be started.");
            }
        }
        catch (Win32Exception exception)
        {
            _dismissInFlight = false;
            process.Dispose();
            _log.Error("Toast notification dismiss", exception);
        }
        catch (InvalidOperationException exception)
        {
            _dismissInFlight = false;
            process.Dispose();
            _log.Error("Toast notification dismiss", exception);
        }
        catch (ArgumentException exception)
        {
            _dismissInFlight = false;
            process.Dispose();
            _log.Error("Toast notification dismiss", exception);
        }
    }

    private static int GetCurrentProcessId()
    {
        using var process = Process.GetCurrentProcess();
        return process.Id;
    }

    private static long GetProcessStartTimeTicks()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception || exception is NotSupportedException)
        {
            return 0;
        }
    }

    private EventWaitHandle CreateClosedEvent(string group)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            var closedEvent = new EventWaitHandle(
                false,
                EventResetMode.ManualReset,
                CopilotToastNotificationProtocol.GetClosedEventName(group));
            lock (RetainedClosedEvents)
            {
                RetainedClosedEvents.Add(closedEvent);
            }

            return closedEvent;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException || exception is IOException || exception is ArgumentException)
        {
            _log.Error("Toast notification group initialization", exception);
            return null;
        }
    }

    private void SignalClosedEvent()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_closedEvent == null)
        {
            _closedEvent = CreateClosedEvent(_notificationGroup);
        }

        if (_closedEvent == null)
        {
            return;
        }

        try
        {
            _closedEvent.Set();
        }
        catch (ObjectDisposedException exception)
        {
            _log.Error("Toast notification group closure", exception);
        }
    }
}
