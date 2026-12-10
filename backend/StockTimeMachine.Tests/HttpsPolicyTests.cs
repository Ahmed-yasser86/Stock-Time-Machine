using System.Net;
using Xunit;

namespace StockTimeMachine.Tests;

// Behind a TLS-terminating ingress the API sees plain HTTP with
// X-Forwarded-Proto. When forwarded headers are enabled it must recognize the
// original HTTPS request and emit HSTS; a plain HTTP request must not.
public class HttpsPolicyTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public HttpsPolicyTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task ForwardedHttpsRequest_CarriesHsts()
    {
        var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Security:ForwardedHeaders", "true"));
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Forwarded-Proto", "https");
        // HSTS is deliberately not applied to localhost.
        request.Headers.Host = "api.example.com";

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task PlainHttpRequest_DoesNotCarryHsts()
    {
        var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Security:ForwardedHeaders", "true"));
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Host = "api.example.com";

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }
}
