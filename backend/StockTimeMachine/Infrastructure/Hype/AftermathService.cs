using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Bounded orchestration for the aftermath figure. Loads each supporting
// symbol's stored closes once over the union of its peaks, resolves the market
// (SPY) and sector ETF series once over the whole request, then delegates to
// the pure analyzer. Reads only: aftermath never writes case facts.
public sealed class AftermathService : IAftermathService
{
    // Trading days needed before a peak for the 120-return estimation window
    // plus its 5-day gap, with calendar slack for weekends and holidays.
    private const int PrePeakCalendarDays = 200;
    private const int PostPeakCalendarDays = 10;

    private readonly IPriceRepository _prices;
    private readonly IBenchmarkPriceService _benchmarks;
    private readonly ILogger<AftermathService> _logger;

    public AftermathService(
        IPriceRepository prices, IBenchmarkPriceService benchmarks, ILogger<AftermathService> logger)
    {
        _prices = prices;
        _benchmarks = benchmarks;
        _logger = logger;
    }

    public async Task<AftermathAnalysis> AnalyzeAsync(AftermathRequest request, CancellationToken ct = default)
    {
        if (request is null || request.Cases.Count == 0)
            return AftermathAnalyzer.Analyze(Array.Empty<AftermathCaseData>());

        var from = request.Cases.Min(c => c.PeakDate).AddDays(-PrePeakCalendarDays);
        var to = request.Cases.Max(c => c.PeakDate).AddDays(PostPeakCalendarDays);

        var stockBySymbol = new Dictionary<string, IReadOnlyList<PricePoint>>(StringComparer.Ordinal);
        foreach (var group in request.Cases.GroupBy(c => c.Symbol, StringComparer.Ordinal))
        {
            try
            {
                stockBySymbol[group.Key] = await _prices.GetPriceRange(group.Key, from, to, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Stock history unavailable for {Symbol}; aftermath degrades", group.Key);
                stockBySymbol[group.Key] = Array.Empty<PricePoint>();
            }
        }

        var benchmarkSymbols = new HashSet<string>(StringComparer.Ordinal) { SectorBenchmarks.Market };
        foreach (var c in request.Cases)
        {
            var etf = SectorBenchmarks.EtfForSector(c.Sector);
            if (etf is not null)
                benchmarkSymbols.Add(etf);
        }
        var benchmarkSeries = new Dictionary<string, IReadOnlyDictionary<DateOnly, decimal>>(StringComparer.Ordinal);
        foreach (var symbol in benchmarkSymbols)
        {
            try
            {
                benchmarkSeries[symbol] = await _benchmarks.GetSeriesAsync(symbol, from, to, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Benchmark series unavailable for {Symbol}; aftermath degrades", symbol);
                benchmarkSeries[symbol] = new Dictionary<DateOnly, decimal>();
            }
        }

        var market = benchmarkSeries[SectorBenchmarks.Market];
        var cases = request.Cases.Select(c =>
        {
            var etf = SectorBenchmarks.EtfForSector(c.Sector);
            var sector = etf is not null && benchmarkSeries.TryGetValue(etf, out var series)
                ? series
                : null;
            return new AftermathCaseData(
                c.CaseId,
                c.Symbol,
                c.PeakDate,
                c.Reaction,
                stockBySymbol[c.Symbol],
                market,
                sector,
                etf);
        }).ToList();

        return AftermathAnalyzer.Analyze(cases);
    }
}
