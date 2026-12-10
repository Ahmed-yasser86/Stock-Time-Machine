using System.Net;
using System.Text;
using Xunit;

namespace StockTimeMachine.Tests;

// The API accepts only small JSON DTOs, so an oversized body is rejected at
// the edge instead of being buffered and deserialized.
public class ApiRequestSizeTests : IClassFixture<ApiContractTests.Factory>
{
    private readonly ApiContractTests.Factory _factory;

    public ApiRequestSizeTests(ApiContractTests.Factory factory) => _factory = factory;

    [Fact]
    public async Task OversizedBody_IsRejectedWith413()
    {
        var client = _factory.CreateClient();
        var oversized = new string('x', 2 * 1024 * 1024);
        var content = new StringContent(
            "{\"symbol\":\"" + oversized + "\",\"entryDate\":\"2020-01-15\",\"amount\":1000}",
            Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/api/timemachine/simulation", content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }
}
