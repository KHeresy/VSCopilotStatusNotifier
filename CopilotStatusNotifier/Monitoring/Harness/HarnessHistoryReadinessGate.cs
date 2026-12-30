namespace CopilotStatusNotifier;

internal sealed class HarnessHistoryReadinessGate : IDisposable
{
    private readonly Func<CancellationToken, Task> _ensureReadyAsync;
    private readonly Action _onReady;
    private readonly Action<Exception> _onFailed;
    private readonly Action<string> _diagnostic;
    private readonly Func<Exception, bool> _shouldRetry;
    private readonly TimeSpan _retryDelay;
    private readonly object _gate = new();
    private CancellationTokenSource _cancellation = new();
    private bool _started;
    private bool _disposed;

    public HarnessHistoryReadinessGate(
        Func<CancellationToken, Task> ensureReadyAsync,
        Action onReady,
        Action<Exception> onFailed = null,
        Action<string> diagnostic = null,
        Func<Exception, bool> shouldRetry = null,
        TimeSpan? retryDelay = null)
    {
        _ensureReadyAsync = ensureReadyAsync ?? throw new ArgumentNullException(nameof(ensureReadyAsync));
        _onReady = onReady ?? throw new ArgumentNullException(nameof(onReady));
        _onFailed = onFailed;
        _diagnostic = diagnostic;
        _shouldRetry = shouldRetry ?? (ex => ex is InvalidOperationException);
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(250);
        if (_retryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retryDelay));
        }
    }

    public void Start()
    {
        CancellationToken cancellationToken;
        lock (_gate)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
            cancellationToken = _cancellation.Token;
        }

        _ = RunAsync(cancellationToken);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cancellation.Cancel();
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await _ensureReadyAsync(cancellationToken);
                }
                catch (Exception ex) when (_shouldRetry(ex))
                {
                    _diagnostic?.Invoke("waiting");
                    await Task.Delay(_retryDelay, cancellationToken);
                    continue;
                }

                _diagnostic?.Invoke("ready");
                _onReady();
                return;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _diagnostic?.Invoke(ex.GetType().Name);
            try
            {
                _onFailed?.Invoke(ex);
            }
            catch
            {
            }
        }
    }
}