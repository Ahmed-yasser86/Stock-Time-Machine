using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Fetch-or-cache over the existing price-provider chain. The cache is
// authoritative once it covers the requested range; a miss asks the chain for
// the range end and stores only the rows that actually fall inside it. A
// provider failure is logged and answered with the cached rows (possibly
// none) so aftermath always has an honest, labeled fallback.
public sealed class BenchmarkPriceService : IBenchmarkPriceService
{
    // Trading days are weekdays; a week of slack on each edge decides whether
    // the cache covers a range without a provider round-trip.
    private const int CoverageSlackDays = 7;

    private readonly IBenchmarkPriceStore _store;
    private readonly IPriceProvider _prices;
    private readonly ILogger<BenchmarkPriceService> _logger;

    public BenchmarkPriceService(
        IBenchmarkPriceStore store, IPriceProvider prices, ILogger<BenchmarkPriceService> logger)
    {
        _store = store;
        _prices = prices;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<DateOnly, decimal>> GetSeriesAsync(
        string benchmarkSymbol, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(benchmarkSymbol) || from > to)
            return new Dictionary<DateOnly, decimal>();
        var symbol = benchmarkSymbol.Trim().ToUpperInvariant();
        var cached = await _store.GetRangeAsync(symbol, from, to, ct);
        if (Covers(cached, from, to))
            return ToSeries(cached);

        try
        {
            // The provider returns the last N rows ending at `to`; a small
            // calendar buffer absorbs weekends and holidays inside the range.
            var days = to.DayNumber - from.DayNumber + 1 + CoverageSlackDays * 2;
            var fetched = await _prices.GetDailyPrices(symbol, to, Math.Max(1, days), ct);
            var inRange = fetched
                .Where(p => p.Date >= from && p.Date <= to)
                .Select(p => new BenchmarkPrice
                {
                    BenchmarkSymbol = symbol,
                    Date = p.Date,
                    Close = p.Close,
                })
                .ToList();
            if (inRange.Count > 0)
                await _store.StoreAsync(inRange, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Benchmark prices unavailable for {Symbol}; using cached rows", symbol);
            return ToSeries(cached);
        }

        return ToSeries(await _store.GetRangeAsync(symbol, from, to, ct));
    }

    private static bool Covers(IReadOnlyList<BenchmarkPrice> rows, DateOnly from, DateOnly to) =>
        rows.Count > 0 &&
        rows[0].Date <= from.AddDays(CoverageSlackDays) &&
        rows[^1].Date >= to.AddDays(-CoverageSlackDays);

    private static IReadOnlyDictionary<DateOnly, decimal> ToSeries(IEnumerable<BenchmarkPrice> rows)
    {
        var series = new Dictionary<DateOnly, decimal>();
        foreach (var row in rows)
            series[row.Date] = row.Close;
        return series;
    }
}
