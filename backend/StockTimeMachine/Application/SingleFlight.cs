using System.Collections.Concurrent;

namespace StockTimeMachine;

// Collapses concurrent misses for the same key into one in-flight call, so a
// burst of identical requests spends provider quota once instead of once per
// request. The first caller's cancellation token drives the shared call; every
// waiter observes its outcome. Entries are removed when the call settles, so
// the next miss starts fresh.
public sealed class SingleFlight
{
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _inFlight = new();

    public async Task<T> RunAsync<T>(string key, Func<CancellationToken, Task<T>> factory, CancellationToken ct)
    {
        var lazy = _inFlight.GetOrAdd(key, _ => new Lazy<Task<object?>>(
            async () => await factory(ct),
            LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return (T)(await lazy.Value)!;
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<object?>>>(key, lazy));
        }
    }
}
