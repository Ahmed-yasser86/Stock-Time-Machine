using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Recorded-payload tests for the Twelve Data source: no live quota is spent.
public class TwelveDataProviderTests
{
    private static IConfiguration Config(bool withKey = true) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TwelveData:ApiKey"] = withKey ? "test" : "",
            ["TwelveData:BaseUrl"] = "https://api.twelvedata.com",
        }).Build();

    private static TwelveDataProvider Provider(HttpMessageHandler handler, bool withKey = true) =>
        new(new HttpClient(handler), NullLogger<TwelveDataProvider>.Instance, Config(withKey));

    private const string DailySeries = """
        {
          "meta": {"symbol": "MSFT", "interval": "1day", "exchange_timezone": "America/New_York", "exchange": "NASDAQ", "type": "Common Stock"},
          "values": [
            {"datetime": "2026-06-12", "open": "391.42", "high": "391.74", "low": "382.27", "close": "390.74", "volume": "34865800"},
            {"datetime": "2026-06-11", "open": "395.21", "high": "396.85", "low": "384.00", "close": "390.34", "volume": "47224100"},
            {"datetime": "2026-06-15", "open": "1", "high": "1", "low": "1", "close": "1", "volume": "1"},
            {"datetime": "2026-06-10", "open": "bad", "high": "405.04", "low": "397.16", "close": "397.36", "volume": "32576000"}
          ],
          "status": "ok"
        }
        """;

    [Fact]
    public async Task ParsesFiltersSortsAndCaps()
    {
        var sut = Provider(new StubHttpMessageHandler(DailySeries));

        var result = await sut.GetDailyPrices("msft", new DateOnly(2026, 6, 12), 365);

        // Future row excluded, malformed row skipped, newest first.
        Assert.Equal(2, result.Count);
        Assert.Equal(new DateOnly(2026, 6, 12), result[0].Date);
        Assert.Equal(390.74m, result[0].Close);
        Assert.Equal(34865800L, result[0].Volume);
        Assert.Equal("MSFT", result[0].CompanySymbol);
        Assert.Equal(new DateOnly(2026, 6, 11), result[1].Date);
    }

    [Fact]
    public async Task CapsAtRequestedDays()
    {
        var sut = Provider(new StubHttpMessageHandler(DailySeries));

        var result = await sut.GetDailyPrices("MSFT", new DateOnly(2026, 6, 12), 1);

        Assert.Single(result);
    }

    [Fact]
    public async Task SendsBoundedRawAdjustedRequest()
    {
        string? query = null;
        var handler = new RoutedHttpMessageHandler()
            .When(r => { query = r.RequestUri!.Query; return true; }, DailySeries);

        await Provider(handler).GetDailyPrices("MSFT", new DateOnly(2026, 6, 12), 130);

        Assert.NotNull(query);
        Assert.Contains("symbol=MSFT", query);
        Assert.Contains("interval=1day", query);
        Assert.Contains("adjust=none", query);
        Assert.Contains("outputsize=130", query);
        Assert.Contains("end_date=2026-06-12", query);
    }

    [Fact]
    public async Task Http429_ThrowsRateLimit()
    {
        var sut = Provider(new StubHttpMessageHandler("{}", HttpStatusCode.TooManyRequests));

        await Assert.ThrowsAsync<RateLimitExceededException>(
            () => sut.GetDailyPrices("MSFT", new DateOnly(2026, 6, 12), 30));
    }

    [Fact]
    public async Task ApiError429_ThrowsRateLimit()
    {
        var sut = Provider(new StubHttpMessageHandler(
            """{"code": 429, "message": "You have run out of API credits", "status": "error"}"""));

        await Assert.ThrowsAsync<RateLimitExceededException>(
            () => sut.GetDailyPrices("MSFT", new DateOnly(2026, 6, 12), 30));
    }

    [Fact]
    public async Task ApiErrorOther_ReturnsEmpty()
    {
        var sut = Provider(new StubHttpMessageHandler(
            """{"code": 401, "message": "Invalid API key", "status": "error"}"""));

        Assert.Empty(await sut.GetDailyPrices("MSFT", new DateOnly(2026, 6, 12), 30));
    }

    [Fact]
    public async Task MissingKey_ReturnsEmptyWithoutHttp()
    {
        var handler = new RoutedHttpMessageHandler();
        var sut = Provider(handler, withKey: false);

        var result = await sut.GetDailyPrices("MSFT", new DateOnly(2026, 6, 12), 30);

        Assert.Empty(result);
        Assert.Equal(0, handler.Calls);
    }

    private sealed class FakePriceProvider : IPriceProvider
    {
        public IReadOnlyList<PricePoint> Rows { get; init; } = Array.Empty<PricePoint>();
        public Exception? Failure { get; init; }
        public int Calls { get; private set; }

        public Task<IReadOnlyList<PricePoint>> GetDailyPrices(
            string symbol, DateOnly? asOfDate = null, int days = 365, CancellationToken ct = default)
        {
            Calls++;
            return Failure is not null
                ? Task.FromException<IReadOnlyList<PricePoint>>(Failure)
                : Task.FromResult(Rows);
        }
    }

    private static readonly PricePoint Row = new()
    {
        CompanySymbol = "MSFT", Date = new DateOnly(2026, 6, 12), Close = 390.74m,
    };

    [Fact]
    public async Task Fallback_PrimaryHasRows_DoesNotCallFallback()
    {
        var primary = new FakePriceProvider { Rows = new[] { Row } };
        var fallback = new FakePriceProvider { Rows = new[] { Row } };
        var sut = new FallbackPriceProvider(primary, fallback, NullLogger<FallbackPriceProvider>.Instance);

        var result = await sut.GetDailyPrices("MSFT");

        Assert.Single(result);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public async Task Fallback_PrimaryEmpty_UsesFallback()
    {
        var primary = new FakePriceProvider();
        var fallback = new FakePriceProvider { Rows = new[] { Row } };
        var sut = new FallbackPriceProvider(primary, fallback, NullLogger<FallbackPriceProvider>.Instance);

        var result = await sut.GetDailyPrices("MSFT");

        Assert.Single(result);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task Fallback_PrimaryFails_UsesFallback()
    {
        var primary = new FakePriceProvider { Failure = new HttpRequestException("down") };
        var fallback = new FakePriceProvider { Rows = new[] { Row } };
        var sut = new FallbackPriceProvider(primary, fallback, NullLogger<FallbackPriceProvider>.Instance);

        var result = await sut.GetDailyPrices("MSFT");

        Assert.Single(result);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task Fallback_Cancellation_PropagatesWithoutFallback()
    {
        var primary = new FakePriceProvider { Failure = new OperationCanceledException() };
        var fallback = new FakePriceProvider { Rows = new[] { Row } };
        var sut = new FallbackPriceProvider(primary, fallback, NullLogger<FallbackPriceProvider>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.GetDailyPrices("MSFT"));
        Assert.Equal(0, fallback.Calls);
    }
}
