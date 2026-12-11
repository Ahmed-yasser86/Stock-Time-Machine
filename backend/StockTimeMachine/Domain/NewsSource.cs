namespace StockTimeMachine;

// One identity for a news source: the stable storage key, the user-facing
// name and the provider label it writes into NewsArticle.Source. Call sites
// that used to branch on raw strings ask this type instead. GDELT and GDELT
// Cloud are separate providers that share one user-facing selection.
public sealed record NewsSource
{
    private NewsSource(string key, string displayName)
    {
        Key = key;
        DisplayName = displayName;
    }

    public string Key { get; }
    public string DisplayName { get; }

    public static readonly NewsSource Gdelt = new(NewsSourceKey.Gdelt, "GDELT");
    public static readonly NewsSource GdeltCloud = new(NewsSourceKey.GdeltCloud, "GDELT Cloud");
    public static readonly NewsSource AlphaVantage = new(NewsSourceKey.AlphaVantage, "Alpha Vantage");
    public static readonly NewsSource MarketAux = new(NewsSourceKey.MarketAux, "MarketAux");
    public static readonly NewsSource Other = new(NewsSourceKey.Other, "Other");

    public static IReadOnlyList<NewsSource> All { get; } =
        new[] { Gdelt, GdeltCloud, AlphaVantage, MarketAux };

    // The user selects one source per investigation by its stable key. An
    // unrecognized value falls back to GDELT (the keyless default); Cloud is
    // only ever chosen explicitly.
    public static NewsSource ForSelection(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return Gdelt;
        foreach (var candidate in All)
            if (string.Equals(source, candidate.Key, StringComparison.OrdinalIgnoreCase))
                return candidate;
        return Gdelt;
    }

    // Provider label -> identity. Unlike ForSelection an unknown label stays
    // Other instead of being silently treated as GDELT. Cloud is matched
    // before plain GDELT because its label contains both.
    public static NewsSource ForLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return Other;
        if (label.Contains("GDELT Cloud", StringComparison.OrdinalIgnoreCase))
            return GdeltCloud;
        if (label.Contains("Alpha Vantage", StringComparison.OrdinalIgnoreCase))
            return AlphaVantage;
        if (label.Contains("MarketAux", StringComparison.OrdinalIgnoreCase))
            return MarketAux;
        if (label.Contains("GDELT", StringComparison.OrdinalIgnoreCase))
            return Gdelt;
        return Other;
    }

    // The user-facing GDELT selection covers both the keyless API and Cloud.
    public bool IsGdeltFamily => this == Gdelt || this == GdeltCloud;

    // Does a provider label (NewsArticle.Source) belong to this source?
    public bool MatchesLabel(string? label)
    {
        if (string.IsNullOrEmpty(label))
            return false;
        var found = ForLabel(label);
        return found == this || (IsGdeltFamily && found.IsGdeltFamily);
    }
}
