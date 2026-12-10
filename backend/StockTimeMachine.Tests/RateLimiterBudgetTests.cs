using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// A request bigger than the whole per-minute budget can never be satisfied;
// waiting for it would hang the caller forever.
public class RateLimiterBudgetTests
{
    private static AdaptiveRateLimiter Limiter(double tpm) =>
        new(new RatePolicy
        {
            InitialBatchSize = 1,
            MaxBatchSize = 1,
            TokensPerMinute = tpm,
        });

    [Fact]
    public async Task Acquire_TokensAboveBudget_FailsInsteadOfWaitingForever()
    {
        var limiter = Limiter(tpm: 10);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => limiter.AcquireAsync(11, cts.Token));
    }
}
