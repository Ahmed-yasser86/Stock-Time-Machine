namespace StockTimeMachine.Web.Middleware;

// The API only accepts small JSON DTOs. Reject an oversized declared body at
// the edge (413) instead of buffering and deserializing it. Requests without a
// body (GET/SSE) pass through untouched.
public class RequestSizeLimitMiddleware
{
    public const long DefaultMaxBytes = 1 * 1024 * 1024;

    private readonly RequestDelegate _next;
    private readonly long _maxBytes;

    public RequestSizeLimitMiddleware(RequestDelegate next, long maxBytes = DefaultMaxBytes)
    {
        _next = next;
        _maxBytes = maxBytes;
    }

    public Task InvokeAsync(HttpContext context)
    {
        var length = context.Request.ContentLength;
        if (length is > 0 && length > _maxBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return context.Response.WriteAsync("Request body too large.");
        }
        return _next(context);
    }
}
