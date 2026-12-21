namespace CopilotStatusNotifier;

internal sealed class CopilotSourceCoordinator : IDisposable
{
    private readonly ICopilotSourceAdapter _adapter;
    private readonly CopilotSourceRole _role;
    private long _generation;
    private bool _isRunning;
    private bool _disposed;

    public CopilotSourceCoordinator(
        ICopilotSourceAdapter adapter,
        CopilotSourceRole role = CopilotSourceRole.Primary)
    {
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _role = role;
        _adapter.EventsReceived += OnAdapterEventsReceived;
        _adapter.StatusChanged += OnAdapterStatusChanged;
    }

    public event EventHandler<CopilotSourceTransitionEventArgs> TransitionReceived;
    public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

    public long Generation => _generation;
    public bool IsRunning => _isRunning;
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
            _adapter.Poll(isForeground);
        }
    }

    public void Stop()
    {
        if (!_isRunning || _disposed)
        {
            return;
        }

        _isRunning = false;
        _generation = checked(_generation + 1);
        _adapter.Stop();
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
        _adapter.Dispose();
    }

    private void OnAdapterEventsReceived(object sender, CopilotSourceEventsEventArgs e)
    {
        if (!IsCurrentGeneration(e.Generation) || _role == CopilotSourceRole.Shadow)
        {
            return;
        }

        foreach (var copilotEvent in e.Events)
        {
            var transition = _adapter.ProcessEvent(e.Generation, copilotEvent);
            if (transition != null)
            {
                TransitionReceived?.Invoke(
                    this,
                    new CopilotSourceTransitionEventArgs(e.Generation, copilotEvent, transition));
            }
        }
    }

    private void OnAdapterStatusChanged(object sender, CopilotSourceStatusEventArgs e)
    {
        if (IsCurrentGeneration(e.Generation) && _adapter.ProcessStatus(e.Generation, e.Status))
        {
            StatusChanged?.Invoke(this, e);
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
