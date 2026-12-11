using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace StockTimeMachine.Tests;

// HttpLogging must observe the status the client actually received. The
// conditional-GET middleware rewrites a 200 into a 304 on the way out, so a
// logger registered inside it would report a status that was never sent.
public class ConditionalGetLoggingTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ConditionalGetLoggingTests(ApiContractTests.Factory factory) => _factory = factory;

    private sealed class StatusProbe : IHttpLoggingInterceptor
    {
        public ConcurrentQueue<int> Statuses { get; } = new();

        public ValueTask OnRequestAsync(HttpLoggingInterceptorContext logContext) => default;

        public ValueTask OnResponseAsync(HttpLoggingInterceptorContext logContext)
        {
            Statuses.Enqueue(logContext.HttpContext.Response.StatusCode);
            return default;
        }
    }

    [Fact]
    public async Task RevalidatedRequest_HttpLoggingObservesThe304ActuallySent()
    {
        var probe = new StatusProbe();
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IHttpLoggingInterceptor>(probe)));
        var client = factory.CreateClient();

        var first = await client.GetAsync("/");
        var etag = first.Headers.ETag;
        Assert.NotNull(etag);

        probe.Statuses.Clear();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.IfNoneMatch.Add(etag!);
        var second = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);

        Assert.Equal(new[] { 304 }, probe.Statuses);
    }
}
