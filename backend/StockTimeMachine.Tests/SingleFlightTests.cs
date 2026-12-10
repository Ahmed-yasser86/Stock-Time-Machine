using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class SingleFlightTests
{
    [Fact]
    public async Task RunAsync_ConcurrentCallers_ShareOneCall()
    {
        var flight = new SingleFlight();
        var calls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int> Factory(CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            return 42;
        }

        var first = flight.RunAsync("k", Factory, CancellationToken.None);
        var second = flight.RunAsync("k", Factory, CancellationToken.None);
        gate.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.Equal(new[] { 42, 42 }, results);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RunAsync_AfterTheCallSettles_StartsANewCall()
    {
        var flight = new SingleFlight();
        var calls = 0;
        Task<int> Factory(CancellationToken ct)
        {
            calls++;
            return Task.FromResult(calls);
        }

        Assert.Equal(1, await flight.RunAsync("k", Factory, CancellationToken.None));
        Assert.Equal(2, await flight.RunAsync("k", Factory, CancellationToken.None));
    }

    [Fact]
    public async Task RunAsync_DifferentKeys_RunIndependently()
    {
        var flight = new SingleFlight();
        var calls = 0;
        Task<int> Factory(CancellationToken ct) => Task.FromResult(Interlocked.Increment(ref calls));

        var results = await Task.WhenAll(
            flight.RunAsync("a", Factory, CancellationToken.None),
            flight.RunAsync("b", Factory, CancellationToken.None));

        Assert.Equal(2, calls);
        Assert.Equal(new[] { 1, 2 }, results.OrderBy(r => r));
    }
}
