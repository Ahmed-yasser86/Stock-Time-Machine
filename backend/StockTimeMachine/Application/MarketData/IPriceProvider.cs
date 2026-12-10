namespace StockTimeMachine;

// Neutral price-history port. Vendor-named interfaces extend it so existing
// consumers keep working while the underlying source becomes swappable.
public interface IPriceProvider
{
    // Newest-first daily OHLCV at or before asOfDate, capped at days.
    Task<IReadOnlyList<PricePoint>> GetDailyPrices(
        string symbol, DateOnly? asOfDate = null, int days = 365, CancellationToken ct = default);
}
