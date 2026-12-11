using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine.Web.Middleware;

namespace StockTimeMachine.Tests;

// A client that hung up is not a provider timeout: its request must not be
// reported as a 504 the client never sees. The status is decided from the
// request's own abort token, not from the exception type alone.
public class ExceptionHandlingMiddlewareTests
{
    private static (ExceptionHandlingMiddleware Sut, DefaultHttpContext Context) Build(
        Exception thrown, CancellationToken requestAborted)
    {
        var context = new DefaultHttpContext
        {
            RequestAborted = requestAborted,
        };
        context.Response.Body = new MemoryStream();
        var sut = new ExceptionHandlingMiddleware(
            _ => throw thrown,
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        return (sut, context);
    }

    [Fact]
    public async Task ClientAbort_CanceledRequest_Is499_Not504()
    {
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        var (sut, context) = Build(new TaskCanceledException("client hung up"), aborted.Token);

        await sut.InvokeAsync(context);

        Assert.Equal(499, context.Response.StatusCode);
    }

    [Fact]
    public async Task ProviderTimeout_TaskCanceledWithoutAbort_Stays504()
    {
        var (sut, context) = Build(
            new TaskCanceledException("provider timed out", new TimeoutException()),
            CancellationToken.None);

        await sut.InvokeAsync(context);

        Assert.Equal(504, context.Response.StatusCode);
    }
}
