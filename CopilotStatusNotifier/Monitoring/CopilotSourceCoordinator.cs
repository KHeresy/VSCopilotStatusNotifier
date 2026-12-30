using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class CopilotSourceCoordinator : ICopilotSourceCoordinator
{
    private readonly ICopilotSourceAdapter _adapter;
    private readonly ICopilotStateCore _stateCore;
    private readonly CopilotSourceRole _role;
    private readonly CopilotStatusNotifierLog _log;
    private long _generation;
    private bool _isForeground;
    private bool _isRunning;
    private bool _disposed;

    public CopilotSourceCoordinator(
        ICopilotSourceAdapter adapter,
        ICopilotStateCore stateCore,
        CopilotSourceRole role = CopilotSourceRole.Primary,
        CopilotStatusNotifierLog log = null)
    {
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _stateCore = stateCore ?? throw new ArgumentNullException(nameof(stateCore));
        _role = role;
        _log = log;
        _adapter.EventsReceived += OnAdapterEventsReceived;
        _adapter.StatusChanged += OnAdapterStatusChanged;
    }

    public event EventHandler<CopilotSourceTransitionEventArgs> TransitionReceived;
    public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;
    public event EventHandler<CopilotSourceEventsEventArgs> ShadowEventsReceived;

    public long Generation => _generation;
    public bool IsRunning => _isRunning;
    public CopilotSourceRole Role => _role;
    public CopilotSourceHealth Health => _adapter.Health;

    public long Start()
    {
        ThrowIfDisposed();
        if (_isRunning)
        {
            return _generation;
        }

        _generation = checked(_generation + 1);
        _isRunning = true;
        try
        {
            _stateCore.Reset();
            _adapter.Start(_generation);
        }
        catch
        {
            _isRunning = false;
            _generation = checked(_generation + 1);
            throw;
        }

        return _generation;
    }

    public void Poll(bool isForeground)
    {
        if (_isRunning && !_disposed)
        {
            _isForeground = isForeground;
            _stateCore.BeginPoll();
            _adapter.Poll(isForeground);
        }
    }

    public CopilotStateCoreTransition Tick(CopilotStateCoreTick input)
        => _stateCore.Tick(input);

    public CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now)
        => _stateCore.GetSnapshot(now);

    public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
        => _stateCore.AcknowledgeTerminal(now, minimumAge);

    public void Stop()
    {
        if (!_isRunning || _disposed)
        {
            return;
        }

        _isRunning = false;
        _generation = checked(_generation + 1);
        try
        {
            _adapter.Stop();
        }
        finally
        {
            _stateCore.Reset();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _isRunning = false;
        _generation = checked(_generation + 1);
        _disposed = true;
        _adapter.EventsReceived -= OnAdapterEventsReceived;
        _adapter.StatusChanged -= OnAdapterStatusChanged;
        try
        {
            _adapter.Dispose();
        }
        finally
        {
            _stateCore.Dispose();
        }
    }

    private void OnAdapterEventsReceived(object sender, CopilotSourceEventsEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!IsCurrentGeneration(e.Generation))
        {
            return;
        }

        if (_role == CopilotSourceRole.Shadow)
        {
            PublishShadowEvents(e);
            return;
        }

        foreach (var copilotEvent in e.Events)
        {
            // A subscriber may stop or restart the source during a batch.
            if (!IsCurrentGeneration(e.Generation))
            {
                return;
            }

            CopilotStateCoreTransition transition;
            try
            {
                transition = _stateCore.Process(
                    CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, _isForeground));
            }
            catch (Exception ex)
            {
                _log?.Error("Copilot source event processing", ex);
                continue;
            }

            if (transition != null)
            {
                PublishTransition(e.Generation, copilotEvent, transition);
            }
        }
    }

    private void PublishShadowEvents(CopilotSourceEventsEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var handlers = ShadowEventsReceived;
        if (handlers == null)
        {
            return;
        }

        foreach (EventHandler<CopilotSourceEventsEventArgs> handler in handlers.GetInvocationList())
        {
            if (!IsCurrentGeneration(e.Generation))
            {
                return;
            }

            try
            {
                handler(this, e);
            }
            catch (Exception ex)
            {
                _log?.Error("Copilot shadow event dispatch", ex);
            }
        }
    }

    private void PublishTransition(
        long generation,
        CopilotEvent copilotEvent,
        CopilotStateCoreTransition transition)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var handlers = TransitionReceived;
        if (handlers == null)
        {
            return;
        }

        var args = new CopilotSourceTransitionEventArgs(generation, copilotEvent, transition);
        foreach (EventHandler<CopilotSourceTransitionEventArgs> handler in handlers.GetInvocationList())
        {
            if (!IsCurrentGeneration(generation) || _role == CopilotSourceRole.Shadow)
            {
                return;
            }

            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                // One subscriber must not discard later events in this batch.
                _log?.Error("Copilot source transition dispatch", ex);
            }
        }
    }

    private void OnAdapterStatusChanged(object sender, CopilotSourceStatusEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!IsCurrentGeneration(e.Generation))
        {
            return;
        }

        bool processed;
        try
        {
            processed = _adapter.ProcessStatus(e.Generation, e.Status);
            if (processed && e.Status != CopilotSourceStatus.Available)
            {
                _stateCore.Reset();
            }
        }
        catch (Exception ex)
        {
            _log?.Error("Copilot source status processing", ex);
            return;
        }

        if (processed)
        {
            PublishStatus(e);
        }
    }

    private void PublishStatus(CopilotSourceStatusEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var handlers = StatusChanged;
        if (handlers == null)
        {
            return;
        }

        foreach (EventHandler<CopilotSourceStatusEventArgs> handler in handlers.GetInvocationList())
        {
            if (!IsCurrentGeneration(e.Generation))
            {
                return;
            }

            try
            {
                handler(this, e);
            }
            catch (Exception ex)
            {
                _log?.Error("Copilot source status dispatch", ex);
            }
        }
    }

    private bool IsCurrentGeneration(long generation)
        => _isRunning && !_disposed && generation == _generation;

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(CopilotSourceCoordinator));
        }
    }
}
