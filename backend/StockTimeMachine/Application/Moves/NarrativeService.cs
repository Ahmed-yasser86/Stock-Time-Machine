using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace StockTimeMachine;

public class NarrativeService : INarrativeService
{
    // Briefs are bounded: multi-article threads only (singletons keep labels),
    // largest first, Jina bodies for at most 3 articles per thread. Everything
    // beyond the caps degrades silently to labels-only — never to errors.
    private const int MaxBriefedClusters = 8;
    private const int MaxBriefArticles = 5;
    private const int MaxFetchedBodies = 3;
    private const int MaxBodyChars = 1500;

    private readonly INewsRepository _news;
    private readonly IAiCacheRepository _aiCache;
    private readonly IGeminiClient _gemini;
    private readonly IArticleContentClient _bodies;
    private readonly ICompanyDirectory _directory;
    private readonly IRelevanceService _relevance;
    private readonly EmbeddingCache _embeddings;
    private readonly ILogger<NarrativeService> _logger;
    private readonly IPerDimensionSimilarity? _similarity;
    private readonly SimilarityOptions? _similarityOptions;

    public NarrativeService(
        INewsRepository news,
        IAiCacheRepository aiCache,
        IGeminiClient gemini,
        IArticleContentClient bodies,
        ICompanyDirectory directory,
        IRelevanceService relevance,
        ILogger<NarrativeService> logger,
        EmbeddingCache? embeddings = null,
        IPerDimensionSimilarity? similarity = null,
        IOptions<SimilarityOptions>? similarityOptions = null)
    {
        _news = news;
        _aiCache = aiCache;
        _gemini = gemini;
        _bodies = bodies;
        _directory = directory;
        _relevance = relevance;
        _logger = logger;
        _embeddings = embeddings ?? new EmbeddingCache(aiCache, gemini, NullLogger<EmbeddingCache>.Instance);
        _similarity = similarity;
        _similarityOptions = similarityOptions?.Value;
    }

    public async Task<NarrativeTopicsResult> GetTopics(string symbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            throw new InvalidHistoricalDateException("Symbol is required.");
        HistoricalDate.Create(asOfDate);

        var normalized = symbol.Trim().ToUpperInvariant();
        var selected = NewsSources.Normalize(newsSource);
        var articles = (await _news.GetNewsAsOf(normalized, asOfDate, selected, ct))
            .Where(n => IsFromSource(n, selected)).ToList();

        var result = new NarrativeTopicsResult
        {
            CompanySymbol = normalized,
            AsOfDate = asOfDate,
            NewsSource = selected,
            ArticlesConsidered = articles.Count,
        };

        if (articles.Count == 0)
        {
            progress?.Report(new SnapshotProgress("clustering", "complete", "no cached articles", 0));
            return result;
        }

        // Relevance gate: classify the ENTIRE input first (no pre-
        // classification cap — batching/rate limiting control speed, never
        // completeness), then cluster/embed ONLY gated articles. Empty map
        // (AI off/failed) passes everything through: unknown relevance is
        // never treated as irrelevant.
        const int MinRelevantEvidence = 5;
        string? companyName = null;
        string? sector = null;
        if (_directory.TryGet(normalized, out var info) && info is not null)
        {
            companyName = info.Name;
            sector = string.IsNullOrWhiteSpace(info.Sector) ? null : info.Sector;
        }
        var gateInput = articles.ToList();
        var verdicts = await ClassifyQuietly(normalized, asOfDate, companyName, sector, gateInput, ct);
        var gated = gateInput.Where(d => verdicts.Count == 0 || RelevanceService.PassesGate(
            verdicts.TryGetValue(d.Id, out var v) ? v : null)).ToList();
        result.ArticlesConsidered = articles.Count;
        result.ArticlesEvaluated = gateInput.Count;
        CountVerdicts(result, gateInput, verdicts);

        // Bounded retrieval expansion: too few relevant articles triggers a
        // keyword-expansion round before clustering (GDELT family only).
        if (verdicts.Count > 0 && result.RelevantCount < MinRelevantEvidence &&
            NewsSource.ForSelection(newsSource).Key == NewsSourceKey.Gdelt)
        {
            progress?.Report(new SnapshotProgress("clustering", "started",
                $"only {result.RelevantCount} relevant — expanding retrieval"));
            var expansion = await ExpandQuietly(normalized, asOfDate, companyName, newsSource, ct);
            result.ExpansionQueries = expansion.QueriesRun;
            result.ExpansionNew = expansion.NewCandidates;
            result.ExpansionRelevant = expansion.NewRelevant;
            if (expansion.NewRelevant > 0)
            {
                articles = (await _news.GetNewsAsOf(normalized, asOfDate, selected, ct))
                    .Where(n => IsFromSource(n, selected)).ToList();
                result.ArticlesConsidered = articles.Count;
                gateInput = articles.ToList();
                result.ArticlesEvaluated = gateInput.Count;
                verdicts = await ClassifyQuietly(normalized, asOfDate, companyName, sector, gateInput, ct);
                gated = gateInput.Where(d => verdicts.Count == 0 || RelevanceService.PassesGate(
                    verdicts.TryGetValue(d.Id, out var v) ? v : null)).ToList();
                CountVerdicts(result, gateInput, verdicts);
            }
        }

        if (gated.Count == 0)
        {
            // Nothing gated: honest empty (AI filtered everything, or the
            // expansion found nothing). Never backfill with rejected rows.
            progress?.Report(new SnapshotProgress("clustering", "complete",
                "no relevant articles", 0));
            return result;
        }

        progress?.Report(new SnapshotProgress("clustering", "started",
            $"{gated.Count} relevant of {articles.Count} cached articles"));
        if (!_gemini.IsEnabled || !await TryAiPath(result, gated, progress, ct))
        {
            result.Topics = TopicClustering.Cluster(gated);
            result.ClusteringMethod = "tf-idf-fallback";
            result.ArticlesClustered = Math.Min(gated.Count, TopicClustering.MaxArticles);
            progress?.Report(new SnapshotProgress("clustering", "complete",
                $"TF-IDF fallback: {result.Topics.Count} threads", result.Topics.Count));
        }
        AttachRelevance(result, verdicts);
        return result;
    }

    public async Task<IReadOnlyList<NewsCandidate>> GetCandidates(string symbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            throw new InvalidHistoricalDateException("Symbol is required.");
        HistoricalDate.Create(asOfDate);
        var normalized = symbol.Trim().ToUpperInvariant();
        var selected = NewsSources.Normalize(newsSource);
        var uncertain = await _relevance.CandidatesAsync(normalized, asOfDate, ct);
        if (uncertain.Count == 0)
            return Array.Empty<NewsCandidate>();
        var cached = await _news.GetNewsAsOf(normalized, asOfDate, selected, ct);
        var byId = cached.Where(n => IsFromSource(n, selected))
            .ToDictionary(n => n.Id, StringComparer.Ordinal);
        return uncertain
            .Where(u => byId.ContainsKey(u.ArticleId))
            .Select(u => new NewsCandidate { Article = byId[u.ArticleId], Relevance = u })
            .ToList();
    }

    // Thread member inspection: exact-id resolution against the cached rows
    // the clustering consumed. Read-only throughout: stored verdicts only,
    // no classification, no embeddings, no quota.
    public async Task<IReadOnlyList<NewsCandidate>> GetThreadArticles(
        string symbol, DateOnly asOfDate, string? newsSource,
        IReadOnlyList<string> articleIds, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            throw new InvalidHistoricalDateException("Symbol is required.");
        HistoricalDate.Create(asOfDate);
        var normalized = symbol.Trim().ToUpperInvariant();
        var selected = NewsSources.Normalize(newsSource);
        // Distinct preserves first-seen order; capped well above the 400
        // clustering ceiling (abuse guard, not a data limit).
        var wanted = (articleIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .Take(500)
            .ToList();
        if (wanted.Count == 0)
            return Array.Empty<NewsCandidate>();
        var cached = await _news.GetNewsAsOf(normalized, asOfDate, selected, ct);
        var byId = cached.Where(n => IsFromSource(n, selected))
            .ToDictionary(n => n.Id, StringComparer.Ordinal);
        // One key-set read for every requested id (was one round-trip each).
        IReadOnlyDictionary<string, ArticleRelevance> verdicts;
        try
        {
            verdicts = await _aiCache.GetRelevances(wanted, normalized, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Stored verdict read failed; returning untraced metadata");
            verdicts = new Dictionary<string, ArticleRelevance>(StringComparer.Ordinal);
        }
        var found = new List<NewsCandidate>();
        foreach (var id in wanted)
        {
            if (!byId.TryGetValue(id, out var article))
            {
                _logger.LogWarning("Thread article {Article} not in {Symbol} cache; skipping (never invented)", id, normalized);
                continue;
            }
            verdicts.TryGetValue(id, out var relevance);
            found.Add(new NewsCandidate { Article = article, Relevance = relevance ?? new ArticleRelevance() });
        }
        return found;
    }

    // Verdict census over the evaluated candidates. Unknown admission is
    // impossible here by construction (ClassifyAsync always returns full
    // coverage); the empty-map branch preserves the legacy total-failure
    // pass-through with zeroed breakdowns so the UI can state "unknown".
    private static void CountVerdicts(
        NarrativeTopicsResult result,
        List<NewsArticle> gateInput,
        IReadOnlyDictionary<string, ArticleRelevance> verdicts)
    {
        if (verdicts.Count == 0)
        {
            result.RelevantCount = gateInput.Count;
            result.IrrelevantCount = 0;
            result.UncertainCount = 0;
            return;
        }
        int relevant = 0, irrelevant = 0, uncertain = 0;
        foreach (var d in gateInput)
        {
            if (!verdicts.TryGetValue(d.Id, out var v) || v is null)
            {
                uncertain++;
                continue;
            }
            if (v.Decision == RelevanceDecisions.Relevant ||
                v.Decision == RelevanceDecisions.UserApproved)
                relevant++;
            else if (v.Decision == RelevanceDecisions.Irrelevant)
                irrelevant++;
            else
                uncertain++;
        }
        result.RelevantCount = relevant;
        result.IrrelevantCount = irrelevant;
        result.UncertainCount = uncertain;
    }

    private async Task<IReadOnlyDictionary<string, ArticleRelevance>> ClassifyQuietly(
        string normalized, DateOnly asOfDate, string? companyName, string? sector,
        List<NewsArticle> docs, CancellationToken ct)
    {
        try
        {
            return await _relevance.ClassifyAsync(normalized, asOfDate, companyName, sector, docs, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Relevance classification failed for {Symbol}; passing through", normalized);
            return new Dictionary<string, ArticleRelevance>();
        }
    }

    private async Task<ExpansionResult> ExpandQuietly(
        string normalized, DateOnly asOfDate, string? companyName, string? newsSource, CancellationToken ct)
    {
        try
        {
            return await _relevance.ExpandAsync(normalized, asOfDate, companyName, newsSource, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Retrieval expansion failed for {Symbol}", normalized);
            return new ExpansionResult();
        }
    }

    // True only when embeddings clustered end to end. Brief failures do NOT
    // fail the path: threads keep embedding clusters with labels-only briefs.
    private async Task<bool> TryAiPath(
        NarrativeTopicsResult result, List<NewsArticle> articles,
        IProgress<SnapshotProgress>? progress, CancellationToken ct)
    {
        try
        {
            var docs = articles.Take(TopicClustering.MaxArticles).ToList();
            progress?.Report(new SnapshotProgress("embedding", "started",
                $"0 of {docs.Count} articles embedded"));
            var vectors = await _embeddings.GetOrEmbedAsync(docs,
                (done, total) => progress?.Report(new SnapshotProgress("embedding", "started",
                    $"{done} of {total} articles embedded")), ct);
            var mergeSimilarities = new List<double>();
            var rejectedTop = new List<double>();
            var rejectedPairs = new List<string>();
            var memberLists = EmbeddingClustering.Cluster(vectors, mergeSimilarities, rejectedTop,
                rejectedPairs, docs.Select(d => d.Title).ToList());
            _logger.LogDebug("Embedding clustering for {Symbol}: {Merges} merges at [{Similarities}], strongest rejected [{Rejected}] :: {Pairs}",
                result.CompanySymbol, mergeSimilarities.Count,
                string.Join(", ", mergeSimilarities.Select(s => s.ToString("F3"))),
                string.Join(", ", rejectedTop.Select(s => s.ToString("F3"))),
                string.Join(" ;; ", rejectedPairs));
            var topics = memberLists.Select(members => ToCluster(members, docs, vectors)).ToList();
            progress?.Report(new SnapshotProgress("embedding", "complete",
                $"{docs.Count} of {docs.Count} articles embedded", docs.Count));
            progress?.Report(new SnapshotProgress("clustering", "complete",
                $"{topics.Count} threads (embeddings)", topics.Count));

            var briefed = topics
                .Where(t => t.ArticleIds.Count > 1)
                .OrderByDescending(t => t.ArticleIds.Count)
                .Take(MaxBriefedClusters)
                .ToList();
            int b = 0;
            foreach (var topic in briefed)
            {
                progress?.Report(new SnapshotProgress("briefing", "started",
                    $"thread {++b} of {briefed.Count}: {topic.LabelTerms.FirstOrDefault() ?? "thread"}"));
                topic.Brief = await BriefAsync(result, docs, topic, ct);
            }
            if (briefed.Count > 0)
                progress?.Report(new SnapshotProgress("briefing", "complete",
                    $"{briefed.Count(b => b.Brief is not null)} of {briefed.Count} briefs written",
                    briefed.Count));

            result.Topics = topics;
            result.ClusteringMethod = "gemini-embeddings";
            result.EmbeddingModel = _gemini.EmbeddingModel ?? "";
            result.ArticlesClustered = docs.Count;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI narrative path failed; falling back to TF-IDF");
            return false;
        }
    }

    // Semantic relevance annotation (read-only w.r.t. clustering): each
    // thread reports the fraction of classified members rated relevant plus
    // the top category. Unclassified threads keep nulls — never zero-filled.
    private static void AttachRelevance(
        NarrativeTopicsResult result, IReadOnlyDictionary<string, ArticleRelevance> verdicts)
    {
        if (result.Topics.Count == 0)
            return;
        foreach (var topic in result.Topics)
        {
            var rated = topic.ArticleIds
                .Select(id => verdicts.TryGetValue(id, out var v) ? v : null)
                .Where(v => v?.Relevant.HasValue == true)
                .ToList();
            if (rated.Count == 0)
                continue;
            topic.RelevanceRate = (double)rated.Count(v => v!.Relevant == true) / rated.Count;
            topic.TopCategory = rated
                .Where(v => v!.Relevant == true && v.Category != "UNRELATED")
                .GroupBy(v => v!.Category)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault() ?? "";
            // Category provenance (Issue 2): the majority basis among the
            // members voting for TopCategory (pure helper, unit-tested).
            var (basis, rationale) = ResolveCategoryBasis(topic.TopCategory, rated);
            topic.CategoryBasis = basis;
            topic.CategoryRationale = rationale;
        }
    }

    // Category provenance (Issue 2, pure): majority DecisionSource among
    // the members voting for topCategory. AI verdicts carry the model's own
    // rationale in Reason; RULE verdicts name the matched keyword there in
    // quotes — surfaced, never invented. Empty basis when nobody voted.
    public static (string Basis, string Rationale) ResolveCategoryBasis(
        string topCategory, IReadOnlyList<ArticleRelevance?> rated)
    {
        var voters = (rated ?? Array.Empty<ArticleRelevance?>())
            .Where(v => v is not null && v.Relevant == true && v.Category == topCategory)
            .ToList();
        if (voters.Count == 0 || string.IsNullOrEmpty(topCategory))
            return ("", "");
        var total = (rated ?? Array.Empty<ArticleRelevance?>()).Count;
        var basis = voters
            .GroupBy(v => v!.DecisionSource ?? "")
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault() ?? "";
        var term = voters
            .Select(v => ExtractQuotedTerm(v!.Reason))
            .FirstOrDefault(t => t is not null);
        var label = basis == RelevanceSources.Rule && term is not null
            ? $"rule:keyword '{term}'"
            : basis == RelevanceSources.Rule ? "rule:keyword"
            : basis == RelevanceSources.Ai ? "ai:gemini-verdict"
            : basis == RelevanceSources.User ? "user-admitted"
            : "mixed";
        var rationale = basis == RelevanceSources.Rule && term is not null
            ? $"{voters.Count} of {total} rated members classified {topCategory} by keyword rule (matched '{term}')"
            : basis == RelevanceSources.Ai
                ? $"{voters.Count} of {total} rated members classified {topCategory} by AI verdicts"
                : $"{voters.Count} of {total} rated members classified {topCategory} ({label})";
        return (label, rationale);
    }

    // First double-quoted term in a RULE verdict reason
    // (MaterialityRules writes the matched keyword in quotes).
    private static string? ExtractQuotedTerm(string? reason)
    {
        if (string.IsNullOrEmpty(reason))
            return null;
        var m = System.Text.RegularExpressions.Regex.Match(reason, "\"([^\"]+)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    private TopicCluster ToCluster(List<int> members, List<NewsArticle> docs, IReadOnlyList<float[]> vectors)
    {
        // Labels stay TF-IDF-term based (explainable vocabulary) even on the AI
        // path: embeddings decide MEMBERSHIP, shared terms still name the thread.
        var ordered = members.OrderBy(i => i).ToList();
        var dates = ordered.Select(i => docs[i].PublishedAt).ToList();
        return new TopicCluster
        {
            LabelTerms = LabelTerms(ordered, docs),
            ArticleIds = ordered.Select(i => docs[i].Id).ToList(),
            ArticleDates = ordered.ToDictionary(i => docs[i].Id, i => DateOnly.FromDateTime(docs[i].PublishedAt)),
            RepresentativeTitle = docs[ordered.MaxBy(i => docs[i].Title.Length)].Title,
            SpanStart = dates.Min(),
            SpanEnd = dates.Max(),
        };
    }

    private static List<string> LabelTerms(List<int> members, List<NewsArticle> docs)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var i in members)
            foreach (var token in TopicClustering.Tokenize($"{docs[i].Title} {docs[i].Description}"))
                counts[token] = counts.TryGetValue(token, out var c) ? c + 1 : 1;
        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
            .Take(3).Select(kv => kv.Key).ToList();
    }

    public async Task<ClusterBrief?> BriefSharedThread(
        IReadOnlyList<string> symbols, DateOnly asOfDate, string? newsSource,
        IReadOnlyList<string> terms, CancellationToken ct = default)
    {
        // Bounded shared-story brief. Matches are deterministic vocabulary
        // overlap (≥2 shared terms, same rule as the frontend grouping); only
        // the prose is generated, under a prompt that bans cross-company
        // causation and joint verdicts. Total input capped to fit one pass.
        const int MaxSharedArticles = 8;
        const int MaxTotalChars = 60000;
        if (symbols.Count == 0 || symbols.Count > 4 || terms.Count == 0)
            return null;
        if (!_gemini.IsEnabled)
            return null;
        try
        {
            var selected = NewsSources.Normalize(newsSource);
            var wanted = new HashSet<string>(terms, StringComparer.OrdinalIgnoreCase);
            var matched = new List<(NewsArticle Doc, string Symbol)>();
            foreach (var raw in symbols)
            {
                var symbol = raw.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(symbol))
                    continue;
                HistoricalDate.Create(asOfDate);
                var cached = await _news.GetNewsAsOf(symbol, asOfDate, selected, ct);
                foreach (var n in cached.Where(n => IsFromSource(n, selected)))
                {
                    var tokens = new HashSet<string>(
                        TopicClustering.Tokenize($"{n.Title} {n.Description}"), StringComparer.OrdinalIgnoreCase);
                    if (tokens.Intersect(wanted).Count() >= 2)
                        matched.Add((n, symbol));
                    if (matched.Count >= MaxSharedArticles)
                        break;
                }
                if (matched.Count >= MaxSharedArticles)
                    break;
            }
            if (matched.Count == 0)
                return null;
            var inputs = new List<(string Title, string Body)>();
            int used = 0, fetched = 0;
            foreach (var (d, symbol) in matched)
            {
                var (bodyText, didFetch) =
                    await ArticleBodies.FetchAsync(_bodies, d, fetched < MaxFetchedBodies, ct);
                if (didFetch)
                    fetched++;
                var block = $"[{symbol}] {d.Title}\n{bodyText}";
                if (used + block.Length > MaxTotalChars)
                    break;
                used += block.Length;
                inputs.Add(($"[{symbol}] {d.Title}", ArticleBodies.Truncate(bodyText, MaxBodyChars)));
            }
            if (inputs.Count == 0)
                return null;
            var sb = new System.Text.StringBuilder();
            PromptPreamble.AppendContainment(sb, asOfDate);
            sb.AppendLine();
            sb.AppendLine($"Below are contemporary articles from {matched.Select(m => m.Symbol).Distinct().Count()} companies' coverage, all published on or before today, grouped because they share vocabulary — NOT because the stories are proven related.");
            sb.AppendLine();
            sb.AppendLine("Hard rules:");
            sb.AppendLine("- State only claims present in at least one article; cite each claim like [1], [2] (global numbers below).");
            sb.AppendLine("- NEVER state or imply that one company's events caused another's price move.");
            sb.AppendLine("- NEVER pool the companies into a joint verdict, recommendation, or prediction.");
            sb.AppendLine("- Say plainly where the shared vocabulary may be coincidental.");
            sb.AppendLine();
            sb.AppendLine("Respond with exactly these sections:");
            sb.AppendLine("SUMMARY: one paragraph, max 120 words, of what the coverage collectively reports.");
            sb.AppendLine("KEY POINTS: up to 5 bullets, each cited with its company tag.");
            sb.AppendLine("DISAGREEMENTS AND GAPS: what is contested or missing; 'none visible' if uniform.");
            sb.AppendLine();
            for (int i = 0; i < inputs.Count; i++)
            {
                sb.AppendLine($"[{i + 1}] {inputs[i].Title}");
                if (!string.IsNullOrWhiteSpace(inputs[i].Body))
                    sb.AppendLine(inputs[i].Body);
                sb.AppendLine();
            }
            return await _gemini.SummarizeClusterAsync(sb.ToString(), ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Shared-thread brief failed");
            return null;
        }
    }

    public async Task<CrossThreadResult> CrossThreadSimilarity(
        IReadOnlyList<string> symbols, DateOnly asOfDate, string? newsSource,
        CancellationToken ct = default)
    {
        const int MaxDocsPerSymbol = 30;
        const double PairThreshold = 0.70;
        // Distinct-id pairs at/above this bar are the same content twice
        // (identical title+description embed identically → cosine 1.0), not
        // a cross-company relationship. Same-id pairs are skipped silently
        // (same cached row, like the hype join); duplicates are counted.
        const double DuplicateThreshold = 0.999;
        const int MaxDisplayedPairs = 10;
        var empty = new CrossThreadResult();
        var picks = symbols.Select(s => s.Trim().ToUpperInvariant())
            .Where(s => s.Length > 0).Distinct().Take(2).ToList();
        if (picks.Count != 2 || !_gemini.IsEnabled)
            return empty;
        try
        {
            HistoricalDate.Create(asOfDate);
            var selected = NewsSources.Normalize(newsSource);
            var cutoff = TemporalBoundary.GetCutoffUtc(asOfDate);
            var perSymbol = new List<(string Symbol, List<NewsArticle> Docs, IReadOnlyList<float[]> Vectors)>();
            foreach (var symbol in picks)
            {
                var cached = await _news.GetNewsAsOf(symbol, asOfDate, selected, ct);
                // Defensive cutoff (the repository enforces it too): a mocked
                // or future row must never enter a historical comparison.
                var docs = cached
                    .Where(n => IsFromSource(n, selected) && n.PublishedAt <= cutoff)
                    .Take(MaxDocsPerSymbol).ToList();
                if (docs.Count == 0)
                    return empty;
                var vectors = await _embeddings.GetOrEmbedAsync(docs, null, ct);
                perSymbol.Add((symbol, docs, vectors));
            }
            var (aSym, aDocs, aVec) = perSymbol[0];
            var (bSym, bDocs, bVec) = perSymbol[1];
            var aClusters = EmbeddingClustering.Cluster(aVec);
            var bClusters = EmbeddingClustering.Cluster(bVec);
            var aTerms = aClusters.ToDictionary(c => aClusters.IndexOf(c), c => TopTerms(aDocs, c));
            var bTerms = bClusters.ToDictionary(c => bClusters.IndexOf(c), c => TopTerms(bDocs, c));
            // m is counted FIRST: every thread pair with at least one
            // distinct-article cross pair enters the family, including pairs
            // that will never be displayed. Testing only the pairs that clear
            // the display bar would condition the correction on the result.
            var tested = new List<(CrossThreadPair Pair, int CrossPairs, double RetrievalScore,
                List<int> A, List<int> B, List<double> Cross)>();
            var nullPool = new List<double>();
            var duplicates = 0;
            foreach (var ac in aClusters)
                foreach (var bc in bClusters)
                {
                    double best = 0, sum = 0;
                    int count = 0;
                    var cross = new List<double>();
                    foreach (var i in ac)
                        foreach (var j in bc)
                        {
                            // Same cached row in both picks proves nothing.
                            if (string.Equals(aDocs[i].Id, bDocs[j].Id, StringComparison.Ordinal))
                                continue;
                            var sim = EmbeddingClustering.Cosine(aVec[i], bVec[j]);
                            best = Math.Max(best, sim);
                            sum += sim;
                            cross.Add(sim);
                            count++;
                        }
                    if (count == 0)
                        continue;
                    if (best >= DuplicateThreshold)
                    {
                        duplicates++;
                        _logger.LogInformation(
                            "Cross-thread duplicate skipped for {A}/{B}: distinct ids, cosine {Sim:F4} (same content twice)",
                            aSym, bSym, best);
                        continue;
                    }
                    // Duplicates are excluded from the null pool: near-identical
                    // content is not representative of unrelated pairs.
                    nullPool.AddRange(cross);
                    // The max article-pair cosine is candidate retrieval and the
                    // null-model statistic; it is never reported as similarity.
                    // BBM answers whether the threads as wholes are covered on
                    // both sides.
                    var match = NarrativeBestMatch.Compare(
                        MemberUnits(ac, aVec, aDocs), MemberUnits(bc, bVec, bDocs));
                    tested.Add((new CrossThreadPair
                    {
                        ASymbol = aSym,
                        ATitle = aDocs[ac.MaxBy(k => aDocs[k].Title.Length)].Title,
                        BSymbol = bSym,
                        BTitle = bDocs[bc.MaxBy(k => bDocs[k].Title.Length)].Title,
                        MeanSimilarity = Math.Round(sum / count, 3),
                        BestMatch = Math.Round(match.Overall, 3),
                        BestMatchShared = Math.Round(match.Shared, 3),
                        BestMatchSpecific = Math.Round(match.Specific, 3),
                        CohesionA = MeanInternal(aVec, ac),
                        CohesionB = MeanInternal(bVec, bc),
                        SharedTerms = aTerms[aClusters.IndexOf(ac)]
                            .Intersect(bTerms[bClusters.IndexOf(bc)], StringComparer.Ordinal)
                            .Take(6).ToList(),
                        AMembers = ac.Select(k => new CrossThreadArticle
                            { Id = aDocs[k].Id, Title = aDocs[k].Title ?? "", Url = aDocs[k].Url ?? "" }).ToList(),
                        BMembers = bc.Select(k => new CrossThreadArticle
                            { Id = bDocs[k].Id, Title = bDocs[k].Title ?? "", Url = bDocs[k].Url ?? "" }).ToList(),
                    }, count, best, ac, bc, cross));
                }
            // Analytic null tail (no permutation RNG in the product): fit the
            // bulk of the observed cross-pair cosines, then BH at q=0.05 over
            // all m tested pairs. The tail is validated against a permutation
            // tail in MultiplicityTests.
            var tail = Multiplicity.FitNullTail(nullPool);
            var raw = tested
                .Select(t => Multiplicity.MaxPValue(t.RetrievalScore, t.CrossPairs, tail))
                .ToList();
            var adjusted = Multiplicity.BenjaminiHochberg(raw);
            for (var i = 0; i < tested.Count; i++)
            {
                tested[i].Pair.PValue = raw[i];
                tested[i].Pair.AdjustedPValue = adjusted[i];
                tested[i].Pair.Significant = adjusted[i] <= Multiplicity.DefaultQ;
            }

            // Per-dimension contract, gated and attached additively: when the
            // flags are off nothing is computed and every pair keeps its exact
            // previous shape. The event dimension additionally needs the
            // symbolic layer; the contract still reports company/topical and
            // the honest nulls without it.
            var contractEnabled = _similarity is not null && _similarityOptions?.ContractEnabled == true;
            if (contractEnabled && tested.Count > 0)
            {
                // Fail-soft: an experimental dimension must never cost the
                // existing thread pairs. On failure the pairs keep their
                // previous shape and the reason is logged.
                try
                {
                    var inputs = tested.Select(t => new ThreadSimilarityInput(
                        aSym, bSym,
                        t.A.Select(k => Member(aDocs, k)).ToList(),
                        t.B.Select(k => Member(bDocs, k)).ToList(),
                        t.Cross,
                        t.Pair.BestMatch)).ToList();
                    var contracts = _similarity!.Build(inputs, _similarityOptions!.EventEnabled);
                    for (var i = 0; i < tested.Count && i < contracts.Count; i++)
                        tested[i].Pair.Dimensions = contracts[i];
                }
                catch (Exception contractError)
                {
                    _logger.LogWarning(contractError, "Per-dimension contract failed; keeping pairs unchanged");
                }
            }

            // The max article-pair cosine is only the candidate gate: one hot
            // article pair can lift it while the threads as wholes are
            // unrelated. Rank by bidirectional best match (coverage on both
            // sides), then by cross-thread mean, and keep pairs touching a
            // singleton thread in a provisional tail — a singleton has no
            // cross-thread mean distinct from its single pair, so ordering it
            // by the retrieval score would present noise as a relationship.
            // Event reranking is a separate, default-off flag: it reorders the
            // displayed shortlist by symbolic event identity, never the index.
            var shortlist = tested
                .Where(t => t.RetrievalScore >= PairThreshold)
                .Select(t => t.Pair);
            var rerank = _similarityOptions?.RerankEnabled == true;
            var ranked = rerank
                ? shortlist
                    .OrderByDescending(p => Math.Min(p.AMembers.Count, p.BMembers.Count) > 1)
                    .ThenByDescending(p => p.Dimensions?.Event.Score ?? 0)
                    .ThenByDescending(p => p.BestMatch)
                    .ThenByDescending(p => p.MeanSimilarity)
                : shortlist
                    .OrderByDescending(p => Math.Min(p.AMembers.Count, p.BMembers.Count) > 1)
                    .ThenByDescending(p => p.BestMatch)
                    .ThenByDescending(p => p.MeanSimilarity);
            return new CrossThreadResult
            {
                Pairs = ranked.Take(MaxDisplayedPairs).ToList(),
                DuplicatePairsSkipped = duplicates,
                TestedPairs = tested.Count,
                EmbeddingModel = _gemini.EmbeddingModel ?? "",
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cross-thread similarity failed");
            return empty;
        }
    }

    // One cached article as the contract sees it. Text only: the contract never
    // needs the vectors, which the caller already reduced to cosines.
    private static ThreadMember Member(List<NewsArticle> docs, int index) =>
        new(docs[index].Id, docs[index].Title ?? "", docs[index].Description ?? "");

    // Thread members as narrative units keyed by article id: the same cached
    // row on both sides is one item twice and must not match itself.
    private static IReadOnlyList<NarrativeUnit> MemberUnits(
        List<int> members, IReadOnlyList<float[]> vectors, List<NewsArticle> docs) =>
        members.Select(k => new NarrativeUnit(
                vectors[k].Select(x => (double)x).ToArray(), 1, docs[k].Id))
            .ToList();

    // Mean internal pairwise cosine; null on singletons (no pairs to average).
    private static double? MeanInternal(IReadOnlyList<float[]> vectors, List<int> members)
    {
        if (members.Count < 2)
            return null;
        double sum = 0;
        int count = 0;
        for (int a = 0; a < members.Count; a++)
            for (int b = a + 1; b < members.Count; b++)
            {
                sum += EmbeddingClustering.Cosine(vectors[members[a]], vectors[members[b]]);
                count++;
            }
        return Math.Round(sum / count, 3);
    }

    // Top-6 frequent title tokens per cluster (stopwords/length/digit rules
    // shared with TF-IDF clustering). Deterministic: frequency desc, then
    // ordinal — the intersection below is the interpretable "why".
    private static List<string> TopTerms(List<NewsArticle> docs, List<int> members)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var i in members)
            foreach (var token in TopicClustering.Tokenize($"{docs[i].Title} {docs[i].Description}"))
                counts[token] = counts.TryGetValue(token, out var c) ? c + 1 : 1;
        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(6).Select(kv => kv.Key).ToList();
    }

    private async Task<ClusterBrief?> BriefAsync(
        NarrativeTopicsResult result, List<NewsArticle> docs, TopicCluster topic, CancellationToken ct)
    {
        try
        {
            var members = docs
                .Select((d, i) => (d, i))
                .Where(x => topic.ArticleIds.Contains(x.d.Id))
                .Take(MaxBriefArticles)
                .ToList();
            var inputs = new List<(string Title, string Body)>();
            int fetched = 0;
            foreach (var (d, _) in members)
            {
                var (bodyText, didFetch) =
                    await ArticleBodies.FetchAsync(_bodies, d, fetched < MaxFetchedBodies, ct);
                if (didFetch)
                    fetched++;
                inputs.Add((d.Title, ArticleBodies.Truncate(bodyText, MaxBodyChars)));
            }
            var batches = BriefBatcher.Batch(inputs);
            if (batches.Count == 1)
            {
                var prompt = ClusterBriefPrompt.Build(result.CompanySymbol, result.AsOfDate, inputs);
                return await _gemini.SummarizeClusterAsync(prompt, ct);
            }
            // Map-reduce: one brief per batch (global numbering preserved),
            // then a final synthesis over the batch briefs.
            var mapped = new List<(string Title, string Body)>();
            int offset = 1;
            foreach (var batch in batches)
            {
                var prompt = ClusterBriefPrompt.Build(result.CompanySymbol, result.AsOfDate, batch, offset);
                var brief = await _gemini.SummarizeClusterAsync(prompt, ct);
                if (brief is null)
                    return null;
                mapped.Add(($"Batch covering articles {offset}–{offset + batch.Count - 1}",
                    brief.Summary + " " + string.Join(" ", brief.KeyPoints)));
                offset += batch.Count;
            }
            var reducePrompt = ClusterBriefPrompt.Build(
                result.CompanySymbol, result.AsOfDate, mapped, isReduce: true);
            return await _gemini.SummarizeClusterAsync(reducePrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cluster brief failed; thread keeps labels only");
            return null;
        }
    }

    private static bool IsFromSource(NewsArticle article, string newsSource) =>
        NewsSource.ForSelection(newsSource).MatchesLabel(article.Source);
}
