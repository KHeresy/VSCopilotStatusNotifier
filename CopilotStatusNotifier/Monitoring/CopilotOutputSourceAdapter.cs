using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class CopilotOutputSourceAdapter : ICopilotSourceAdapter
{
    private readonly CopilotOutputMonitor _monitor;
    private readonly ICopilotStateCore _stateCore;
    private readonly ICopilotClock _clock;
    private readonly CopilotSourceHealthTracker _sourceHealth = new();
    private long _generation;
    private bool _isForeground;
    private bool _isRunning;
    private bool _disposed;

    public CopilotOutputSourceAdapter(
        CopilotOutputMonitor monitor,
        ICopilotStateCore stateCore,
        ICopilotClock clock = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _stateCore = stateCore ?? throw new ArgumentNullException(nameof(stateCore));
        _clock = clock ?? SystemCopilotClock.Instance;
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
        _stateCore.Reset();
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
        _isForeground = isForeground;
        _stateCore.BeginPoll();
        _monitor.Poll();
    }

    public CopilotStateCoreTransition ProcessEvent(long generation, CopilotEvent copilotEvent)
    {
        if (!IsCurrentGeneration(generation) || copilotEvent == null)
        {
            return null;
        }

        return _stateCore.Process(
            CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, _isForeground));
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
                _stateCore.Reset();
                break;
            case CopilotSourceStatus.Unavailable:
                _sourceHealth.MarkUnavailable(_clock.Now);
                _stateCore.Reset();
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
        _stateCore.Reset();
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
        _stateCore.Dispose();
    }

    private void OnMonitorEventsReceived(object sender, CopilotEventsReceivedEventArgs e)
    {
        if (_isRunning && !_disposed)
        {
            EventsReceived?.Invoke(this, new CopilotSourceEventsEventArgs(_generation, e.Events));
        }
    }

    private void OnMonitorSourceAvailable(object sender, EventArgs e)
        => OnMonitorStatus(CopilotSourceStatus.Available);

    private void OnMonitorSourceReset(object sender, EventArgs e)
        => OnMonitorStatus(CopilotSourceStatus.Reset);

    private void OnMonitorSourceUnavailable(object sender, EventArgs e)
        => OnMonitorStatus(CopilotSourceStatus.Unavailable);

    private void OnMonitorStatus(CopilotSourceStatus status)
    {
        if (_isRunning && !_disposed)
        {
            StatusChanged?.Invoke(this, new CopilotSourceStatusEventArgs(_generation, status));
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
