using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

public class HistoricalDataRepository : IHistoricalDataRepository, IPriceRepository, IFilingRepository, INewsRepository, IAiCacheRepository
{
    private readonly StockTimeMachineDbContext _db;
    private readonly ILogger<HistoricalDataRepository> _logger;

    public HistoricalDataRepository(StockTimeMachineDbContext db, ILogger<HistoricalDataRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task StoreFilings(string companySymbol, IEnumerable<SecFiling> filings, CancellationToken ct = default)
    {
        var symbol = companySymbol.ToUpperInvariant();
        var incoming = filings.ToList();
        // Key-set read: ask only about the accessions in hand instead of
        // loading the whole symbol history on every store.
        var wanted = incoming
            .Where(f => !string.IsNullOrEmpty(f.AccessionNumber))
            .Select(f => f.AccessionNumber)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (wanted.Count == 0) return;
        var existing = await _db.SecFilings
            .Where(f => f.CompanySymbol == symbol && wanted.Contains(f.AccessionNumber))
            .Select(f => f.AccessionNumber)
            .ToListAsync(ct);
        var existingSet = new HashSet<string>(existing, StringComparer.Ordinal);

        var newFilings = incoming
            .Where(f => !string.IsNullOrEmpty(f.AccessionNumber) && !existingSet.Contains(f.AccessionNumber))
            .Select(f => { f.CompanySymbol = symbol; return f; })
            .ToList();
        if (newFilings.Count == 0) return;

        _db.SecFilings.AddRange(newFilings);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Stored {Count} new filings for {Symbol}", newFilings.Count, symbol);
    }

    public async Task StorePrices(string companySymbol, IEnumerable<PricePoint> prices, CancellationToken ct = default)
    {
        var symbol = companySymbol.ToUpperInvariant();
        var incoming = prices.ToList();
        if (incoming.Count == 0) return;
        // Key-set read: only the dates about to be inserted, never the whole
        // symbol history.
        var wantedDates = incoming.Select(p => p.Date).Distinct().ToList();
        var existingDates = await _db.PricePoints
            .Where(p => p.CompanySymbol == symbol && wantedDates.Contains(p.Date))
            .Select(p => p.Date)
            .ToListAsync(ct);
        var existingSet = new HashSet<DateOnly>(existingDates);

        var newPrices = incoming
            .Where(p => !existingSet.Contains(p.Date))
            .Select(p => { p.CompanySymbol = symbol; return p; })
            .ToList();
        if (newPrices.Count == 0) return;

        _db.PricePoints.AddRange(newPrices);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Stored {Count} new prices for {Symbol}", newPrices.Count, symbol);
    }

    public async Task StoreNews(string companySymbol, IEnumerable<NewsArticle> articles, CancellationToken ct = default)
    {
        var symbol = companySymbol.ToUpperInvariant();
        // Article ids are content hashes: GLOBAL, not per-symbol. The same URL
        // fetched under two symbols (shared/syndicated coverage) must not PK-
        // collide and void the whole batch — dedupe globally, first fetch wins
        // ownership. Reads stay symbol-partitioned as before.
        var incoming = articles.Where(a => !string.IsNullOrEmpty(a.Id)).ToList();
        if (incoming.Count == 0) return;
        var wanted = new HashSet<string>(incoming.Select(a => a.Id), StringComparer.Ordinal);
        var existingSet = new HashSet<string>(
            await _db.NewsArticles.Where(n => wanted.Contains(n.Id)).Select(n => n.Id).ToListAsync(ct),
            StringComparer.Ordinal);

        var fresh = incoming
            .Where(a => !existingSet.Contains(a.Id))
            .Select(a => { a.CompanySymbol = symbol; return a; })
            .ToList();
        if (fresh.Count == 0) return;

        _db.NewsArticles.AddRange(fresh);
        int stored;
        try
        {
            await _db.SaveChangesAsync(ct);
            stored = fresh.Count;
        }
        catch (DbUpdateException ex)
        {
            // Concurrent jobs can still race the check above. EF Core may
            // report the whole failed batch in Entries, so a listed row is
            // not necessarily the duplicate: retry one row at a time and
            // detach only the row that actually fails. Unrelated pending
            // changes tracked in this context are left alone.
            _logger.LogWarning(ex, "News batch insert collided for {Symbol}; retrying row by row", symbol);
            stored = await SaveNewsRowByRowAsync(fresh, symbol, ct);
        }
        _logger.LogInformation("Stored {Count} news articles for {Symbol}", stored, symbol);
    }

    private async Task<int> SaveNewsRowByRowAsync(
        List<NewsArticle> pending, string symbol, CancellationToken ct)
    {
        // The failed batch is still tracked as Added; clear only news rows so
        // each retry attempt is isolated.
        foreach (var entry in _db.ChangeTracker.Entries<NewsArticle>()
                     .Where(e => e.State == EntityState.Added)
                     .ToList())
            entry.State = EntityState.Detached;

        var stored = 0;
        foreach (var article in pending)
        {
            _db.NewsArticles.Add(article);
            try
            {
                await _db.SaveChangesAsync(ct);
                stored++;
            }
            catch (DbUpdateException dup)
            {
                var reported = dup.Entries
                    .Select(e => e.Entity)
                    .OfType<NewsArticle>()
                    .ToHashSet(ReferenceEqualityComparer.Instance);
                if (!reported.Contains(article))
                    throw;
                _logger.LogDebug(dup, "Skipping duplicate article {Id} for {Symbol}", article.Id, symbol);
                foreach (var entry in _db.ChangeTracker.Entries<NewsArticle>()
                             .Where(e => ReferenceEquals(e.Entity, article))
                             .ToList())
                    entry.State = EntityState.Detached;
            }
        }
        return stored;
    }

    public async Task<IReadOnlyList<SecFiling>> GetFilingsAsOf(string companySymbol, DateOnly asOfDate, CancellationToken ct = default)
    {
        // SEC filings carry calendar dates (stored as midnight UTC), so eligibility
        // is by filing day, not instant: filingDate <= asOfDate. See TemporalBoundary.
        var dayAfter = TemporalBoundary.StartOfDayAfterUtc(asOfDate);
        return await _db.SecFilings
            .AsNoTracking()
            .Where(f => f.CompanySymbol == companySymbol.ToUpperInvariant() && f.FiledAt < dayAfter)
            .OrderByDescending(f => f.FiledAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PricePoint>> GetPricesAsOf(string companySymbol, DateOnly asOfDate, int days = 30, CancellationToken ct = default)
    {
        // Daily bars are dated by trading day; a bar dated D is knowable at
        // end-of-day D, which is inside the cutoff for selected date D.
        // Equivalent to bar-timestamp <= TemporalBoundary.GetCutoffUtc(asOfDate).
        return await _db.PricePoints
            .AsNoTracking()
            .Where(p => p.CompanySymbol == companySymbol.ToUpperInvariant() && p.Date <= asOfDate)
            .OrderByDescending(p => p.Date)
            .Take(days)
            .ToListAsync(ct);
    }

    // Reads are UNCAPPED by row count: every cached row at or before the
    // cutoff is returned newest-first, so no consumer can silently lose older
    // days to a Take window. Downstream stages apply their own disclosed,
    // cost-driven bounds (narratives embedding cap, evidence slices, UI pager)
    // instead of the read hiding rows from them.
    public async Task<IReadOnlyList<NewsArticle>> GetNewsAsOf(string companySymbol, DateOnly asOfDate, CancellationToken ct = default)
    {
        var cutoff = TemporalBoundary.GetCutoffUtc(asOfDate);
        var dayAfter = TemporalBoundary.StartOfDayAfterUtc(asOfDate);
        return await _db.NewsArticles
            .AsNoTracking()
            .Where(n => n.CompanySymbol == companySymbol.ToUpperInvariant() && n.PublishedAt <= cutoff)
            // Day-granularity rows (GDELT Cloud stores story_date as midnight
            // UTC) must not leak via the Eastern-evening tail of the instant
            // cutoff: a row dated D+1 is excluded even though its midnight
            // instant precedes end-of-day-D Eastern. Same rule SEC filings
            // already follow (see StartOfDayAfterUtc).
            .Where(n => n.SourceKey != NewsSources.GdeltCloud || n.PublishedAt < dayAfter)
            .OrderByDescending(n => n.PublishedAt)
            .ToListAsync(ct);
    }

    public async Task<ArticleEmbedding?> GetEmbedding(string articleId, string model, CancellationToken ct = default) =>
        await _db.ArticleEmbeddings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ArticleId == articleId && x.Model == model, ct);

    public async Task StoreEmbedding(ArticleEmbedding embedding, CancellationToken ct = default)
    {
        var existing = await _db.ArticleEmbeddings.FindAsync(new object[] { embedding.ArticleId }, ct);
        if (existing is null)
            await _db.ArticleEmbeddings.AddAsync(embedding, ct);
        else
        {
            existing.Model = embedding.Model;
            existing.VectorJson = embedding.VectorJson;
            existing.CachedAt = embedding.CachedAt;
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, ArticleEmbedding>> GetEmbeddings(
        IEnumerable<string> articleIds, string model, CancellationToken ct = default)
    {
        var ids = DistinctIds(articleIds);
        if (ids.Count == 0)
            return new Dictionary<string, ArticleEmbedding>(StringComparer.Ordinal);
        var rows = await _db.ArticleEmbeddings
            .AsNoTracking()
            .Where(x => ids.Contains(x.ArticleId) && x.Model == model)
            .ToListAsync(ct);
        return rows.ToDictionary(x => x.ArticleId, StringComparer.Ordinal);
    }

    public async Task StoreEmbeddings(IEnumerable<ArticleEmbedding> rows, CancellationToken ct = default)
    {
        var incoming = rows.Where(r => !string.IsNullOrEmpty(r.ArticleId)).ToList();
        if (incoming.Count == 0) return;
        var ids = DistinctIds(incoming.Select(r => r.ArticleId));
        var existing = await _db.ArticleEmbeddings
            .Where(x => ids.Contains(x.ArticleId))
            .ToDictionaryAsync(x => x.ArticleId, StringComparer.Ordinal, ct);
        foreach (var row in incoming)
        {
            if (existing.TryGetValue(row.ArticleId, out var current))
            {
                current.Model = row.Model;
                current.VectorJson = row.VectorJson;
                current.CachedAt = row.CachedAt;
            }
            else
            {
                await _db.ArticleEmbeddings.AddAsync(row, ct);
                existing[row.ArticleId] = row;
            }
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<ArticleRelevance?> GetRelevance(string articleId, string symbol, CancellationToken ct = default) =>
        await _db.ArticleRelevances
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.ArticleId == articleId && x.Symbol == symbol.ToUpperInvariant(), ct);

    public async Task<IReadOnlyDictionary<string, ArticleRelevance>> GetRelevances(
        IEnumerable<string> articleIds, string symbol, CancellationToken ct = default)
    {
        var ids = DistinctIds(articleIds);
        var normalized = symbol.ToUpperInvariant();
        if (ids.Count == 0)
            return new Dictionary<string, ArticleRelevance>(StringComparer.Ordinal);
        var rows = await _db.ArticleRelevances
            .AsNoTracking()
            .Where(x => ids.Contains(x.ArticleId) && x.Symbol == normalized)
            .ToListAsync(ct);
        return rows.ToDictionary(x => x.ArticleId, StringComparer.Ordinal);
    }

    public async Task StoreRelevances(IEnumerable<ArticleRelevance> rows, CancellationToken ct = default)
    {
        var incoming = rows.ToList();
        if (incoming.Count == 0) return;
        // One key-set query per symbol (normally exactly one) instead of a
        // FindAsync round-trip per row.
        foreach (var group in incoming.GroupBy(r => r.Symbol.ToUpperInvariant(), StringComparer.Ordinal))
        {
            var symbol = group.Key;
            var ids = DistinctIds(group.Select(r => r.ArticleId));
            var existing = await _db.ArticleRelevances
                .Where(x => ids.Contains(x.ArticleId) && x.Symbol == symbol)
                .ToDictionaryAsync(x => x.ArticleId, StringComparer.Ordinal, ct);
            foreach (var row in group)
            {
                row.Symbol = symbol;
                if (!existing.TryGetValue(row.ArticleId, out var current))
                {
                    row.ClassifiedAt = DateTime.UtcNow;
                    await _db.ArticleRelevances.AddAsync(row, ct);
                    existing[row.ArticleId] = row;
                    continue;
                }
                // Explicit user verdicts are final: neither AI re-judgment
                // nor RULE fallback may overwrite them.
                if (current.DecisionSource == RelevanceSources.User)
                    continue;
                current.Relevant = row.Relevant;
                current.Category = row.Category;
                current.Confidence = row.Confidence;
                current.Reason = row.Reason;
                current.Model = row.Model;
                current.Decision = row.Decision;
                current.DecisionSource = row.DecisionSource;
                current.ClassifiedAt = DateTime.UtcNow;
            }
        }
        await _db.SaveChangesAsync(ct);
    }

    private static List<string> DistinctIds(IEnumerable<string> ids) =>
        ids.Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToList();

    public async Task<ArticleSentiment?> GetSentiment(string articleId, string model, CancellationToken ct = default) =>
        await _db.ArticleSentiments
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ArticleId == articleId && x.Model == model, ct);

    public async Task<FilingSummaryRecord?> GetFilingSummary(string accessionNumber, CancellationToken ct = default) =>
        await _db.FilingSummaries
            .AsNoTracking()
            .FirstOrDefaultAsync(
                f => f.AccessionNumber == accessionNumber, ct);

    public async Task<IReadOnlyDictionary<string, FilingSummaryRecord>> GetFilingSummaries(
        IEnumerable<string> accessionNumbers, CancellationToken ct = default)
    {
        var wanted = accessionNumbers
            .Where(a => !string.IsNullOrEmpty(a))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (wanted.Count == 0)
            return new Dictionary<string, FilingSummaryRecord>(StringComparer.Ordinal);
        var rows = await _db.FilingSummaries
            .AsNoTracking()
            .Where(f => wanted.Contains(f.AccessionNumber))
            .ToListAsync(ct);
        return rows.ToDictionary(f => f.AccessionNumber, StringComparer.Ordinal);
    }

    public async Task StoreFilingSummary(FilingSummaryRecord row, CancellationToken ct = default)
    {
        var existing = await _db.FilingSummaries.FindAsync(new object[] { row.AccessionNumber }, ct);
        if (existing is null)
        {
            row.GeneratedAt = DateTime.UtcNow;
            await _db.FilingSummaries.AddAsync(row, ct);
        }
        else
        {
            existing.FormType = row.FormType;
            existing.StructuredJson = row.StructuredJson;
            existing.Findings = row.Findings;
            existing.Disclosures = row.Disclosures;
            existing.ConfidenceNote = row.ConfidenceNote;
            existing.ContentHash = row.ContentHash;
            existing.GeneratedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task StoreSentiment(ArticleSentiment row, CancellationToken ct = default)
    {
        var existing = await _db.ArticleSentiments.FindAsync(new object[] { row.ArticleId, row.Model }, ct);
        if (existing is null)
        {
            row.ScoredAt = DateTime.UtcNow;
            await _db.ArticleSentiments.AddAsync(row, ct);
        }
        else
        {
            existing.TextHash = row.TextHash;
            existing.Pos = row.Pos;
            existing.Neu = row.Neu;
            existing.Neg = row.Neg;
            existing.Score = row.Score;
            existing.Confidence = row.Confidence;
            existing.ScoredAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, ArticleSentiment>> GetSentiments(
        IEnumerable<string> articleIds, string model, CancellationToken ct = default)
    {
        var ids = DistinctIds(articleIds);
        if (ids.Count == 0)
            return new Dictionary<string, ArticleSentiment>(StringComparer.Ordinal);
        var rows = await _db.ArticleSentiments
            .AsNoTracking()
            .Where(x => ids.Contains(x.ArticleId) && x.Model == model)
            .ToListAsync(ct);
        return rows.ToDictionary(x => x.ArticleId, StringComparer.Ordinal);
    }

    public async Task StoreSentiments(IEnumerable<ArticleSentiment> rows, CancellationToken ct = default)
    {
        var incoming = rows.Where(r => !string.IsNullOrEmpty(r.ArticleId)).ToList();
        if (incoming.Count == 0) return;
        var ids = DistinctIds(incoming.Select(r => r.ArticleId));
        var existing = await _db.ArticleSentiments
            .Where(x => ids.Contains(x.ArticleId))
            .ToDictionaryAsync(x => (x.ArticleId, x.Model), ct);
        foreach (var row in incoming)
        {
            if (existing.TryGetValue((row.ArticleId, row.Model), out var current))
            {
                current.TextHash = row.TextHash;
                current.Pos = row.Pos;
                current.Neu = row.Neu;
                current.Neg = row.Neg;
                current.Score = row.Score;
                current.Confidence = row.Confidence;
                current.ScoredAt = DateTime.UtcNow;
            }
            else
            {
                row.ScoredAt = DateTime.UtcNow;
                await _db.ArticleSentiments.AddAsync(row, ct);
                existing[(row.ArticleId, row.Model)] = row;
            }
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ArticleRelevance>> GetUncertain(string symbol, DateOnly asOfDate, CancellationToken ct = default)
    {
        var normalized = symbol.ToUpperInvariant();
        var cutoff = TemporalBoundary.GetCutoffUtc(asOfDate);
        // One SQL join instead of two reads plus an in-memory set filter:
        // the cutoff stays on the news side, the uncertainty filter and the
        // ordering stay on the relevance side. No take: every eligible row
        // flows to the review queue.
        return await _db.ArticleRelevances
            .AsNoTracking()
            .Where(x => x.Symbol == normalized && x.Decision == RelevanceDecisions.Uncertain)
            .Join(_db.NewsArticles,
                x => x.ArticleId,
                n => n.Id,
                (x, n) => new { Relevance = x, News = n })
            .Where(p => p.News.CompanySymbol == normalized && p.News.PublishedAt <= cutoff)
            .OrderByDescending(p => p.Relevance.Confidence)
            .Select(p => p.Relevance)
            .ToListAsync(ct);
    }

    public async Task<bool> SetRelevanceDecision(string articleId, string symbol, string decision, string source, CancellationToken ct = default)
    {
        var row = await _db.ArticleRelevances.FindAsync(
            new object[] { articleId, symbol.ToUpperInvariant() }, ct);
        if (row is null)
            return false;
        row.Decision = decision;
        row.DecisionSource = source;
        if (decision == RelevanceDecisions.UserApproved)
            row.Relevant = true;
        else if (decision == RelevanceDecisions.Irrelevant)
            row.Relevant = false;
        row.ClassifiedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<NewsArticle>> GetNewsAsOf(string companySymbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default)
    {
        var cutoff = TemporalBoundary.GetCutoffUtc(asOfDate);
        var dayAfter = TemporalBoundary.StartOfDayAfterUtc(asOfDate);
        var query = _db.NewsArticles
            .AsNoTracking()
            .Where(n => n.CompanySymbol == companySymbol.ToUpperInvariant() && n.PublishedAt <= cutoff)
            // Calendar-day bound for GDELT Cloud day-granularity rows (see
            // overload above): story_date D+1 at midnight UTC must not leak
            // into an as-of-D read through the Eastern-evening cutoff tail.
            .Where(n => n.SourceKey != NewsSources.GdeltCloud || n.PublishedAt < dayAfter);
        // Same membership rule as every service-side IsFromSource: cached rows
        // carry their origin in Source, so per-source reads never mix providers.
        if (newsSource == NewsSources.AlphaVantage)
            query = query.Where(n => n.SourceKey == NewsSources.AlphaVantage);
        else if (newsSource == NewsSources.MarketAux)
            query = query.Where(n => n.SourceKey == NewsSources.MarketAux);
        else if (!string.IsNullOrEmpty(newsSource))
            // The user-facing "GDELT" selection covers both the keyless API
            // and the authenticated Cloud API.
            query = query.Where(n => n.SourceKey == NewsSources.Gdelt ||
                                     n.SourceKey == NewsSources.GdeltCloud);
        return await query
            .OrderByDescending(n => n.PublishedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PricePoint>> GetPriceRange(string companySymbol, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        return await _db.PricePoints
            .AsNoTracking()
            .Where(p => p.CompanySymbol == companySymbol.ToUpperInvariant() && p.Date >= from && p.Date <= to)
            .OrderBy(p => p.Date)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SecFiling>> GetFilingsAfter(string companySymbol, DateOnly fromDate, int days = 30, CancellationToken ct = default)
    {
        var fromDayAfter = TemporalBoundary.StartOfDayAfterUtc(fromDate);
        var toCutoff = TemporalBoundary.GetCutoffUtc(fromDate.AddDays(days));
        // No take: the 30-day window already bounds the result, and outcome
        // sections must not silently drop filings from busy periods.
        return await _db.SecFilings
            .AsNoTracking()
            .Where(f => f.CompanySymbol == companySymbol.ToUpperInvariant() && f.FiledAt >= fromDayAfter && f.FiledAt <= toCutoff)
            .OrderBy(f => f.FiledAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PricePoint>> GetPricesAfter(string companySymbol, DateOnly fromDate, int days = 30, CancellationToken ct = default)
    {
        var toDate = fromDate.AddDays(days);
        return await _db.PricePoints
            .AsNoTracking()
            .Where(p => p.CompanySymbol == companySymbol.ToUpperInvariant() && p.Date > fromDate && p.Date <= toDate)
            .OrderBy(p => p.Date)
            .ToListAsync(ct);
    }
}
