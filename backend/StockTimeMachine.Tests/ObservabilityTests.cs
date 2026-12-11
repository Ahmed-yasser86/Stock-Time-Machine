using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Xunit;

namespace StockTimeMachine.Tests;

// Observability contract for the API surface: every response carries a
// correlation id (echoed only when it is a sane token), and each request
// produces a trace activity plus request metrics under one named source.
public class ObservabilityTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ObservabilityTests(ApiContractTests.Factory factory) => _factory = factory;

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
        var activities = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "StockTimeMachine.Api",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        var measurements = new ConcurrentQueue<(string Instrument, KeyValuePair<string, object?>[] Tags)>();
        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == "StockTimeMachine.Api")
                    l.EnableMeasurementEvents(instrument);
            },
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
            measurements.Enqueue((instrument.Name, tags.ToArray())));
        meterListener.SetMeasurementEventCallback<double>((instrument, _, tags, _) =>
            measurements.Enqueue((instrument.Name, tags.ToArray())));
        meterListener.Start();

        var client = _factory.CreateClient();
        await client.GetAsync("/health");

        var activity = Assert.Single(activities);
        Assert.Equal("http.request", activity.OperationName);
        Assert.Contains(activity.Tags, t => t.Key == "url.path" && t.Value == "/health");
        Assert.Contains(measurements, m =>
            m.Instrument == "http.server.requests" &&
            m.Tags.Any(t => t.Key == "url.path" && (string?)t.Value == "/health"));
    }
}
