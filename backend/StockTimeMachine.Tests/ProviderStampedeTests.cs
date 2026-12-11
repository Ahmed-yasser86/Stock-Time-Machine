using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Provider stampede: a burst of identical cache misses must spend provider
// quota once. The single-flight entry is shared by every waiter, and a failed
// shared call is observed by all of them without poisoning the next attempt.
public class ProviderStampedeTests
{
    private sealed class CountingProvider
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;

        public void Release() => _gate.TrySetResult();

        public async Task<string> FetchAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await _gate.Task.WaitAsync(ct);
            return "payload";
        }
    }

    [Fact]
    public async Task ConcurrentIdenticalMisses_CollapseToOneProviderCall()
    {
        var flight = new SingleFlight();
        var provider = new CountingProvider();
        const int callers = 50;

        // Every call registers synchronously before the provider is released,
        // so all fifty waiters are attached to the same in-flight call.
        var calls = Enumerable.Range(0, callers)
            .Select(_ => flight.RunAsync("quote:TSLA:2020-02-20", ct => provider.FetchAsync(ct), CancellationToken.None))
            .ToArray();
        provider.Release();

        var results = await Task.WhenAll(calls);

        Assert.Equal(1, provider.Calls);
        Assert.All(results, r => Assert.Equal("payload", r));
    }

    [Fact]
    public async Task FailedSharedCall_ReachesEveryWaiter_AndTheNextMissRetries()
    {
        var flight = new SingleFlight();
        var calls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int> FailingFactory(CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            await gate.Task.WaitAsync(ct);
            throw new InvalidOperationException("provider down");
        }

        var first = flight.RunAsync("quote:TSLA", FailingFactory, CancellationToken.None);
        var second = flight.RunAsync("quote:TSLA", FailingFactory, CancellationToken.None);
        gate.SetResult();

        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        Assert.Equal(1, calls);

        // The settled entry is removed, so the next miss starts a fresh call.
        Assert.Equal(7, await flight.RunAsync("quote:TSLA", _ => Task.FromResult(7), CancellationToken.None));
    }
}
