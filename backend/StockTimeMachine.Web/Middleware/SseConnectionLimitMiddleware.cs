using StockTimeMachine.Web.Hosting;

namespace StockTimeMachine.Web.Middleware;

// Admission control for the streaming endpoints: a GET whose path contains a
// "stream" segment is a long-lived SSE response. It takes a slot from the
// shared gate for its whole lifetime, queues briefly when saturated, and gets
// an explicit 429 (with Retry-After) rather than silently exhausting the
// process. Capacity and wait are configuration, not product defaults:
// Sse:MaxConnections and Sse:QueueTimeoutSeconds.
public sealed class SseConnectionLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SseConnectionGate _gate;
    private readonly TimeSpan _queueTimeout;
    private readonly ILogger<SseConnectionLimitMiddleware> _logger;

    public SseConnectionLimitMiddleware(
        RequestDelegate next, SseConnectionGate gate, IConfiguration config,
        ILogger<SseConnectionLimitMiddleware> logger)
    {
        _next = next;
        _gate = gate;
        _logger = logger;
        var seconds = double.TryParse(config["Sse:QueueTimeoutSeconds"],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed >= 0
            ? parsed : 5;
        _queueTimeout = TimeSpan.FromSeconds(seconds);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsStreamRequest(context.Request))
        {
            await _next(context);
            return;
        }

        var lease = await _gate.TryAcquireAsync(_queueTimeout, context.RequestAborted);
        if (lease is null)
        {
            _logger.LogWarning("Rejecting stream {Path}: all {Capacity} SSE slots are busy",
                context.Request.Path, _gate.Capacity);
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "5";
            await context.Response.WriteAsJsonAsync(
                new { detail = "Too many live streams. Wait a moment and reconnect." },
                context.RequestAborted);
            return;
        }

        using (lease)
            await _next(context);
    }

    private static bool IsStreamRequest(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) &&
        request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Contains("stream", StringComparer.OrdinalIgnoreCase) == true;
}
