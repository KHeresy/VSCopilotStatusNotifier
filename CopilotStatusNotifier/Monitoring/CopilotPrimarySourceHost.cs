namespace CopilotStatusNotifier;

internal sealed class CopilotPrimarySourceHost : IDisposable
{
    private readonly ICopilotSourceCoordinator _output;
    private ICopilotSourceCoordinator _harness;
    private readonly Action<string, Exception> _errorLog;
    private CopilotPrimarySourceKind _activeSource;
    private bool _isRunning;
    private bool _isRebuildPending;
    private bool _isTransitioning;
    private CopilotPrimarySourceKind? _pendingSource;
    private string _pendingReason;
    private bool _disposed;

    public CopilotPrimarySourceHost(
        ICopilotSourceCoordinator output,
        ICopilotSourceCoordinator harness,
        CopilotPrimarySourceKind initialSource,
        Action<string, Exception> errorLog = null)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _harness = harness;
        _errorLog = errorLog;
        _activeSource = initialSource == CopilotPrimarySourceKind.Harness && harness != null
            ? CopilotPrimarySourceKind.Harness
            : CopilotPrimarySourceKind.Output;

        _output.TransitionReceived += OnChildTransitionReceived;
        _output.StatusChanged += OnChildStatusChanged;
        if (_harness != null)
        {
            _harness.TransitionReceived += OnChildTransitionReceived;
            _harness.StatusChanged += OnChildStatusChanged;
        }
    }

    public void SetHarnessCoordinator(ICopilotSourceCoordinator harness)
    {
        ThrowIfDisposed();
        if (_harness != null)
        {
            throw new InvalidOperationException("The Harness primary coordinator has already been set.");
        }

        _harness = harness ?? throw new ArgumentNullException(nameof(harness));
        _harness.TransitionReceived += OnChildTransitionReceived;
        _harness.StatusChanged += OnChildStatusChanged;
    }

    public event EventHandler<CopilotSourceTransitionEventArgs> TransitionReceived;
    public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;
    public event EventHandler<CopilotPrimarySourceChangedEventArgs> ActiveSourceChanged;

    public CopilotPrimarySourceKind ActiveSource => _activeSource;
    public bool IsRunning => _isRunning;
    public bool IsRebuildPending => _isRebuildPending;
    public long Generation => ActiveCoordinator.Generation;
    public CopilotSourceHealth Health => ActiveCoordinator.Health;

    private ICopilotSourceCoordinator ActiveCoordinator =>
        _activeSource == CopilotPrimarySourceKind.Harness ? _harness : _output;

    public long Start()
    {
        ThrowIfDisposed();
        if (_isRunning)
        {
            return ActiveCoordinator.Generation;
        }

        _isRunning = true;
        _isRebuildPending = true;
        _isTransitioning = true;
        try
        {
            StartActiveCoordinator();
        }
        catch
        {
            _isRunning = false;
            _pendingSource = null;
            _pendingReason = null;
            TryStop(_output, "Output primary stop after startup failure");
            TryStop(_harness, "Harness primary stop after startup failure");
            throw;
        }
        finally
        {
            _isTransitioning = false;
        }

        ProcessPendingSwitch();
        return ActiveCoordinator.Generation;
    }

    public void Poll(bool isForeground)
    {
        ThrowIfDisposed();
        if (_isRunning)
        {
            ActiveCoordinator.Poll(isForeground);
        }
    }

    public CopilotStateCoreTransition Tick(CopilotStateCoreTick input)
    {
        ThrowIfDisposed();
        return ActiveCoordinator.Tick(input);
    }

    public CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now)
    {
        ThrowIfDisposed();
        return ActiveCoordinator.GetSnapshot(now);
    }

    public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
    {
        ThrowIfDisposed();
        ActiveCoordinator.AcknowledgeTerminal(now, minimumAge);
    }

    public void CompleteRebuild()
    {
        _isRebuildPending = false;
    }

    public void SwitchTo(CopilotPrimarySourceKind source, string reason)
    {
        ThrowIfDisposed();
        if (_isTransitioning)
        {
            _pendingSource = source;
            _pendingReason = reason;
            return;
        }

        if (source == CopilotPrimarySourceKind.Harness && _harness == null)
        {
            source = CopilotPrimarySourceKind.Output;
        }

        if (source == _activeSource)
        {
            return;
        }

        var previous = _activeSource;
        var finalReason = reason ?? string.Empty;
        _isTransitioning = true;
        try
        {
            if (_isRunning)
            {
                TryStop(ActiveCoordinator, "Primary source switch stop");
            }

            _activeSource = source;
            _isRebuildPending = true;
            if (_isRunning)
            {
                try
                {
                    ActiveCoordinator.Start();
                }
                catch (Exception ex)
                {
                    _errorLog?.Invoke("Primary source switch", ex);
                    if (_activeSource != CopilotPrimarySourceKind.Harness)
                    {
                        _isRunning = false;
                        _pendingSource = null;
                        _pendingReason = null;
                        throw;
                    }

                    TryStop(_harness, "Harness primary stop after switch failure");
                    previous = CopilotPrimarySourceKind.Harness;
                    _activeSource = CopilotPrimarySourceKind.Output;
                    _isRebuildPending = true;
                    finalReason = string.IsNullOrEmpty(finalReason)
                        ? "harness-start-failed-fallback"
                        : finalReason + ":harness-start-failed-fallback";
                    try
                    {
                        _output.Start();
                    }
                    catch
                    {
                        _isRunning = false;
                        _pendingSource = null;
                        _pendingReason = null;
                        throw;
                    }
                }
            }
        }
        finally
        {
            _isTransitioning = false;
        }

        RaiseActiveSourceChanged(previous, _activeSource, finalReason);
        ProcessPendingSwitch();
    }

    public void Stop()
    {
        if (!_isRunning || _disposed)
        {
            return;
        }

        _isRunning = false;
        _isRebuildPending = false;
        TryStop(ActiveCoordinator, "Primary source stop");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _output.TransitionReceived -= OnChildTransitionReceived;
        _output.StatusChanged -= OnChildStatusChanged;
        if (_harness != null)
        {
            _harness.TransitionReceived -= OnChildTransitionReceived;
            _harness.StatusChanged -= OnChildStatusChanged;
        }

        try
        {
            _output.Dispose();
        }
        finally
        {
            _harness?.Dispose();
        }
    }

    private long StartActiveCoordinator()
    {
        try
        {
            return ActiveCoordinator.Start();
        }
        catch (Exception ex) when (_activeSource == CopilotPrimarySourceKind.Harness)
        {
            _errorLog?.Invoke("Harness primary startup", ex);
            var previous = _activeSource;
            TryStop(_harness, "Harness primary stop after startup failure");
            _activeSource = CopilotPrimarySourceKind.Output;
            _isRebuildPending = true;
            var generation = _output.Start();
            RaiseActiveSourceChanged(previous, _activeSource, "harness-start-failed-fallback");
            return generation;
        }
    }

    private void OnChildTransitionReceived(object sender, CopilotSourceTransitionEventArgs e)
    {
        if (!_isRunning || !IsActiveSender(sender))
        {
            return;
        }

        var handlers = TransitionReceived;
        if (handlers == null)
        {
            return;
        }

        foreach (EventHandler<CopilotSourceTransitionEventArgs> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, e);
            }
            catch (Exception ex)
            {
                _errorLog?.Invoke("Primary transition dispatch", ex);
            }
        }
    }

    private void OnChildStatusChanged(object sender, CopilotSourceStatusEventArgs e)
    {
        if (!_isRunning || !IsActiveSender(sender))
        {
            return;
        }

        if (e.Status == CopilotSourceStatus.Reset)
        {
            _isRebuildPending = true;
        }

        var handlers = StatusChanged;
        if (handlers != null)
        {
            foreach (EventHandler<CopilotSourceStatusEventArgs> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(this, e);
                }
                catch (Exception ex)
                {
                    _errorLog?.Invoke("Primary status dispatch", ex);
                }
            }
        }

        if (_activeSource == CopilotPrimarySourceKind.Harness
            && ReferenceEquals(sender, _harness)
            && e.Status == CopilotSourceStatus.Unavailable)
        {
            if (_isTransitioning)
            {
                _pendingSource = CopilotPrimarySourceKind.Output;
                _pendingReason = "harness-unavailable-fallback";
            }
            else
            {
                SwitchTo(CopilotPrimarySourceKind.Output, "harness-unavailable-fallback");
            }
        }
    }

    private bool IsActiveSender(object sender)
    {
        return ReferenceEquals(sender, ActiveCoordinator);
    }

    private void ProcessPendingSwitch()
    {
        if (!_pendingSource.HasValue)
        {
            return;
        }

        var source = _pendingSource.Value;
        var reason = _pendingReason;
        _pendingSource = null;
        _pendingReason = null;
        SwitchTo(source, reason);
    }

    private void TryStop(ICopilotSourceCoordinator coordinator, string area)
    {
        if (coordinator == null)
        {
            return;
        }

        try
        {
            coordinator.Stop();
        }
        catch (Exception ex)
        {
            _errorLog?.Invoke(area, ex);
        }
    }

    private void RaiseActiveSourceChanged(
        CopilotPrimarySourceKind previous,
        CopilotPrimarySourceKind current,
        string reason)
    {
        var handlers = ActiveSourceChanged;
        if (handlers == null)
        {
            return;
        }

        var args = new CopilotPrimarySourceChangedEventArgs(previous, current, reason);
        foreach (EventHandler<CopilotPrimarySourceChangedEventArgs> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                _errorLog?.Invoke("Primary source change dispatch", ex);
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(CopilotPrimarySourceHost));
        }
    }
}