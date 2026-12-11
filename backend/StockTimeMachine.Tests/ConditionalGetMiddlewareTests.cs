using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;
using StockTimeMachine.Web.Middleware;

namespace StockTimeMachine.Tests;

// Unit-level contract for the conditional-GET middleware: buffering must be
// bounded, the buffered representation must not be copied just to hash it, and
// HEAD carries the same validators as GET without a body.
public class ConditionalGetMiddlewareTests
{
    private static ConditionalGetMiddleware Middleware(
        RequestDelegate next, Dictionary<string, string?>? settings = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings ?? new Dictionary<string, string?>())
            .Build();
        return new ConditionalGetMiddleware(next, config,
            Microsoft.Extensions.Options.Options.Create(
                new Microsoft.AspNetCore.Authorization.AuthorizationOptions()));
    }

    private static DefaultHttpContext Context(string method, Stream body, string path = "/")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Response.Body = body;
        return context;
    }

    private static RequestDelegate WriteBody(byte[] body) => context =>
    {
        context.Response.Body.Write(body, 0, body.Length);
        return Task.CompletedTask;
    };

    [Fact]
    public async Task Invoke_LargeBody_DoesNotAllocateASecondFullCopy()
    {
        const int size = 512 * 1024;
        var body = new byte[size];
        Random.Shared.NextBytes(body);
        var middleware = Middleware(WriteBody(body));

        // Warm up JIT and any first-use allocations before measuring.
        await middleware.InvokeAsync(Context(HttpMethods.Get, Stream.Null));

        var context = Context(HttpMethods.Get, Stream.Null);
        var before = GC.GetAllocatedBytesForCurrentThread();
        await middleware.InvokeAsync(context);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // One buffer copy is unavoidable; a second full-size array (the old
        // ToArray) is not.
        Assert.True(
            allocated < size + size / 2,
            $"allocated {allocated} bytes for a {size}-byte body");
    }

    [Fact]
    public async Task Invoke_BodyOverCap_StreamsThroughWithoutETag()
    {
        var body = new byte[8 * 1024];
        var sent = new MemoryStream();
        var middleware = Middleware(
            WriteBody(body),
            new Dictionary<string, string?> { ["Http:ConditionalGetMaxBytes"] = "1024" });
        var context = Context(HttpMethods.Get, sent);

        await middleware.InvokeAsync(context);

        Assert.Equal(body.Length, sent.Length);
        Assert.False(context.Response.Headers.ContainsKey("ETag"));
    }

    [Fact]
    public async Task Invoke_BodyUnderCap_KeepsETag()
    {
        var body = new byte[256];
        var sent = new MemoryStream();
        var middleware = Middleware(
            WriteBody(body),
            new Dictionary<string, string?> { ["Http:ConditionalGetMaxBytes"] = "1024" });
        var context = Context(HttpMethods.Get, sent);

        await middleware.InvokeAsync(context);

        Assert.Equal(body.Length, sent.Length);
        Assert.True(context.Response.Headers.ContainsKey("ETag"));
    }

    [Fact]
    public async Task Invoke_HeadRequest_CarriesValidatorAndWritesNoBody()
    {
        var body = new byte[128];
        var sent = new MemoryStream();
        var middleware = Middleware(WriteBody(body));
        var context = Context(HttpMethods.Head, sent);

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.True(context.Response.Headers.ContainsKey("ETag"));
        Assert.Equal(0, sent.Length);
    }

    // A quoted ETag may contain a comma, so splitting the If-None-Match list
    // on commas alone would cut a legal tag in half.
    [Theory]
    [InlineData("\"a,b\", \"c\"", "\"a,b\"|\"c\"")]
    [InlineData("W/\"x,y\"", "W/\"x,y\"")]
    [InlineData("\"a\",, \"b\"", "\"a\"|\"b\"")]
    [InlineData("*", "*")]
    public void ParseEntityTags_QuotedCommas_StayInsideTheirTag(string header, string expected)
    {
        Assert.Equal(expected.Split('|'), ConditionalGetMiddleware.ParseEntityTags(header));
    }
}
