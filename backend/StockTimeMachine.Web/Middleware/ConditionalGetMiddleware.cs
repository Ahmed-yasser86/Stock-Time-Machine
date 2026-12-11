using System.Security.Cryptography;

namespace StockTimeMachine.Web.Middleware;

// Conditional caching for explicitly immutable GETs. The path set is opt-in
// (Http:ImmutablePaths) so live endpoints like /health never inherit caching
// headers by accident. The body is buffered only for those paths, hashed into
// a strong ETag, and a matching If-None-Match short-circuits to 304.
public sealed class ConditionalGetMiddleware
{
    private static readonly string[] DefaultPaths = { "/", "/api/timemachine/methodology" };

    private readonly RequestDelegate _next;
    private readonly HashSet<string> _paths;

    public ConditionalGetMiddleware(RequestDelegate next, IConfiguration config)
    {
        _next = next;
        var configured = (config["Http:ImmutablePaths"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _paths = new HashSet<string>(
            configured.Length > 0 ? configured : DefaultPaths, StringComparer.OrdinalIgnoreCase);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) ||
            !_paths.Contains(context.Request.Path.Value ?? ""))
        {
            await _next(context);
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        var body = buffer.ToArray();
        if (context.Response.StatusCode == StatusCodes.Status200OK && body.Length > 0)
        {
            var etag = "\"" + Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()[..32] + "\"";
            context.Response.Headers.ETag = etag;
            context.Response.Headers.CacheControl = "public, max-age=3600";
            if (context.Request.Headers.IfNoneMatch.Any(value =>
                    string.Equals(value, etag, StringComparison.Ordinal)))
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                context.Response.ContentLength = null;
                return;
            }
        }

        await originalBody.WriteAsync(body, context.RequestAborted);
    }
}
