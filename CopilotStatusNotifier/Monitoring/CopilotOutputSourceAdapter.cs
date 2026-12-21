using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class CopilotOutputSourceAdapter : ICopilotSourceAdapter
{
    private readonly CopilotOutputMonitor _monitor;
    private readonly ICopilotClock _clock;
    private readonly CopilotStatusNotifierLog _log;
    private readonly CopilotSourceHealthTracker _sourceHealth = new();
    private long _generation;
    private bool _isRunning;
    private bool _disposed;

    public CopilotOutputSourceAdapter(
        CopilotOutputMonitor monitor,
        ICopilotClock clock = null,
        CopilotStatusNotifierLog log = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _clock = clock ?? SystemCopilotClock.Instance;
        _log = log;
        _monitor.EventsReceived += OnMonitorEventsReceived;
        _monitor.SourceAvailable += OnMonitorSourceAvailable;
        _monitor.SourceReset += OnMonitorSourceReset;
        _monitor.SourceUnavailable += OnMonitorSourceUnavailable;
    }

    public event EventHandler<CopilotSourceEventsEventArgs> EventsReceived;
    public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

    public CopilotSourceHealth Health => _sourceHealth.Health;
    public int ResetCount => _sourceHealth.ResetCount;
    public DateTimeOffset? LastObservedAt => _sourceHealth.LastObservedAt;

    public void Start(long generation)
    {
        ThrowIfDisposed();
        if (_isRunning)
        {
            return;
        }

        _generation = generation;
        _monitor.Reset();
        _sourceHealth.Reset();
        _isRunning = true;
    }

    public void Poll(bool isForeground)
    {
        if (!_isRunning || _disposed)
        {
            return;
        }

        ThreadHelper.ThrowIfNotOnUIThread();
        _monitor.Poll();
    }

    public bool ProcessStatus(long generation, CopilotSourceStatus status)
    {
        if (!IsCurrentGeneration(generation))
        {
            return false;
        }

        switch (status)
        {
            case CopilotSourceStatus.Available:
                _sourceHealth.MarkAvailable(_clock.Now);
                break;
            case CopilotSourceStatus.Reset:
                _sourceHealth.MarkReset(_clock.Now);
                break;
            case CopilotSourceStatus.Unavailable:
                _sourceHealth.MarkUnavailable(_clock.Now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        return true;
    }

    public void Stop()
    {
        if (_disposed)
        {
            return;
        }

        _isRunning = false;
        _monitor.Reset();
        _sourceHealth.Reset();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        _monitor.EventsReceived -= OnMonitorEventsReceived;
        _monitor.SourceAvailable -= OnMonitorSourceAvailable;
        _monitor.SourceReset -= OnMonitorSourceReset;
        _monitor.SourceUnavailable -= OnMonitorSourceUnavailable;
    }

    private void OnMonitorEventsReceived(object sender, CopilotEventsReceivedEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!_isRunning || _disposed)
        {
            return;
        }

        var handlers = EventsReceived;
        if (handlers == null)
        {
            return;
        }

        var args = new CopilotSourceEventsEventArgs(_generation, e.Events);
        foreach (EventHandler<CopilotSourceEventsEventArgs> handler in handlers.GetInvocationList())
        {
            if (!IsCurrentGeneration(args.Generation))
            {
                return;
            }

            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                _log?.Error("Copilot source adapter event dispatch", ex);
            }
        }
    }

    private void OnMonitorSourceAvailable(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        OnMonitorStatus(CopilotSourceStatus.Available);
    }

    private void OnMonitorSourceReset(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        OnMonitorStatus(CopilotSourceStatus.Reset);
    }

    private void OnMonitorSourceUnavailable(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        OnMonitorStatus(CopilotSourceStatus.Unavailable);
    }

    private void OnMonitorStatus(CopilotSourceStatus status)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!_isRunning || _disposed)
        {
            return;
        }

        var handlers = StatusChanged;
        if (handlers == null)
        {
            return;
        }

        var args = new CopilotSourceStatusEventArgs(_generation, status);
        foreach (EventHandler<CopilotSourceStatusEventArgs> handler in handlers.GetInvocationList())
        {
            if (!IsCurrentGeneration(args.Generation))
            {
                return;
            }

            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                _log?.Error("Copilot source adapter status dispatch", ex);
            }
        }
    }

    private bool IsCurrentGeneration(long generation)
        => _isRunning && !_disposed && generation == _generation;

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(CopilotOutputSourceAdapter));
        }
    }
}
