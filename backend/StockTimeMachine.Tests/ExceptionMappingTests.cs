using System.Net;
using Xunit;
using StockTimeMachine;
using StockTimeMachine.Web.Middleware;

namespace StockTimeMachine.Tests;

// ARCH-011: one exception vocabulary with an explicit HTTP mapping.
public class ExceptionMappingTests
{
    [Fact]
    public void Validation_MapsToBadRequest_WithItsMessage()
    {
        var (status, detail) = ExceptionHandlingMiddleware.MapException(new ValidationException("bad input"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("bad input", detail);
    }

    [Fact]
    public void ExternalProvider_MapsToServiceUnavailable_WithFriendlyCopy()
    {
        var (status, detail) = ExceptionHandlingMiddleware.MapException(
            new ExternalProviderException("upstream exploded"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.DoesNotContain("exploded", detail);
    }

    [Fact]
    public void Unknown_MapsToInternalServerError()
    {
        var (status, _) = ExceptionHandlingMiddleware.MapException(new InvalidOperationException("oops"));

        Assert.Equal(HttpStatusCode.InternalServerError, status);
    }
}
