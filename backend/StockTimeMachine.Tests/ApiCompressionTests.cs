using System.Net;
using Xunit;

namespace StockTimeMachine.Tests;

// Large JSON payloads must be compressed when the client accepts it.
public class ApiCompressionTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ApiCompressionTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task JsonResponse_WhenGzipAccepted_IsCompressed()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AcceptEncoding.ParseAdd("gzip");

        var resp = await client.GetAsync("/health/db");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains("gzip", resp.Content.Headers.ContentEncoding);
    }
}
