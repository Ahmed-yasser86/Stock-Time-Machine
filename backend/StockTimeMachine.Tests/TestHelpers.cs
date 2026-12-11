using System.Net;
using Microsoft.EntityFrameworkCore;

namespace StockTimeMachine.Tests;

// Minimal IDbContextFactory for tests: every call builds a fresh context from
// the supplied delegate, so a test can prove a long-lived consumer disposes
// each context instead of holding one for its whole lifetime.
public sealed class DelegateDbContextFactory<T> : IDbContextFactory<T> where T : DbContext
{
    private readonly Func<T> _create;

    public DelegateDbContextFactory(Func<T> create) => _create = create;

    public T CreateDbContext() => _create();

    public Task<T> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(_create());
}

// Canned HTTP handler so provider tests never touch the network.
public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _status;
    private readonly string _body;

    public StubHttpMessageHandler(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _body = body;
        _status = status;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        return Task.FromResult(new HttpResponseMessage(_status)
        {
            Content = new StringContent(_body)
        });
    }
}

// URL-routed canned handler for multi-call provider flows (resolve → fetch).
public sealed class RoutedHttpMessageHandler : HttpMessageHandler
{
    private readonly List<(Func<HttpRequestMessage, bool> Match, HttpStatusCode Status, string Body, Dictionary<string, string>? Headers)> _routes = new();
    public int Calls { get; private set; }

    public RoutedHttpMessageHandler When(Func<HttpRequestMessage, bool> match, string body, HttpStatusCode status = HttpStatusCode.OK, Dictionary<string, string>? headers = null)
    {
        _routes.Add((match, status, body, headers));
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        foreach (var (match, status, body, headers) in _routes)
        {
            if (match(request))
            {
                var resp = new HttpResponseMessage(status) { Content = new StringContent(body) };
                if (headers is not null)
                    foreach (var (k, v) in headers)
                        resp.Headers.TryAddWithoutValidation(k, v);
                return Task.FromResult(resp);
            }
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
    }
}

// A handler that fails the test loudly if the code under test ever attempts a
// real network call. Use it where an HttpClient must be supplied but is not
// expected to be used.
public sealed class ThrowingHttpMessageHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"Unexpected network call to {request.RequestUri}");
}
