using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Xunit;

namespace StockTimeMachine.Tests;

// Process-wide listeners see every request in the process, so this class runs
// alone: its collection is declared non-parallel.
[CollectionDefinition("Observability", DisableParallelization = true)]
public sealed class ObservabilityCollection { }

// Observability contract for the API surface: every response carries a
// correlation id (echoed only when it is a sane token), and each request
// produces a trace activity plus request metrics under one named source,
// tagged by route template rather than by the raw request path.
[Collection("Observability")]
public class ObservabilityTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ObservabilityTests(ApiContractTests.Factory factory) => _factory = factory;

    private sealed class Capture : IDisposable
    {
        public ConcurrentQueue<Activity> Activities { get; } = new();
        public ConcurrentQueue<(string Instrument, KeyValuePair<string, object?>[] Tags)> Measurements { get; } = new();

        private readonly ActivityListener _activityListener;
        private readonly MeterListener _meterListener;

        public Capture()
        {
            _activityListener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "StockTimeMachine.Api",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = Activities.Enqueue,
            };
            ActivitySource.AddActivityListener(_activityListener);
            _meterListener = new MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == "StockTimeMachine.Api")
                        l.EnableMeasurementEvents(instrument);
                },
            };
            _meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
                Measurements.Enqueue((instrument.Name, tags.ToArray())));
            _meterListener.SetMeasurementEventCallback<double>((instrument, _, tags, _) =>
                Measurements.Enqueue((instrument.Name, tags.ToArray())));
            _meterListener.Start();
        }

        public static string? Tag(KeyValuePair<string, object?>[] tags, string key) =>
            tags.Where(t => t.Key == key).Select(t => (string?)t.Value).FirstOrDefault();

        public void Dispose()
        {
            _activityListener.Dispose();
            _meterListener.Dispose();
        }
    }

    [Fact]
    public async Task Response_CarriesGeneratedCorrelationId()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        var id = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        Assert.False(string.IsNullOrWhiteSpace(id));
    }

    [Fact]
    public async Task ProvidedCorrelationId_IsEchoed()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Correlation-ID", "test-correlation-123");

        var response = await client.SendAsync(request);

        Assert.Equal("test-correlation-123", Assert.Single(response.Headers.GetValues("X-Correlation-ID")));
    }

    [Theory]
    [InlineData("bad id with spaces")]
    [InlineData("")]
    public async Task InvalidCorrelationId_IsReplaced(string supplied)
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        if (supplied.Length > 0)
            request.Headers.Add("X-Correlation-ID", supplied);

        var response = await client.SendAsync(request);

        var id = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        Assert.NotEqual(supplied, id);
        Assert.False(string.IsNullOrWhiteSpace(id));
    }

    [Fact]
    public async Task Request_EmitsTraceActivityAndMetrics()
    {
        using var capture = new Capture();
        var client = _factory.CreateClient();

        await client.GetAsync("/health");

        Assert.Contains(capture.Activities, a =>
            a.OperationName == "http.request" &&
            a.Tags.Any(t => t.Key == "url.path" && t.Value?.EndsWith("health", StringComparison.Ordinal) == true));
        Assert.Contains(capture.Measurements, m =>
            m.Instrument == "http.server.requests" &&
            Capture.Tag(m.Tags, "url.path")?.EndsWith("health", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Request_TagsRouteTemplate_NotRawPath()
    {
        using var capture = new Capture();
        var client = _factory.CreateClient();

        // Unknown job id: the action answers immediately with an error event.
        await client.GetAsync("/api/timemachine/moves/stream/missing-job");

        var path = Assert.Single(capture.Activities
            .Where(a => a.OperationName == "http.request")
            .Select(a => a.Tags.Where(t => t.Key == "url.path").Select(t => t.Value).Single()));
        Assert.Contains("{jobId}", path);
        Assert.DoesNotContain("missing-job", path);

        var metricPaths = capture.Measurements
            .Where(m => m.Instrument == "http.server.requests")
            .Select(m => Capture.Tag(m.Tags, "url.path"))
            .ToList();
        Assert.Contains(metricPaths, p => p?.Contains("{jobId}", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(metricPaths, p => p?.Contains("missing-job", StringComparison.Ordinal) == true);
    }
}
