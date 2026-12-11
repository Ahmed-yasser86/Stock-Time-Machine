namespace StockTimeMachine;

// Focused persistence port for cached benchmark closes (ISP-style, like
// IPriceRepository). Infrastructure owns the EF implementation; the aftermath
// path depends only on this contract.
public interface IBenchmarkPriceStore
{
    Task<IReadOnlyList<BenchmarkPrice>> GetRangeAsync(
        string benchmarkSymbol, DateOnly from, DateOnly to, CancellationToken ct = default);

    // Upsert by (BenchmarkSymbol, Date): re-storing a day replaces its close.
    Task StoreAsync(IEnumerable<BenchmarkPrice> prices, CancellationToken ct = default);
}
