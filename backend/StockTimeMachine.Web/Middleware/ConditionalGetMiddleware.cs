using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace StockTimeMachine.Web.Middleware;

// Conditional caching for explicitly immutable GET/HEADs. The path set is
// opt-in (Http:ImmutablePaths) so live endpoints like /health never inherit
// caching headers by accident. It runs OUTSIDE response compression, so the
// buffered body is the representation actually sent and the ETag matches it.
//
// Buffering is bounded (Http:ConditionalGetMaxBytes): a response larger than
// the cap is passed through untouched instead of being held in memory twice.
public sealed class ConditionalGetMiddleware
{
    private static readonly string[] DefaultPaths = { "/", "/api/timemachine/methodology" };
    private const string VaryValue = "Authorization, Cookie, Accept-Encoding";
    private const long DefaultMaxBufferBytes = 1024 * 1024;

    private readonly RequestDelegate _next;
    private readonly HashSet<string> _paths;
    private readonly AuthorizationOptions _authorization;
    private readonly long _maxBufferBytes;

    public ConditionalGetMiddleware(RequestDelegate next, IConfiguration config, IOptions<AuthorizationOptions> authorization)
    {
        _next = next;
        _authorization = authorization.Value;
        var configured = (config["Http:ImmutablePaths"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _paths = new HashSet<string>(
            configured.Length > 0 ? configured : DefaultPaths, StringComparer.OrdinalIgnoreCase);
        _maxBufferBytes = config.GetValue("Http:ConditionalGetMaxBytes", DefaultMaxBufferBytes);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) ||
            !_paths.Contains(context.Request.Path.Value ?? ""))
        {
            await _next(context);
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new CappedBufferStream(originalBody, _maxBufferBytes);
        context.Response.Body = buffer;
        try
        {
            await _next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        // Over the cap: bytes already went through as they arrived, so the
        // response is committed and no validator can be attached.
        if (buffer.Overflowed || context.Response.StatusCode != StatusCodes.Status200OK || buffer.Length == 0)
        {
            if (!buffer.Overflowed)
                await originalBody.WriteAsync(buffer.BufferedSegment, context.RequestAborted);
            return;
        }

        var body = buffer.BufferedSegment;
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(body.Span)).ToLowerInvariant()[..32] + "\"";
        // Shared caching requires an anonymous endpoint AND no credentials:
        // a credentialed request may produce user-specific content, and an
        // endpoint that requires authentication must never be shared even
        // when the request happens to carry no headers.
        var hasCredentials =
            context.Request.Headers.ContainsKey("Authorization") ||
            context.Request.Headers.ContainsKey("Cookie");
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = AllowsAnonymous(context) && !hasCredentials
            ? "public, max-age=3600"
            : "private, max-age=3600";
        context.Response.Headers.Vary = VaryValue;
        if (MatchesIfNoneMatch(context.Request, etag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            context.Response.ContentLength = null;
            context.Response.Headers.Remove("Content-Encoding");
            return;
        }

        // HEAD gets the same headers and status as GET but never a body; the
        // length of the representation GET would have sent is still reported.
        if (HttpMethods.IsHead(context.Request.Method))
        {
            context.Response.ContentLength = body.Length;
            return;
        }

        await originalBody.WriteAsync(body, context.RequestAborted);
    }

    // An endpoint is anonymous only when nothing requires authentication for
    // it: explicit AllowAnonymous wins, explicit Authorize metadata blocks, and
    // otherwise the host's fallback policy decides. No endpoint means routing
    // did not run: fail closed.
    private bool AllowsAnonymous(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint is null)
            return false;
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            return true;
        if (endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null)
            return false;
        return _authorization.FallbackPolicy is null;
    }

    // RFC 9110 13.1.2: If-None-Match is a comma-separated list where quoted
    // tags may themselves contain commas, `*` matches any current
    // representation, and comparison is weak (the W/ prefix is ignored).
    //
    // If-Modified-Since is deliberately not handled: these documents are
    // immutable per deployment and no Last-Modified is emitted, so a client's
    // date has nothing honest to compare against. ETag revalidation covers
    // the same need without inventing a timestamp.
    private static bool MatchesIfNoneMatch(HttpRequest request, string etag)
    {
        foreach (var header in request.Headers.IfNoneMatch)
        {
            if (string.IsNullOrWhiteSpace(header))
                continue;
            foreach (var candidate in ParseEntityTags(header))
            {
                if (candidate == "*")
                    return true;
                if (string.Equals(OpaqueTag(candidate), OpaqueTag(etag), StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    internal static IEnumerable<string> ParseEntityTags(string header)
    {
        var index = 0;
        while (index < header.Length)
        {
            while (index < header.Length && (header[index] == ',' || char.IsWhiteSpace(header[index])))
                index++;
            if (index >= header.Length)
                yield break;

            var start = index;
            if (header[index] == '*')
            {
                yield return "*";
                index++;
                continue;
            }
            if (header[index] == 'W' && index + 1 < header.Length && header[index + 1] == '/')
                index += 2;
            if (index >= header.Length || header[index] != '"')
            {
                // Malformed tag: skip to the next separator so one bad value
                // cannot poison the rest of the list.
                while (index < header.Length && header[index] != ',')
                    index++;
                continue;
            }
            index++;
            while (index < header.Length)
            {
                if (header[index] == '\\' && index + 1 < header.Length)
                {
                    index += 2;
                    continue;
                }
                if (header[index] == '"')
                {
                    index++;
                    break;
                }
                index++;
            }
            yield return header[start..index];
        }
    }

    private static string OpaqueTag(string tag)
    {
        var trimmed = tag.Trim();
        return trimmed.StartsWith("W/", StringComparison.OrdinalIgnoreCase)
            ? trimmed[2..].Trim()
            : trimmed;
    }

    // Buffers up to the cap, then forwards everything as it arrives. Once it
    // overflows the response is committed and the caller must not touch it.
    private sealed class CappedBufferStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _cap;
        private readonly MemoryStream _buffer = new();

        public CappedBufferStream(Stream inner, long cap)
        {
            _inner = inner;
            _cap = cap;
        }

        public bool Overflowed { get; private set; }
        public override long Length => _buffer.Length;
        public ReadOnlyMemory<byte> BufferedSegment =>
            new(_buffer.GetBuffer(), 0, checked((int)_buffer.Length));

        public override bool CanWrite => true;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override long Position { get => _buffer.Position; set => throw new NotSupportedException(); }

        private bool TryBuffer(ReadOnlySpan<byte> data)
        {
            if (!Overflowed && _buffer.Length + data.Length <= _cap)
            {
                _buffer.Write(data);
                return true;
            }
            if (!Overflowed)
            {
                Overflowed = true;
                _buffer.Position = 0;
                _buffer.CopyTo(_inner);
                _buffer.SetLength(0);
            }
            return false;
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!TryBuffer(buffer))
                _inner.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            if (!TryBuffer(buffer.Span))
                await _inner.WriteAsync(buffer, ct);
        }

        public override void Flush()
        {
            if (Overflowed)
                _inner.Flush();
        }

        public override Task FlushAsync(CancellationToken ct) =>
            Overflowed ? _inner.FlushAsync(ct) : Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _buffer.Dispose();
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            _buffer.Dispose();
            return base.DisposeAsync();
        }
    }
}
