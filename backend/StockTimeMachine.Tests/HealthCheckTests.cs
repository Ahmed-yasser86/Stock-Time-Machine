using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using StockTimeMachine.Web.Health;

namespace StockTimeMachine.Tests;

// Liveness must never depend on downstream state; readiness must reflect it.
public class HealthCheckTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public HealthCheckTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task Liveness_ReturnsOk()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_WithReachableDatabase_ReturnsOk()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Readiness_WithUnreachableDatabase_Returns503()
    {
        var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseHealthProbe>();
                services.AddSingleton<IDatabaseHealthProbe>(new UnreachableDatabaseProbe());
            }));
        var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    private sealed class UnreachableDatabaseProbe : IDatabaseHealthProbe
    {
        public Task<bool> CanConnectAsync(CancellationToken ct = default) => Task.FromResult(false);
    }
}
