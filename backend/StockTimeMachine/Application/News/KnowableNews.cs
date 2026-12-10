namespace StockTimeMachine;

// One in-memory definition of "news knowable at a date", identical to the SQL
// read: instant cutoff, calendar-day bound for GDELT Cloud day rows, and
// source membership. Used to slice a single preloaded read per investigation
// without changing what any move can see.
public static class KnowableNews
{
    public static IEnumerable<NewsArticle> AsOf(IEnumerable<NewsArticle> rows, DateOnly asOfDate, string? newsSource)
    {
        var cutoff = TemporalBoundary.GetCutoffUtc(asOfDate);
        var dayAfter = TemporalBoundary.StartOfDayAfterUtc(asOfDate);
        return rows
            .Where(n => n.PublishedAt <= cutoff)
            .Where(n => !n.Source.Contains("GDELT Cloud") || n.PublishedAt < dayAfter)
            .Where(n => MatchesSource(n, newsSource));
    }

    public static bool MatchesSource(NewsArticle n, string? newsSource)
    {
        if (newsSource == NewsSources.AlphaVantage)
            return n.Source.Contains("Alpha Vantage");
        if (newsSource == NewsSources.MarketAux)
            return n.Source.Contains("MarketAux");
        if (!string.IsNullOrEmpty(newsSource))
            return n.Source.Contains("GDELT");
        return true;
    }
}
