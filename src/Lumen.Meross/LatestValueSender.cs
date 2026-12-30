namespace Lumen.Meross;

/// <summary>
/// For sliders. Sends one value at a time. While a send is running only the newest value is kept,
/// and it goes out as soon as that send ends.
/// </summary>
public sealed class LatestValueSender<T>(Func<T, CancellationToken, Task> send) : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private (bool Waiting, T? Value) _next;
    private bool _running;
    private bool _disposed;
    private Task _loop = Task.CompletedTask;

    /// <summary>Raised when a send throws. Later values are still sent.</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>Hands over a new value and returns at once.</summary>
    public void Post(T value)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _next = (true, value);
            if (_running) return;
            _running = true;
            _loop = Task.Run(RunAsync);
        }
    }

    /// <summary>Finishes when nothing is being sent and nothing is waiting.</summary>
    public Task WhenIdleAsync()
    {
        lock (_gate) return _loop;
    }

    /// <summary>Drops any waiting value and stops the send that is running.</summary>
    public async ValueTask DisposeAsync()
    {
        Task loop;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _next = default;
            loop = _loop;
        }
        await _stop.CancelAsync().ConfigureAwait(false);
        await loop.ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task RunAsync()
    {
        while (true)
        {
            T value;
            lock (_gate)
            {
                if (!_next.Waiting)
                {
                    _running = false;
                    return;
                }
                value = _next.Value!;
                _next = default;
            }

            try
            {
                await send(value, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception e)
            {
                try { Failed?.Invoke(this, e); }
                catch (Exception) { /* A faulty listener must not stop the slider. */ }
            }
        }
    }
}
