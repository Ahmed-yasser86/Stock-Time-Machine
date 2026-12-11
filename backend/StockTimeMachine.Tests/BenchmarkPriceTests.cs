using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Benchmark closes are cached provider data: the aftermath path must reuse a
// stored trading day instead of re-spending provider quota, and a failed fetch
// must degrade to whatever is cached (never invent a price).
public class BenchmarkPriceStoreTests
{
    private static StockTimeMachineDbContext NewDb() => new(
        new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task StoreAsync_UpsertsSameSymbolAndDate()
    {
        using var db = NewDb();
        var store = new BenchmarkPriceStore(db);
        await store.StoreAsync(new[]
        {
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 5), Close = 500m },
        });
        await store.StoreAsync(new[]
        {
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 5), Close = 501m },
        });

        var rows = await store.GetRangeAsync("SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));
        var row = Assert.Single(rows);
        Assert.Equal(501m, row.Close);
    }

    [Fact]
    public async Task GetRangeAsync_FiltersSymbolAndRange_OrderedAscending()
    {
        using var db = NewDb();
        var store = new BenchmarkPriceStore(db);
        await store.StoreAsync(new[]
        {
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 7), Close = 3m },
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 5), Close = 1m },
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 20), Close = 9m },
            new BenchmarkPrice { BenchmarkSymbol = "XLK", Date = new DateOnly(2026, 1, 6), Close = 2m },
        });

        var rows = await store.GetRangeAsync("SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));

        Assert.Equal(2, rows.Count);
        Assert.Equal(new DateOnly(2026, 1, 5), rows[0].Date);
        Assert.Equal(new DateOnly(2026, 1, 7), rows[1].Date);
    }
}

// The service owns fetch-or-cache: a covered cache serves without a provider
// call; a miss fetches through the existing price chain and stores what came
// back, filtered to the requested dates (no forward-fill).
public class BenchmarkPriceServiceTests
{
    private sealed class FakeStore : IBenchmarkPriceStore
    {
        public List<BenchmarkPrice> Rows { get; } = new();
        public Task<IReadOnlyList<BenchmarkPrice>> GetRangeAsync(
            string benchmarkSymbol, DateOnly from, DateOnly to, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BenchmarkPrice>>(Rows
                .Where(r => r.BenchmarkSymbol == benchmarkSymbol && r.Date >= from && r.Date <= to)
                .OrderBy(r => r.Date).ToList());

        public Task StoreAsync(IEnumerable<BenchmarkPrice> prices, CancellationToken ct = default)
        {
            foreach (var p in prices)
            {
                Rows.RemoveAll(r => r.BenchmarkSymbol == p.BenchmarkSymbol && r.Date == p.Date);
                Rows.Add(p);
            }
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProvider : IPriceProvider
    {
        public int Calls { get; private set; }
        public IReadOnlyList<PricePoint> Rows { get; init; } = Array.Empty<PricePoint>();
        public Exception? Fail { get; init; }
        public Task<IReadOnlyList<PricePoint>> GetDailyPrices(
            string symbol, DateOnly? asOfDate = null, int days = 365, CancellationToken ct = default)
        {
            Calls++;
            if (Fail is not null)
                throw Fail;
            return Task.FromResult(Rows);
        }
    }

    private static BenchmarkPriceService NewService(IBenchmarkPriceStore store, IPriceProvider provider) =>
        new(store, provider, NullLogger<BenchmarkPriceService>.Instance);

    private static PricePoint P(int day, decimal close) => new()
    {
        Date = new DateOnly(2026, 1, day), Close = close, CompanySymbol = "SPY",
    };

    [Fact]
    public async Task GetSeriesAsync_CoveredCache_DoesNotCallProvider()
    {
        var store = new FakeStore();
        await store.StoreAsync(new[]
        {
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 2), Close = 100m },
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 9), Close = 105m },
        });
        var provider = new FakeProvider();

        var series = await NewService(store, provider).GetSeriesAsync(
            "SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));

        Assert.Equal(0, provider.Calls);
        Assert.Equal(2, series.Count);
    }

    [Fact]
    public async Task GetSeriesAsync_CacheMiss_FetchesFiltersAndCaches()
    {
        var store = new FakeStore();
        var provider = new FakeProvider
        {
            Rows = new[] { P(3, 101m), P(5, 102m), P(20, 999m) },
        };
        var service = NewService(store, provider);

        var first = await service.GetSeriesAsync("SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));
        var second = await service.GetSeriesAsync("SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));

        Assert.Equal(2, first.Count);
        Assert.DoesNotContain(new DateOnly(2026, 1, 20), first.Keys);
        Assert.Equal(2, store.Rows.Count);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(2, second.Count);
    }

    [Fact]
    public async Task GetSeriesAsync_ProviderFails_ReturnsCachedRows()
    {
        var store = new FakeStore();
        await store.StoreAsync(new[]
        {
            new BenchmarkPrice { BenchmarkSymbol = "SPY", Date = new DateOnly(2026, 1, 5), Close = 100m },
        });
        var provider = new FakeProvider { Fail = new ExternalProviderException("down") };

        var series = await NewService(store, provider).GetSeriesAsync(
            "SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));

        Assert.Single(series);
        Assert.Equal(100m, series[new DateOnly(2026, 1, 5)]);
    }

    [Fact]
    public async Task GetSeriesAsync_ProviderEmpty_ReturnsCachedRows()
    {
        var store = new FakeStore();
        var provider = new FakeProvider { Rows = Array.Empty<PricePoint>() };

        var series = await NewService(store, provider).GetSeriesAsync(
            "SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));

        Assert.Empty(series);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task GetSeriesAsync_ProviderGaps_AreNotForwardFilled()
    {
        var store = new FakeStore();
        var provider = new FakeProvider { Rows = new[] { P(2, 100m), P(6, 103m) } };

        var series = await NewService(store, provider).GetSeriesAsync(
            "SPY", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10));

        Assert.Equal(new[] { new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 6) }, series.Keys.OrderBy(k => k));
    }
}
