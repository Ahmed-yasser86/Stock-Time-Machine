namespace StockTimeMachine;

// Fetch-or-cache for benchmark closes. Returns ascending date→close for the
// requested range; provider failures degrade to whatever is cached. Callers
// treat an empty series as "benchmark unavailable" and label the figure
// unadjusted rather than inventing a price.
public interface IBenchmarkPriceService
{
    Task<IReadOnlyDictionary<DateOnly, decimal>> GetSeriesAsync(
        string benchmarkSymbol, DateOnly from, DateOnly to, CancellationToken ct = default);
}
