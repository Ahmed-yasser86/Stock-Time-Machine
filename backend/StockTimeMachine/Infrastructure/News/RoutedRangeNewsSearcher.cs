using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Routes the bounded range search to the transport of the SELECTED source.
// The keyless GDELT Project API is used only when "gdelt" is explicitly
// chosen; Cloud never falls back to it, and sources without range search
// simply skip expansion.
public sealed class RoutedRangeNewsSearcher : IRangeNewsSearcher
{
    private readonly IRangeNewsSearcher _project;
    private readonly IRangeNewsSearcher _cloud;
    private readonly ILogger<RoutedRangeNewsSearcher> _logger;

    public RoutedRangeNewsSearcher(
        IRangeNewsSearcher project, IRangeNewsSearcher cloud, ILogger<RoutedRangeNewsSearcher> logger)
    {
        _project = project;
        _cloud = cloud;
        _logger = logger;
    }

    public Task<IReadOnlyList<NewsArticle>> SearchRangeAsync(
        string query, string symbol, DateOnly fromDay, DateOnly toDay, DateOnly cutoffDate,
        int maxRows, string? newsSource = null, CancellationToken ct = default)
    {
        // No explicit source means the configured default, which is Cloud:
        // the public Project API is only reachable by asking for "gdelt".
        var key = string.IsNullOrWhiteSpace(newsSource)
            ? NewsSourceKey.GdeltCloud
            : NewsSource.ForSelection(newsSource).Key;
        switch (key)
        {
            case NewsSourceKey.GdeltCloud:
                return _cloud.SearchRangeAsync(query, symbol, fromDay, toDay, cutoffDate, maxRows, newsSource, ct);
            case NewsSourceKey.Gdelt:
                return _project.SearchRangeAsync(query, symbol, fromDay, toDay, cutoffDate, maxRows, newsSource, ct);
            default:
                _logger.LogDebug("No range search for source {Source}; skipping expansion", newsSource);
                return Task.FromResult<IReadOnlyList<NewsArticle>>(Array.Empty<NewsArticle>());
        }
    }
}
