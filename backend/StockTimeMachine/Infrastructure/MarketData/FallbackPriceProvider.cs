using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Price-source chain: try the primary, fall back to the secondary when the
// primary is empty or fails. Cancellation always propagates. Structured
// rate-limit signals are logged but do not block the fallback: the other
// source may still have budget.
public sealed class FallbackPriceProvider : IAlphaVantageProvider
{
    private readonly IPriceProvider _primary;
    private readonly IPriceProvider _fallback;
    private readonly ILogger<FallbackPriceProvider> _logger;

    public FallbackPriceProvider(
        IPriceProvider primary, IPriceProvider fallback, ILogger<FallbackPriceProvider> logger)
    {
        _primary = primary;
        _fallback = fallback;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PricePoint>> GetDailyPrices(
        string symbol, DateOnly? asOfDate = null, int days = 365, CancellationToken ct = default)
    {
        try
        {
            var rows = await _primary.GetDailyPrices(symbol, asOfDate, days, ct);
            if (rows.Count > 0)
                return rows;
            _logger.LogInformation("Primary price source returned no rows for {Symbol}; using fallback", symbol);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Primary price source failed for {Symbol}; using fallback", symbol);
        }
        return await _fallback.GetDailyPrices(symbol, asOfDate, days, ct);
    }
}
