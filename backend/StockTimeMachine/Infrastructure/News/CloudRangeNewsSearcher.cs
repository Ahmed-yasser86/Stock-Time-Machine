using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Entity-anchored range search over GDELT Cloud. Cloud has no keyword search,
// so the query variations are ignored: one company-anchored read is filtered
// to the requested day window and cutoff.
public sealed class CloudRangeNewsSearcher : IRangeNewsSearcher
{
    private readonly INewsProvider _cloud;
    private readonly ILogger<CloudRangeNewsSearcher> _logger;

    public CloudRangeNewsSearcher(INewsProvider cloud, ILogger<CloudRangeNewsSearcher> logger)
    {
        _cloud = cloud;
        _logger = logger;
    }

    public async Task<IReadOnlyList<NewsArticle>> SearchRangeAsync(
        string query, string symbol, DateOnly fromDay, DateOnly toDay, DateOnly cutoffDate,
        int maxRows, string? newsSource = null, CancellationToken ct = default)
    {
        var rows = await _cloud.SearchAsync(symbol, cutoffDate, ct);
        var cutoff = TemporalBoundary.GetCutoffUtc(cutoffDate);
        var window = rows
            .Where(a =>
            {
                var day = DateOnly.FromDateTime(a.PublishedAt);
                return day >= fromDay && day <= toDay && a.PublishedAt <= cutoff;
            })
            .Take(maxRows)
            .ToList();
        _logger.LogDebug(
            "Cloud range search for {Symbol}: {Kept} of {Total} rows in [{From}, {To}]",
            symbol, window.Count, rows.Count, fromDay, toDay);
        return window;
    }
}
