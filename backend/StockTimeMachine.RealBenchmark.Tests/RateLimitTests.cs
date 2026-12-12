using System.Net;
using System.Text.Json;

namespace StockTimeMachine.RealBenchmark.Tests;

// Strict-rate-limit and cost-budget behaviour. These are pure/unit-level:
// no network call is made, so they are safe to run offline.
public class RateLimitTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Retry_ladder_is_90_120_180_and_then_capped()
    {
        var policy = new RateLimitPolicy();
        Assert.Equal(TimeSpan.FromSeconds(90), policy.DelayFor(1, null));
        Assert.Equal(TimeSpan.FromSeconds(120), policy.DelayFor(2, null));
        Assert.Equal(TimeSpan.FromSeconds(180), policy.DelayFor(3, null));
        Assert.Equal(TimeSpan.FromSeconds(180), policy.DelayFor(40, null));
    }

    [Fact]
    public void Multi_hour_server_hint_is_capped_but_the_ladder_still_grows()
    {
        var policy = new RateLimitPolicy { MaxHonoredRetryAfter = TimeSpan.FromSeconds(90) };
        var huge = TimeSpan.FromSeconds(12009);
        Assert.Equal(TimeSpan.FromSeconds(90), policy.DelayFor(1, huge));
        Assert.Equal(TimeSpan.FromSeconds(120), policy.DelayFor(2, huge));
        Assert.Equal(TimeSpan.FromSeconds(180), policy.DelayFor(3, huge));
    }

    [Fact]
    public void Short_server_hint_never_shortens_the_ladder()
    {
        var policy = new RateLimitPolicy();
        Assert.Equal(TimeSpan.FromSeconds(90), policy.DelayFor(1, TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(null, null, 30.0)]
    [InlineData(12.0, null, 12.0)]
    [InlineData(null, 45.0, 45.0)]
    [InlineData(12.0, 45.0, 45.0)]
    public void Retry_after_takes_the_largest_known_form(double? deltaSeconds, double? dateSeconds, double expected)
    {
        var now = new DateTimeOffset(2026, 12, 12, 4, 0, 0, TimeSpan.Zero);
        var delta = deltaSeconds is null ? (TimeSpan?)null : TimeSpan.FromSeconds(deltaSeconds.Value);
        var date = dateSeconds is null ? (DateTimeOffset?)null : now.AddSeconds(dateSeconds.Value);
        var resolved = GeminiEmbedder.ResolveRetryAfter(delta, date, now);
        Assert.Equal(expected, (resolved ?? TimeSpan.FromSeconds(30)).TotalSeconds);
    }

    [Fact]
    public void Cache_key_is_content_addressed()
    {
        var a = GeminiEmbedder.CacheKey("model-x", "same text");
        var b = GeminiEmbedder.CacheKey("model-x", "same text");
        var c = GeminiEmbedder.CacheKey("model-x", "other text");
        var d = GeminiEmbedder.CacheKey("model-y", "same text");
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.NotEqual(a, d);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public void Only_transient_statuses_are_retried(HttpStatusCode status, bool retryable) =>
        Assert.Equal(retryable, GeminiEmbedder.IsRetryable(status));

    [Fact]
    public void Cost_budget_refuses_to_cross_the_cap()
    {
        var budget = new CostBudget(0.10, 0.20);
        budget.Charge(100_000); // $0.02
        Assert.Equal(0.02, budget.SpentUsd, 9);
        Assert.False(budget.WouldExceed(100_000)); // $0.04 total
        budget.Charge(100_000);
        Assert.True(budget.WouldExceed(400_000)); // would be $0.12
        Assert.Throws<CostCapExceededException>(() => budget.Charge(400_000));
    }

    [Fact]
    public void Rate_per_minute_converts_to_a_minimum_interval()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), RateLimitPolicy.IntervalForRate(60));
        Assert.Equal(TimeSpan.FromMilliseconds(500), RateLimitPolicy.IntervalForRate(120));
        Assert.Throws<ArgumentOutOfRangeException>(() => RateLimitPolicy.IntervalForRate(0));
    }

    [Fact]
    public void Token_window_blocks_until_the_oldest_request_ages_out()
    {
        var window = new MinuteTokenWindow(30_000);
        Assert.Equal(TimeSpan.Zero, window.RequiredWait(Noon, 20_000));
        window.Commit(Noon, 20_000);
        Assert.Equal(TimeSpan.Zero, window.RequiredWait(Noon, 10_000)); // exactly at budget
        Assert.Equal(TimeSpan.FromSeconds(60), window.RequiredWait(Noon, 10_001));
        Assert.Equal(TimeSpan.FromSeconds(30), window.RequiredWait(Noon.AddSeconds(30), 10_001));
        Assert.Equal(TimeSpan.Zero, window.RequiredWait(Noon.AddSeconds(60), 10_001));
    }

    [Fact]
    public void Token_window_refuses_a_single_request_larger_than_the_minute_budget()
    {
        var window = new MinuteTokenWindow(30_000);
        Assert.Throws<ArgumentOutOfRangeException>(() => window.RequiredWait(Noon, 30_001));
    }

    [Theory]
    [InlineData(2026, 12, 12, 4, 33, 0, "2026-12-11")] // before the 07:59:59Z reset
    [InlineData(2026, 12, 12, 7, 59, 0, "2026-12-11")]
    [InlineData(2026, 12, 12, 8, 0, 0, "2026-12-12")]  // after it
    [InlineData(2026, 12, 13, 2, 0, 0, "2026-12-12")]
    public void Quota_day_rolls_at_the_daily_reset(int y, int mo, int d, int h, int mi, int s, string expected) =>
        Assert.Equal(expected, DailyRequestBudget.QuotaDay(new DateTimeOffset(y, mo, d, h, mi, s, TimeSpan.Zero)));

    [Fact]
    public void Daily_request_budget_persists_and_resets_on_the_next_quota_day()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quota-{Guid.NewGuid():N}.json");
        try
        {
            var first = new DailyRequestBudget(3, path);
            Assert.True(first.TryReserve(Noon));
            Assert.True(first.TryReserve(Noon));
            Assert.True(first.TryReserve(Noon));
            Assert.False(first.TryReserve(Noon));

            var second = new DailyRequestBudget(3, path);
            Assert.False(second.TryReserve(Noon)); // persisted
            Assert.True(second.TryReserve(Noon.AddDays(1))); // new quota day
            Assert.Equal(1, second.Used);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null, "tokens-per-minute-or-burst")]
    [InlineData(45.0, "tokens-per-minute-or-burst")]
    [InlineData(3600.0, "daily-request-quota-suspected")]
    [InlineData(12009.0, "daily-request-quota-suspected")]
    public void Retry_window_is_classified_from_the_server_hint(double? hintSeconds, string expected)
    {
        var hint = hintSeconds is null ? (TimeSpan?)null : TimeSpan.FromSeconds(hintSeconds.Value);
        Assert.Equal(expected, RetryLog.ClassifyWindow(hint));
    }

    [Fact]
    public void Retry_log_appends_machine_readable_records()
    {
        var path = Path.Combine(Path.GetTempPath(), $"retry-{Guid.NewGuid():N}.jsonl");
        try
        {
            RetryLog.Append(path, new RetryRecord(
                "2026-12-12T05:00:00Z", 3, 429, 12009, 180, 12345.5, 17, "daily-request-quota-suspected", "quota"));
            RetryLog.Append(path, new RetryRecord(
                "2026-12-12T05:03:00Z", 4, 429, 40, 180, 12345.5, 18, "tokens-per-minute-or-burst", "quota"));
            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            using var first = JsonDocument.Parse(lines[0]);
            Assert.Equal(429, first.RootElement.GetProperty("httpStatus").GetInt32());
            Assert.Equal(12009, first.RootElement.GetProperty("requestedWaitSeconds").GetDouble());
            Assert.Equal(180, first.RootElement.GetProperty("honoredWaitSeconds").GetDouble());
            Assert.Equal(12345.5, first.RootElement.GetProperty("tokensSpent").GetDouble());
            Assert.Equal(17, first.RootElement.GetProperty("requestsMade").GetInt64());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
