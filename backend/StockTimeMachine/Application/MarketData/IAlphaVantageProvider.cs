
namespace StockTimeMachine;

// Kept as the consumer-facing name; the actual source behind it is the
// configured price chain (see FallbackPriceProvider).
public interface IAlphaVantageProvider : IPriceProvider
{
}
