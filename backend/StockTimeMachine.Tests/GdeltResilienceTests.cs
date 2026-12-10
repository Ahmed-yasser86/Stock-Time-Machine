using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class GdeltResilienceTests
{
    private static IConfiguration CloudConfig(int paceMs = 0, int? circuitThreshold = null, int? circuitCooldownSeconds = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Gdelt:ApiKey"] = "test-key",
            ["Gdelt:CloudBaseUrl"] = "https://gdeltcloud.com",
            ["Gdelt:MinRequestIntervalMs"] = paceMs.ToString(),
        };
        if (circuitThreshold is not null)
            values["Gdelt:CircuitFailureThreshold"] = circuitThreshold.Value.ToString();
        if (circuitCooldownSeconds is not null)
            values["Gdelt:CircuitCooldownSeconds"] = circuitCooldownSeconds.Value.ToString();
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private const string CloudSearch = """
        {"success": true, "query": "MSFT", "count": 1, "data": [
          {"entity_id": "e_msft", "name": "Microsoft Corporation",
           "identifiers": {"ticker": ["MSFT"]}}
        ]}
        """;

    private const string CloudStories = """
        {"success": true, "data": [
          {"id": "s1", "title": "Story", "story_date": "2020-01-10",
           "top_articles": [
             {"title": "Past article", "url": "https://example.com/a1", "domain": "example.com"}]}
        ]}
        """;

    [Fact]
    public async Task Cloud_RecoversAfterTransient429s()
    {
        int searches = 0;
        var handler = new RoutedHttpMessageHandler()
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/search") && ++searches <= 2,
                "", HttpStatusCode.TooManyRequests,
                new Dictionary<string, string> { ["Retry-After"] = "0" })
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/search"), CloudSearch)
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/stories"), CloudStories);
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance, CloudConfig());

        var result = await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15));

        var single = Assert.Single(result);
        Assert.Equal("Past article", single.Title);
        // 2 throttled resolves + resolve + one stories call per traversed day.
        Assert.Equal(3 + 8, handler.Calls);
    }

    [Fact]
    public async Task Cloud_Persistent429_PropagatesAfterBoundedRetries()
    {
        var handler = new RoutedHttpMessageHandler()
            .When(_ => true, "", HttpStatusCode.TooManyRequests,
                new Dictionary<string, string> { ["Retry-After"] = "0" });
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance, CloudConfig());

        await Assert.ThrowsAsync<RateLimitExceededException>(
            () => provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        Assert.Equal(5, handler.Calls); // 1 initial + 4 retries (policy MaxAttempts), then give up
    }

    [Fact]
    public async Task Cloud_RetryAfterHeader_IsHonored()
    {
        var handler = new RoutedHttpMessageHandler()
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/search"),
                "", HttpStatusCode.TooManyRequests,
                new Dictionary<string, string> { ["Retry-After"] = "2" })
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/stories"), CloudStories);
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance, CloudConfig());
        // Entity resolve fails over to symbol query; both 429 once each side.
        // Simplify: search succeeds on retry — covered above; here assert the wait.
        var sw = Stopwatch.StartNew();
        await Assert.ThrowsAsync<RateLimitExceededException>(
            () => provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        sw.Stop();
        // 4 attempts × ~2s server-asked waits (resolve retried: company+symbol queries).
        Assert.True(sw.Elapsed >= TimeSpan.FromSeconds(3), $"only waited {sw.Elapsed}");
    }

    [Fact]
    public async Task Cloud_Pacing_SpacesRapidSearches()
    {
        var handler = new RoutedHttpMessageHandler()
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/search"), CloudSearch)
            .When(r => r.RequestUri!.AbsolutePath.EndsWith("/stories"), CloudStories);
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance, CloudConfig(paceMs: 400));

        var sw = Stopwatch.StartNew();
        await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15));
        await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15));
        sw.Stop();

        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(300), $"only spaced {sw.Elapsed}");
    }

    [Fact]
    public async Task Cloud_RepeatedHardFailures_OpenCircuitAndStopCalling()
    {
        int calls = 0;
        var handler = new RoutedHttpMessageHandler()
            .When(_ => { calls++; return true; }, "boom", HttpStatusCode.InternalServerError);
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance,
            CloudConfig(circuitThreshold: 2, circuitCooldownSeconds: 60));

        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        var callsWhenOpen = calls;
        Assert.True(callsWhenOpen > 0);

        // Circuit is open now: the call is short-circuited, no HTTP attempted.
        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        Assert.Equal(callsWhenOpen, calls);
    }

    // A one-second cooldown: after it elapses an Open breaker admits a probe.
    // If a probe that fails (or is cancelled) is not resolved, the breaker
    // stays HalfOpen and every later call is rejected forever.
    [Fact]
    public async Task HalfOpenProbeJsonError_IsResolvedAndLaterCallsStillProbe()
    {
        var handler = new SequenceHandler(
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not-json") },
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance,
            CloudConfig(circuitThreshold: 1, circuitCooldownSeconds: 1));

        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        await Task.Delay(1100);
        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        await Task.Delay(1100);
        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));

        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task HalfOpenProbeCancelled_IsResolvedAndLaterCallsStillProbe()
    {
        using var cts = new CancellationTokenSource();
        var handler = new SequenceHandler(
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            () => { cts.Cancel(); throw new OperationCanceledException(cts.Token); },
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = new GdeltCloudNewsProvider(
            new HttpClient(handler), NullLogger<GdeltCloudNewsProvider>.Instance,
            CloudConfig(circuitThreshold: 1, circuitCooldownSeconds: 1));

        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));
        await Task.Delay(1100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15), cts.Token));
        await Task.Delay(1100);
        Assert.Empty(await provider.SearchAsync("MSFT", new DateOnly(2020, 1, 15)));

        Assert.Equal(3, handler.Calls);
    }

    private sealed class SequenceHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _steps;
        public int Calls { get; private set; }

        public SequenceHandler(params Func<HttpResponseMessage>[] steps) =>
            _steps = new Queue<Func<HttpResponseMessage>>(steps);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var step = _steps.Count > 0
                ? _steps.Dequeue()
                : () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            return Task.FromResult(step());
        }
    }

    [Fact]
    public void ParseRetryAfter_HandlesForms()
    {
        using var seconds = new HttpResponseMessage();
        seconds.Headers.TryAddWithoutValidation("Retry-After", "120");
        Assert.Equal(TimeSpan.FromSeconds(120), RateLimitHeaders.ParseRetryAfter(seconds.Headers));

        using var missing = new HttpResponseMessage();
        Assert.Null(RateLimitHeaders.ParseRetryAfter(missing.Headers));

        using var garbage = new HttpResponseMessage();
        garbage.Headers.TryAddWithoutValidation("Retry-After", "soon");
        Assert.Null(RateLimitHeaders.ParseRetryAfter(garbage.Headers));
    }
}
