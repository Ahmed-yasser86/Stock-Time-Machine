using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The shared budget is optional: without it the local rhythm is unchanged,
// with it every acquire reserves spacing (and tokens when metered) first.
public class SharedRateLimitTests
{
    private sealed class FakeShare : IRateLimitShare
    {
        private readonly Queue<TimeSpan> _spacing;
        public int SpacingCalls { get; private set; }
        public int TokenCalls { get; private set; }

        public FakeShare(params TimeSpan[] spacing) => _spacing = new Queue<TimeSpan>(spacing);

        public Task<TimeSpan> ReserveSpacingAsync(string scope, int delayMs, CancellationToken ct = default)
        {
            SpacingCalls++;
            return Task.FromResult(_spacing.Count > 0 ? _spacing.Dequeue() : TimeSpan.Zero);
        }

        public Task<TimeSpan> ReserveTokensAsync(string scope, double tokens, double tokensPerMinute, CancellationToken ct = default)
        {
            TokenCalls++;
            return Task.FromResult(TimeSpan.Zero);
        }
    }

    [Fact]
    public async Task Acquire_MeteredScope_ReservesSpacingAndTokens()
    {
        var share = new FakeShare();
        var limiter = new AdaptiveRateLimiter(
            new RatePolicy { InitialDelayMs = 0, MinDelayMs = 0, TokensPerMinute = 10 }, share, "gemini-embed");

        await limiter.AcquireAsync(0);

        Assert.Equal(1, share.SpacingCalls);
        Assert.Equal(1, share.TokenCalls);
    }

    [Fact]
    public async Task Acquire_BusyShare_WaitsThenRetries()
    {
        var share = new FakeShare(TimeSpan.FromMilliseconds(5), TimeSpan.Zero);
        var limiter = new AdaptiveRateLimiter(
            new RatePolicy { InitialDelayMs = 0, MinDelayMs = 0 }, share, "gdelt");

        await limiter.AcquireAsync(0);

        Assert.Equal(2, share.SpacingCalls);
    }

    // ARCH-005: the shared budget is supplied by the composition root, not
    // constructed by the Application-layer registry (no Application →
    // Infrastructure edge for RedisRateLimitShare).
    [Fact]
    public async Task Registry_UsesSharedBudgetSuppliedByHost()
    {
        var share = new FakeShare();
        RateLimiterRegistry.Reset();
        try
        {
            RateLimiterRegistry.UseSharedBudget(share);
            var limiter = RateLimiterRegistry.Get("gdelt", new ConfigurationBuilder().Build());

            await limiter.AcquireAsync(0);

            Assert.Equal(1, share.SpacingCalls);
        }
        finally
        {
            RateLimiterRegistry.Reset();
        }
    }

    [Fact]
    public async Task Acquire_WithoutShare_KeepsLocalBehavior()
    {
        var limiter = new AdaptiveRateLimiter(new RatePolicy { InitialDelayMs = 0, MinDelayMs = 0 });

        await limiter.AcquireAsync(0);

        Assert.Equal(0, limiter.DelayMs);
    }

    // Requires a running Redis (docker: redis:7-alpine on 6379).
    // Run with STM_REDIS_TESTS=1; the suite stays hermetic otherwise.
    [Fact]
    public async Task Redis_Spacing_IsSharedAcrossInstances()
    {
        if (Environment.GetEnvironmentVariable("STM_REDIS_TESTS") != "1")
            return;

        using var podA = new RedisRateLimitShare("localhost:6379");
        using var podB = new RedisRateLimitShare("localhost:6379");
        var scope = "audit-" + Guid.NewGuid().ToString("N");

        var first = await podA.ReserveSpacingAsync(scope, 800);
        var second = await podB.ReserveSpacingAsync(scope, 800);

        Assert.Equal(TimeSpan.Zero, first);
        Assert.True(second.TotalMilliseconds >= 500, $"second reservation must wait, got {second}");

        await Task.Delay(second);
        var third = await podB.ReserveSpacingAsync(scope, 800);
        Assert.Equal(TimeSpan.Zero, third);
    }
}
