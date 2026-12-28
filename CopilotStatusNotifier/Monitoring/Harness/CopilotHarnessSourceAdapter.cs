using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class CopilotHarnessSourceAdapter : ICopilotSourceAdapter
{
    private readonly ICopilotHarnessObservationSource _source;
    private readonly ICopilotClock _clock;
    private readonly CopilotStatusNotifierLog _log;
    private readonly Action<Action> _dispatch;
    private readonly string _diagnosticPrefix;
    private readonly CopilotHarnessEventMapper _mapper = new();
    private readonly CopilotSourceHealthTracker _sourceHealth = new();
    private long _generation;
    private bool _isRunning;
    private bool _disposed;

    public CopilotHarnessSourceAdapter(
        ICopilotHarnessObservationSource source,
        ICopilotClock clock = null,
        CopilotStatusNotifierLog log = null,
        Action<Action> dispatch = null,
        string diagnosticPrefix = "Harness source")
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _clock = clock ?? SystemCopilotClock.Instance;
        _log = log;
        _dispatch = dispatch ?? (action => action());
        _diagnosticPrefix = string.IsNullOrWhiteSpace(diagnosticPrefix)
            ? "Harness source"
            : diagnosticPrefix.Trim();
        _source.ObservationReceived += OnObservationReceived;
        _source.StatusChanged += OnSourceStatusChanged;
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
        _mapper.Reset();
        _sourceHealth.Reset();
        _isRunning = true;
        try
        {
            _source.Start();
        }
        catch
        {
            _isRunning = false;
            throw;
        }
    }

    public void Poll(bool isForeground)
    {
        // Harness observations are push-based.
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
        _source.Stop();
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
        _source.ObservationReceived -= OnObservationReceived;
        _source.StatusChanged -= OnSourceStatusChanged;
        _source.Dispose();
    }

    private void OnObservationReceived(object sender, CopilotHarnessObservationEventArgs e)
    {
        var generation = _generation;
        _dispatch(() =>
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!IsCurrentGeneration(generation))
            {
                return;
            }

            IReadOnlyList<CopilotEvent> events;
            try
            {
                events = _mapper.Map(e.Observation);
            }
            catch (Exception ex)
            {
                _log?.Error($"{_diagnosticPrefix} observation mapping", ex);
                return;
            }

            if (events.Count == 0)
            {
                return;
            }

            var handlers = EventsReceived;
            if (handlers == null)
            {
                return;
            }

            var args = new CopilotSourceEventsEventArgs(generation, events);
            foreach (EventHandler<CopilotSourceEventsEventArgs> handler in handlers.GetInvocationList())
            {
                if (!IsCurrentGeneration(generation))
                {
                    return;
                }

                try
                {
                    handler(this, args);
                }
                catch (Exception ex)
                {
                    _log?.Error($"{_diagnosticPrefix} event dispatch", ex);
                }
            }
        });
    }

    private void OnSourceStatusChanged(object sender, CopilotSourceStatus status)
    {
        var generation = _generation;
        _dispatch(() =>
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!IsCurrentGeneration(generation))
            {
                return;
            }

            var handlers = StatusChanged;
            if (handlers == null)
            {
                return;
            }

            var args = new CopilotSourceStatusEventArgs(generation, status);
            foreach (EventHandler<CopilotSourceStatusEventArgs> handler in handlers.GetInvocationList())
            {
                if (!IsCurrentGeneration(generation))
                {
                    return;
                }

                try
                {
                    handler(this, args);
                }
                catch (Exception ex)
                {
                    _log?.Error($"{_diagnosticPrefix} status dispatch", ex);
                }
            }
        });
    }

    private bool IsCurrentGeneration(long generation)
        => _isRunning && !_disposed && generation == _generation;

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(CopilotHarnessSourceAdapter));
        }
    }
}