using System.Net;
using Xunit;

namespace StockTimeMachine.Tests;

// Immutable GETs (the API banner and the published methodology) may be cached
// and revalidated; live state (health) must not be. Conditional caching is
// opt-in per path, never a blanket header on every response, and a response
// to a credentialed request is never marked shared-cacheable.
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
    public async Task CachedResponse_VariesOnCredentialsAndEncoding()
    {
        var response = await _factory.CreateClient().GetAsync("/");

        var vary = response.Headers.Vary;
        Assert.Contains("Authorization", vary);
        Assert.Contains("Cookie", vary);
        Assert.Contains("Accept-Encoding", vary);
    }

    [Fact]
    public async Task Methodology_WithCredentials_IsNeverPublic()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/timemachine/methodology");
        request.Headers.TryAddWithoutValidation("Cookie", "session=abc");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.False(response.Headers.CacheControl?.Public);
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

    [Theory]
    [InlineData("weak")]
    [InlineData("list")]
    [InlineData("wildcard")]
    public async Task Root_IfNoneMatchVariants_Return304(string variant)
    {
        var client = _factory.CreateClient();
        var first = await client.GetAsync("/");
        var etag = first.Headers.ETag!.ToString();
        var value = variant switch
        {
            "weak" => "W/" + etag,
            "list" => "\"stale\", " + etag,
            _ => "*",
        };

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.TryAddWithoutValidation("If-None-Match", value);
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

    // HEAD must reach the endpoint and receive the same validators as GET,
    // with the GET representation's length and no body.
    [Theory]
    [InlineData("/")]
    [InlineData("/api/timemachine/methodology")]
    public async Task Head_ImmutableGet_CarriesValidatorAndContentLengthWithoutBody(string path)
    {
        var client = _factory.CreateClient();
        var get = await client.GetAsync(path);
        var getLength = (await get.Content.ReadAsByteArrayAsync()).Length;

        using var request = new HttpRequestMessage(HttpMethod.Head, path);
        var head = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.NotNull(head.Headers.ETag);
        Assert.Equal(getLength, head.Content.Headers.ContentLength);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/timemachine/methodology")]
    public async Task Head_MatchingIfNoneMatch_Returns304WithoutContentLength(string path)
    {
        var client = _factory.CreateClient();
        var get = await client.GetAsync(path);
        var etag = get.Headers.ETag!;

        using var request = new HttpRequestMessage(HttpMethod.Head, path);
        request.Headers.IfNoneMatch.Add(etag);
        var head = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, head.StatusCode);
        Assert.Null(head.Content.Headers.ContentLength);
    }
}
