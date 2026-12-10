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
}
