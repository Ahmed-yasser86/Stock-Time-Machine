using System.Net;
using Xunit;

namespace StockTimeMachine.Tests;

// Immutable GETs (the API banner and the published methodology) may be cached
// and revalidated; live state (health) must not be. Conditional caching is
// opt-in per path, never a blanket header on every response.
public class ConditionalGetTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ConditionalGetTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task Root_ImmutableGet_CarriesETagAndCacheControl()
    {
        var response = await _factory.CreateClient().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.True(response.Headers.CacheControl?.Public);
        Assert.True(response.Headers.CacheControl?.MaxAge > TimeSpan.Zero);
    }

    [Fact]
    public async Task Root_MatchingIfNoneMatch_Returns304WithoutBody()
    {
        var client = _factory.CreateClient();
        var first = await client.GetAsync("/");
        var etag = first.Headers.ETag;
        Assert.NotNull(etag);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.IfNoneMatch.Add(etag!);
        var second = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Root_StaleIfNoneMatch_ReturnsFullBody()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.TryAddWithoutValidation("If-None-Match", "\"stale\"");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Methodology_ImmutableGet_CarriesETag()
    {
        var response = await _factory.CreateClient().GetAsync("/api/timemachine/methodology");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
    }

    [Fact]
    public async Task Health_LiveState_IsNotCached()
    {
        var response = await _factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Headers.CacheControl);
    }
}
