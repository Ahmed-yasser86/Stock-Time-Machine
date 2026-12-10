using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The GDELT Project DOC endpoint is /doc/doc with mode=artlist and maxrecords;
// a wrong path returns 404 for every live read.
public class GdeltEndpointTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly string _body;

        public RecordingHandler(string body = "{\"articles\": []}") => _body = body;

        public List<string> Uris { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Uris)
                Uris.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_body)
            });
        }
    }

    [Fact]
    public async Task Range_Query_IsUrlEscaped()
    {
        var handler = new RecordingHandler();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Gdelt:BaseUrl"] = "https://api.gdeltproject.org/api/v2",
        }).Build();
        var provider = new GdeltNewsProvider(new HttpClient(handler), NullLogger<GdeltNewsProvider>.Instance, config);

        await provider.SearchRangeAsync("A&B", "A&B",
            new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2), new DateOnly(2026, 6, 15), 5);

        Assert.Contains(handler.Uris, u => u.Contains("query=A%26B"));
        Assert.DoesNotContain(handler.Uris, u => u.Contains("query=A&B"));
    }

    [Fact]
    public async Task Project_SeendateWithTrailingZ_IsParsed()
    {
        var handler = new RecordingHandler(
            "{\"articles\":[{\"url\":\"https://example.com/a\",\"title\":\"Nvidia surges\",\"seendate\":\"20260615T120000Z\",\"domain\":\"example.com\"}]}");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Gdelt:BaseUrl"] = "https://api.gdeltproject.org/api/v2",
        }).Build();
        var provider = new GdeltNewsProvider(new HttpClient(handler), NullLogger<GdeltNewsProvider>.Instance, config);

        var rows = await provider.SearchAsync("NVDA", new DateOnly(2026, 6, 15));

        var article = Assert.Single(rows);
        Assert.Equal(new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc), article.PublishedAt);
    }

    [Fact]
    public async Task Project_Request_UsesDocEndpointWithArtlistMode()
    {
        var handler = new RecordingHandler();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Gdelt:BaseUrl"] = "https://api.gdeltproject.org/api/v2",
        }).Build();
        var provider = new GdeltNewsProvider(new HttpClient(handler), NullLogger<GdeltNewsProvider>.Instance, config);

        await provider.SearchAsync("MSFT", new DateOnly(2026, 6, 15));

        Assert.NotEmpty(handler.Uris);
        foreach (var uri in handler.Uris)
        {
            Assert.StartsWith("https://api.gdeltproject.org/api/v2/doc/doc?", uri);
            Assert.Contains("mode=artlist", uri);
            Assert.Contains("maxrecords=", uri);
            Assert.DoesNotContain("/doc/search", uri);
        }
    }
}
