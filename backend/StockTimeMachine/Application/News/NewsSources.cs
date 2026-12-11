
namespace StockTimeMachine;

// Canonical news-source keys. The user explicitly selects one per investigation;
// providers are never silently substituted for each other: "gdelt" is always
// the keyless Project DOC API, "gdelt-cloud" is always the authenticated
// Cloud API (which requires Gdelt:ApiKey and fails loudly without it).
public static class NewsSources
{
    public static class SourceKeys
    {
        public const string Other = "other";
        public const string Unknown = "unknown";
    }

    public const string Gdelt = "gdelt";
    public const string GdeltCloud = "gdelt-cloud";
    public const string AlphaVantage = "alphavantage";
    public const string MarketAux = "marketaux";

    public static string Normalize(string? source)
    {
        if (string.Equals(source, AlphaVantage, StringComparison.OrdinalIgnoreCase))
            return AlphaVantage;
        if (string.Equals(source, MarketAux, StringComparison.OrdinalIgnoreCase))
            return MarketAux;
        if (string.Equals(source, GdeltCloud, StringComparison.OrdinalIgnoreCase))
            return GdeltCloud;
        return Gdelt;
    }

    // Provider label -> stable key. Unlike Normalize, an unknown label stays
    // "other" instead of being silently treated as GDELT. Cloud is matched
    // before plain GDELT because its label contains both words.
    public static string KeyFor(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return SourceKeys.Other;
        if (source.Contains("GDELT Cloud", StringComparison.OrdinalIgnoreCase))
            return GdeltCloud;
        if (source.Contains("Alpha Vantage", StringComparison.OrdinalIgnoreCase))
            return AlphaVantage;
        if (source.Contains("MarketAux", StringComparison.OrdinalIgnoreCase))
            return MarketAux;
        if (source.Contains("GDELT", StringComparison.OrdinalIgnoreCase))
            return Gdelt;
        return SourceKeys.Other;
    }

    public static string DisplayName(string? source) =>
        Normalize(source) == AlphaVantage ? "Alpha Vantage"
        : Normalize(source) == MarketAux ? "MarketAux"
        : Normalize(source) == GdeltCloud ? "GDELT Cloud"
        : "GDELT";
}
