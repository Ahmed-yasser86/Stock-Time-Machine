using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using StockTimeMachine.Web.Middleware;
using Xunit;

namespace StockTimeMachine.Tests;

// Cache policy follows endpoint authorization metadata, not header sniffing:
// a response from an endpoint that requires authentication is never marked
// shared-cacheable, even when the request carries no Authorization/Cookie.
public class ConditionalGetPolicyTests
{
    private static ConditionalGetMiddleware Sut(RequestDelegate next, AuthorizationOptions? authorization = null) =>
        new(next, new ConfigurationBuilder().Build(), Options.Create(authorization ?? new AuthorizationOptions()));

    private static RequestDelegate Ok(string body) => async context =>
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body));
    };

    private static Endpoint EndpointWith(params object[] metadata) =>
        new(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test-endpoint");

    private static DefaultHttpContext Context(Endpoint? endpoint = null, string? cookie = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/";
        context.Response.Body = new MemoryStream();
        if (endpoint is not null)
            context.SetEndpoint(endpoint);
        if (cookie is not null)
            context.Request.Headers.Cookie = cookie;
        return context;
    }

    [Fact]
    public async Task AuthenticatedEndpoint_WithoutCredentials_IsPrivate()
    {
        var context = Context(EndpointWith(new AuthorizeAttribute()));

        await Sut(Ok("body")).InvokeAsync(context);

        Assert.Equal("private, max-age=3600", context.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task AnonymousEndpoint_WithoutCredentials_IsPublic()
    {
        var context = Context(EndpointWith(new AllowAnonymousAttribute()));

        await Sut(Ok("body")).InvokeAsync(context);

        Assert.Equal("public, max-age=3600", context.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task AnonymousEndpoint_WithCredentials_IsPrivate()
    {
        var context = Context(EndpointWith(new AllowAnonymousAttribute()), cookie: "session=abc");

        await Sut(Ok("body")).InvokeAsync(context);

        Assert.Equal("private, max-age=3600", context.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task EndpointWithoutMetadata_UnderFallbackPolicy_IsPrivate()
    {
        var fallback = new AuthorizationOptions
        {
            FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build(),
        };
        var context = Context(EndpointWith());

        await Sut(Ok("body"), fallback).InvokeAsync(context);

        Assert.Equal("private, max-age=3600", context.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task EndpointWithoutMetadata_WithoutFallbackPolicy_IsPublic()
    {
        var context = Context(EndpointWith());

        await Sut(Ok("body")).InvokeAsync(context);

        Assert.Equal("public, max-age=3600", context.Response.Headers.CacheControl);
    }
}
