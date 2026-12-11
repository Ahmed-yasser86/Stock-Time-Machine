
namespace StockTimeMachine;

// Canonical news-source keys. The user explicitly selects one per investigation;
// providers are never silently substituted for each other: "gdelt" is always
// the keyless Project DOC API, "gdelt-cloud" is always the authenticated
// Cloud API (which requires Gdelt:ApiKey and fails loudly without it).
public static class NewsSources
{
    // The storage keys are domain vocabulary (see NewsSourceKey).
    public const string Gdelt = NewsSourceKey.Gdelt;
    public const string GdeltCloud = NewsSourceKey.GdeltCloud;
    public const string AlphaVantage = NewsSourceKey.AlphaVantage;
    public const string MarketAux = NewsSourceKey.MarketAux;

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

    // Provider label -> stable key (domain mapping). Unlike Normalize, an
    // unknown label stays "other" instead of being silently treated as GDELT.
    public static string KeyFor(string? source) => NewsSourceKey.For(source);

    public static string DisplayName(string? source) =>
        Normalize(source) == AlphaVantage ? "Alpha Vantage"
        : Normalize(source) == MarketAux ? "MarketAux"
        : Normalize(source) == GdeltCloud ? "GDELT Cloud"
        : "GDELT";
}
