using System.Net;
using Xunit;

namespace StockTimeMachine.Tests;

// The API must throttle inbound requests instead of letting any client hammer
// expensive endpoints. The limit is configurable so tests can pin it low.
public class ApiRateLimitTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ApiRateLimitTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task Requests_BeyondConfiguredLimit_Return429()
    {
        var factory = _factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:PermitLimit", "1"));
        var client = factory.CreateClient();

        var first = await client.GetAsync("/api/timemachine/health");
        var second = await client.GetAsync("/api/timemachine/health");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [Fact]
    public async Task RejectedRequest_CarriesRetryAfter()
    {
        var factory = _factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:PermitLimit", "1"));
        var client = factory.CreateClient();

        await client.GetAsync("/api/timemachine/health");
        var second = await client.GetAsync("/api/timemachine/health");

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        // A throttled client needs to know when to retry.
        Assert.True(second.Headers.TryGetValues("Retry-After", out var values),
            "429 response must carry Retry-After");
        Assert.True(int.TryParse(values!.First(), out var seconds) && seconds >= 0);
    }
}
