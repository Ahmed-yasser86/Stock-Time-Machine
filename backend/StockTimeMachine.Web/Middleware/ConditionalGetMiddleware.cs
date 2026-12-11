using System.Security.Cryptography;

namespace StockTimeMachine.Web.Middleware;

// Conditional caching for explicitly immutable GETs. The path set is opt-in
// (Http:ImmutablePaths) so live endpoints like /health never inherit caching
// headers by accident. It runs OUTSIDE response compression, so the buffered
// body is the representation actually sent and the ETag matches it.
public sealed class ConditionalGetMiddleware
{
    private static readonly string[] DefaultPaths = { "/", "/api/timemachine/methodology" };
    private const string VaryValue = "Authorization, Cookie, Accept-Encoding";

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
            // A credentialed request may produce user-specific content: never
            // let a shared cache store it. Anonymous requests may be shared.
            var hasCredentials =
                context.Request.Headers.ContainsKey("Authorization") ||
                context.Request.Headers.ContainsKey("Cookie");
            context.Response.Headers.ETag = etag;
            context.Response.Headers.CacheControl = hasCredentials
                ? "private, max-age=3600"
                : "public, max-age=3600";
            context.Response.Headers.Vary = VaryValue;
            if (MatchesIfNoneMatch(context.Request, etag))
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                context.Response.ContentLength = null;
                context.Response.Headers.Remove("Content-Encoding");
                return;
            }
        }

        await originalBody.WriteAsync(body, context.RequestAborted);
    }

    // RFC 9110 13.1.2: If-None-Match is a list, `*` matches any current
    // representation, and comparison is weak (the W/ prefix is ignored).
    private static bool MatchesIfNoneMatch(HttpRequest request, string etag)
    {
        foreach (var header in request.Headers.IfNoneMatch)
        {
            if (string.IsNullOrWhiteSpace(header))
                continue;
            foreach (var candidate in header.Split(','))
            {
                var value = candidate.Trim();
                if (value == "*")
                    return true;
                if (string.Equals(OpaqueTag(value), OpaqueTag(etag), StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    private static string OpaqueTag(string tag)
    {
        var trimmed = tag.Trim();
        return trimmed.StartsWith("W/", StringComparison.OrdinalIgnoreCase)
            ? trimmed[2..].Trim()
            : trimmed;
    }
}
