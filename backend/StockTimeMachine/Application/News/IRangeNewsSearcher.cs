namespace StockTimeMachine;

// Bounded single-range retrieval over an explicit day window.
// Relevance expansion is the only consumer: deterministic finance keyword
// variations, one bounded call each, cutoff-filtered by the implementation.
// Consumers depend on this port, never on the concrete provider; the routed
// implementation sends each call to the transport of the selected source.
public interface IRangeNewsSearcher
{
    Task<IReadOnlyList<NewsArticle>> SearchRangeAsync(
        string query, string symbol, DateOnly fromDay, DateOnly toDay, DateOnly cutoffDate,
        int maxRows, string? newsSource = null, CancellationToken ct = default);
}
