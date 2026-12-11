using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine.Web.Hosting;
using StockTimeMachine.Web.Middleware;

namespace StockTimeMachine.Tests;

// Every live SSE connection pins a request, its scope and its response for as
// long as the client stays. The gate bounds that; the middleware admits,
// briefly queues, then rejects explicitly instead of exhausting the process.
public class SseConnectionLimitTests
{
    private static IConfiguration Config(string queueSeconds) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sse:QueueTimeoutSeconds"] = queueSeconds,
        }).Build();

    private static DefaultHttpContext StreamContext(string path = "/api/timemachine/moves/stream")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        return context;
    }

    [Fact]
    public async Task Gate_CapsConcurrentLeases()
    {
        var gate = new SseConnectionGate(1);

        using var first = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(first);
        Assert.Null(await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None));

        first.Dispose();
        using var again = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(again);
        Assert.Equal(1, gate.Active);
    }

    [Fact]
    public async Task Gate_QueuedWaiter_ProceedsWhenSlotFrees()
    {
        var gate = new SseConnectionGate(1);
        var first = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(first);

        var waiter = gate.TryAcquireAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.False(waiter.IsCompleted);
        first!.Dispose();

        using var second = await waiter;
        Assert.NotNull(second);
    }

    [Fact]
    public async Task Gate_DoubleDispose_ReleasesOnlyOnce()
    {
        var gate = new SseConnectionGate(1);
        var lease = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(lease);

        lease!.Dispose();
        lease.Dispose();

        Assert.Equal(0, gate.Active);
        using var again = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task Middleware_Saturated_RejectsWith429AndRetryAfter()
    {
        var gate = new SseConnectionGate(1);
        var held = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        var nextCalled = false;
        var sut = new SseConnectionLimitMiddleware(
            _ => { nextCalled = true; return Task.CompletedTask; },
            gate, Config("0"), NullLogger<SseConnectionLimitMiddleware>.Instance);
        var context = StreamContext();

        await sut.InvokeAsync(context);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.True(context.Response.Headers.ContainsKey("Retry-After"));
        held!.Dispose();
    }

    [Fact]
    public async Task Middleware_NonStreamRequest_PassesThrough()
    {
        var gate = new SseConnectionGate(1);
        var nextCalled = false;
        var sut = new SseConnectionLimitMiddleware(
            _ => { nextCalled = true; return Task.CompletedTask; },
            gate, Config("0"), NullLogger<SseConnectionLimitMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = "/health";

        await sut.InvokeAsync(context);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Middleware_StreamRequest_ReleasesTheSlotWhenTheStreamEnds()
    {
        var gate = new SseConnectionGate(1);
        var sut = new SseConnectionLimitMiddleware(
            _ => Task.CompletedTask, gate, Config("0"), NullLogger<SseConnectionLimitMiddleware>.Instance);

        await sut.InvokeAsync(StreamContext());

        Assert.Equal(0, gate.Active);
        using var again = await gate.TryAcquireAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(again);
    }
}
