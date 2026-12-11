namespace StockTimeMachine;

// Runs an async initialization at most once. Concurrent callers wait for the
// single in-flight run instead of racing it; a failed run is never cached, so
// the next caller retries (a transient Qdrant/DB failure must not poison the
// process forever). Used for lazily ensured external resources.
public sealed class AsyncOnce
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _done;

    public bool IsComplete => _done;

    public async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken ct = default)
    {
        if (_done)
            return;
        await _gate.WaitAsync(ct);
        try
        {
            if (_done)
                return;
            await action(ct);
            _done = true;
        }
        finally
        {
            _gate.Release();
        }
    }
}
