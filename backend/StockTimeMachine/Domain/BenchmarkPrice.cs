namespace StockTimeMachine;

// Cached daily close for a benchmark index or sector ETF (SPY, XLK, ...).
// Provider data kept in its own table so aftermath adjustment reuses a stored
// trading day instead of re-spending price-provider quota. Keyed by
// (BenchmarkSymbol, Date); a missing date is a gap, never forward-filled.
public class BenchmarkPrice
{
    public string BenchmarkSymbol { get; set; } = "";
    public DateOnly Date { get; set; }
    public decimal Close { get; set; }
}
