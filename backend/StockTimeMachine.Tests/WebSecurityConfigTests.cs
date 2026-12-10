using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace StockTimeMachine.Tests;

// Frontend origins come from configuration, not a hard-coded list, and the
// request logger must not capture headers (they carry cookies and tokens).
public class WebSecurityConfigTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public WebSecurityConfigTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task ConfiguredOrigin_IsAllowed()
    {
        var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Cors:AllowedOrigins", "https://app.example"));
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://app.example");

        var response = await client.SendAsync(request);

        Assert.Equal("https://app.example", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task UnknownOrigin_IsNotAllowed()
    {
        var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Cors:AllowedOrigins", "https://app.example"));
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void HttpLogging_DoesNotCaptureHeaders()
    {
        var options = _factory.Services.GetRequiredService<IOptions<HttpLoggingOptions>>().Value;

        Assert.False(options.LoggingFields.HasFlag(HttpLoggingFields.RequestHeaders));
        Assert.False(options.LoggingFields.HasFlag(HttpLoggingFields.ResponseHeaders));
        Assert.True(options.LoggingFields.HasFlag(HttpLoggingFields.RequestMethod));
        Assert.True(options.LoggingFields.HasFlag(HttpLoggingFields.RequestPath));
        Assert.True(options.LoggingFields.HasFlag(HttpLoggingFields.ResponseStatusCode));
    }
}
