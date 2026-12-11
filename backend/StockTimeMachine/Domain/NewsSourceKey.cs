namespace StockTimeMachine;

// Provider label -> stable storage key. Lives in the domain so the entity can
// keep its persisted key in step with its label without depending on the
// application layer (the application's NewsSources delegates here).
public static class NewsSourceKey
{
    public const string Gdelt = "gdelt";
    public const string GdeltCloud = "gdelt-cloud";
    public const string AlphaVantage = "alphavantage";
    public const string MarketAux = "marketaux";
    public const string Other = "other";

    // Cloud is matched before plain GDELT because its label contains both.
    public static string For(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return Other;
        if (source.Contains("GDELT Cloud", StringComparison.OrdinalIgnoreCase))
            return GdeltCloud;
        if (source.Contains("Alpha Vantage", StringComparison.OrdinalIgnoreCase))
            return AlphaVantage;
        if (source.Contains("MarketAux", StringComparison.OrdinalIgnoreCase))
            return MarketAux;
        if (source.Contains("GDELT", StringComparison.OrdinalIgnoreCase))
            return Gdelt;
        return Other;
    }
}
