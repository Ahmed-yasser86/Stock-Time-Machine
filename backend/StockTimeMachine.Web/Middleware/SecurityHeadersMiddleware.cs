namespace StockTimeMachine.Web.Middleware;

// Baseline browser-hardening headers for every response, including error
// responses. This is an API, so the CSP denies everything by default and
// only forbids framing; the SPA's own policy belongs to nginx/ingress.
public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next) => _next = next;

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        // Set before the response starts so the exception middleware's
        // ProblemDetails write still carries them.
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        return _next(context);
    }
}
