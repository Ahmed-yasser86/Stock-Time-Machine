using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;

namespace StockTimeMachine.Web.Middleware;

// Request-level observability: one correlation id per request (echoed when the
// caller supplied a sane token), an Activity for tracing, and request count /
// duration metrics. Exporters (OTLP, Prometheus) are deployment wiring; the
// instrumentation itself lives here so every environment measures the same
// names. Tags use the route template, never the raw path: raw paths carry
// symbols, dates and job ids and would make metric cardinality unbounded.
public sealed partial class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";
    public const string SourceName = "StockTimeMachine.Api";

    private static readonly ActivitySource Activity = new(SourceName);
    private static readonly Meter Meter = new(SourceName);
    private static readonly Counter<long> RequestCount = Meter.CreateCounter<long>("http.server.requests");
    private static readonly Histogram<double> RequestDuration =
        Meter.CreateHistogram<double>("http.server.request.duration", unit: "ms");

    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var supplied = context.Request.Headers[HeaderName].ToString();
        var correlationId = IsValid(supplied) ? supplied : Guid.NewGuid().ToString("N");
        context.TraceIdentifier = correlationId;
        // Set before the pipeline runs so even an error response carries it.
        context.Response.Headers[HeaderName] = correlationId;

        using var activity = Activity.StartActivity("http.request", ActivityKind.Server);
        activity?.SetTag("http.request.method", context.Request.Method);
        activity?.SetTag("correlation.id", correlationId);

        var started = Stopwatch.GetTimestamp();
        try
        {
            await _next(context);
        }
        finally
        {
            // Routing runs inside the pipeline, so the endpoint (and its
            // template) is only known here, after the request completed.
            var path = RouteTemplate(context);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var tags = new TagList
            {
                { "http.request.method", context.Request.Method },
                { "url.path", path },
                { "http.response.status_code", context.Response.StatusCode },
            };
            RequestCount.Add(1, tags);
            RequestDuration.Record(elapsedMs, tags);
            activity?.SetTag("url.path", path);
            activity?.SetTag("http.response.status_code", context.Response.StatusCode);
        }
    }

    // Low-cardinality label: the matched route template ("api/.../stream/{jobId}"),
    // or the raw path only when nothing matched (404s, static paths).
    private static string RouteTemplate(HttpContext context) =>
        (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText
        ?? context.Request.Path.Value
        ?? "";

    // Header injection: only a short, opaque token is echoed; anything else is
    // replaced rather than reflected into logs and responses.
    private static bool IsValid(string value) =>
        value.Length is > 0 and <= 64 && CorrelationIdPattern().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex CorrelationIdPattern();
}
