using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The orchestration layer joins the frozen case reaction with stored stock
// closes and cached benchmark series, then hands everything to the pure
// analyzer. Missing inputs must degrade to a labeled number, never throw.
public class AftermathServiceTests
{
    private static DateOnly Day(int offset) => new DateOnly(2026, 1, 1).AddDays(offset);

    private static List<DateOnly> Weekdays(int count, int startOffset = 0)
    {
        var days = new List<DateOnly>();
        var d = Day(startOffset);
        while (days.Count < count)
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                days.Add(d);
            d = d.AddDays(1);
        }
        return days;
    }

    private static StockTimeMachineDbContext NewDb() => new(
        new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static AftermathService NewService(StockTimeMachineDbContext db, IBenchmarkPriceService benchmarks) =>
        new(new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance),
            benchmarks, NullLogger<AftermathService>.Instance);

    private sealed class FakeBenchmarks : IBenchmarkPriceService
    {
        public Dictionary<string, IReadOnlyDictionary<DateOnly, decimal>> Series { get; } = new();
        public Task<IReadOnlyDictionary<DateOnly, decimal>> GetSeriesAsync(
            string benchmarkSymbol, DateOnly from, DateOnly to, CancellationToken ct = default) =>
            Task.FromResult(Series.TryGetValue(benchmarkSymbol, out var s)
                ? s
                : (IReadOnlyDictionary<DateOnly, decimal>)new Dictionary<DateOnly, decimal>());
    }

    private static Dictionary<DateOnly, decimal> FlatThenMove(
        IReadOnlyList<DateOnly> pre, IReadOnlyList<DateOnly> post, decimal step)
    {
        var series = pre.ToDictionary(d => d, _ => 100m);
        for (var i = 0; i < post.Count; i++)
            series[post[i]] = 100m + step * (i + 1);
        return series;
    }

    private static void SeedStock(StockTimeMachineDbContext db, string symbol,
        IReadOnlyList<DateOnly> pre, IReadOnlyList<DateOnly> post)
    {
        var rows = pre.Select(d => new PricePoint { CompanySymbol = symbol, Date = d, Close = 100m }).ToList();
        rows.AddRange(post.Select((d, i) => new PricePoint
        {
            CompanySymbol = symbol, Date = d, Close = 102m + i * 2,
        }));
        db.PricePoints.AddRange(rows);
        db.SaveChanges();
    }

    private static AftermathCaseInput Input(DateOnly peak, IReadOnlyList<DateOnly> post) => new(
        "TEST:" + peak.ToString("yyyy-MM-dd"), "TEST", peak, "Technology",
        post.Select((d, i) => new HypeCaseReaction { Date = d, Close = 102m + i * 2 }).ToList());

    [Fact]
    public async Task AnalyzeAsync_JoinsStockAndBenchmarkSeries()
    {
        using var db = NewDb();
        var pre = Weekdays(40);
        var post = Weekdays(5, startOffset: 60);
        var peak = pre[^1];
        SeedStock(db, "TEST", pre, post);
        var benchmarks = new FakeBenchmarks();
        benchmarks.Series["SPY"] = FlatThenMove(pre, post, step: 1m);
        benchmarks.Series["XLK"] = FlatThenMove(pre, post, step: 2m);
        var service = NewService(db, benchmarks);

        var result = await service.AnalyzeAsync(new AftermathRequest(new[] { Input(peak, post) }));

        Assert.Equal(1, result.CasesAtHorizon);
        Assert.Equal(10m, result.MedianHorizonMovePct);
        Assert.Equal(5m, result.MedianMarketAdjustedPct);
        Assert.Equal(0m, result.MedianSectorAdjustedPct);
        Assert.Equal("market-adjusted", result.AdjustmentStatus);
        Assert.Contains("XLK", result.SectorBenchmarkSymbols);
    }

    [Fact]
    public async Task AnalyzeAsync_BenchmarkUnavailable_DegradesToUnadjusted()
    {
        using var db = NewDb();
        var pre = Weekdays(40);
        var post = Weekdays(5, startOffset: 60);
        var peak = pre[^1];
        SeedStock(db, "TEST", pre, post);
        var service = NewService(db, new FakeBenchmarks());

        var result = await service.AnalyzeAsync(new AftermathRequest(new[] { Input(peak, post) }));

        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.Equal(10m, result.MedianHorizonMovePct);
        Assert.Contains("benchmark", result.Limitation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnalyzeAsync_NoStockHistory_LabelsCaseIncomplete()
    {
        using var db = NewDb();
        var post = Weekdays(5, startOffset: 60);
        var peak = Weekdays(1)[0];
        var service = NewService(db, new FakeBenchmarks());

        var result = await service.AnalyzeAsync(new AftermathRequest(new[] { Input(peak, post) }));

        Assert.Equal(0, result.CasesAtHorizon);
        Assert.Equal(1, result.CasesIncompleteHorizon);
        Assert.Equal("unadjusted", result.AdjustmentStatus);
    }

    [Fact]
    public async Task AnalyzeAsync_EmptyCases_ReturnsEmpty()
    {
        using var db = NewDb();
        var result = await NewService(db, new FakeBenchmarks())
            .AnalyzeAsync(new AftermathRequest(Array.Empty<AftermathCaseInput>()));

        Assert.Equal(0, result.CasesConsidered);
        Assert.Equal("unadjusted", result.AdjustmentStatus);
    }
}
