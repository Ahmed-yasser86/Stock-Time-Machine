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
    // The identity type owns the mapping; this key facade keeps the entity and
    // the persisted column vocabulary in one place.
    public static string For(string? source) => NewsSource.ForLabel(source).Key;
}
