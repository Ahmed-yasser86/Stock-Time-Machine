using System.Net;
using Xunit;

namespace StockTimeMachine.Tests;

// Every API response carries the baseline browser-hardening headers,
// including error responses (a 400 written by the exception middleware must
// not bypass them).
public class SecurityHeadersTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public SecurityHeadersTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task SuccessResponse_CarriesBaselineSecurityHeaders()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Contains("frame-ancestors 'none'", Header(response, "Content-Security-Policy"));
    }

    [Fact]
    public async Task ErrorResponse_CarriesBaselineSecurityHeaders()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/timemachine/snapshot?date=2020-01-15");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values), $"missing header {name}");
        return string.Join(",", values!);
    }
}
