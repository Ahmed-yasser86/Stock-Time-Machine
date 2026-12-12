using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

public class HypeResemblanceService : IHypeResemblanceService
{
    // Same discovery gate as compare/threads: below this max article-pair
    // cosine, pairs are vocabulary coincidence, not resemblance worth showing.
    // This is candidate retrieval only; the full-set join is ranked by
    // BestMatch (BBM), never by this value.
    private const double SimilarityThreshold = 0.70;
    // MaxResults ranks the displayed matches (top-5 by score, disclosed in
    // the UI as the top matches) — the join itself always scans the complete
    // candidate sets on every layer.
    private const int MaxResults = 5;
    // Degraded-mode bound only (reason: the in-memory fallback path does DB
    // vector reads per row; under a Qdrant outage the page must stay fast).
    // The primary vector path below is uncapped.
    // Public so the controller can hand the service exactly the bounded slice
    // it would have taken from a fully loaded registry.
    public const int MaxLibraryCases = 100;
    // Self-exclusion window: same-symbol cases this close share most of their
    // pre-peak window (and near-duplicate wire copies), so joins saturate at
    // 1.00 by construction. Resemblance must compare distinct events only.
    private const int SelfExclusionDays = 30;

    // ANN ranks candidates; the join math stays local (same threshold, same
    // exclusions) so Qdrant extends the in-memory path instead of replacing
    // its semantics. Any vector-store failure falls back to the in-memory
    // join below — never an error, never a stall.
    // Every trigger article queries (no count cap): ANN lookups are
    // millisecond-cheap and the per-vector TopK below bounds payload size.
    private const int VectorQueryTopK = 10;
    // Measured thresholds (124-case distribution with filing dims live:
    // min 0.547, p25 0.845, median 0.898, p75 0.951, max 0.985): hybrid 0.85
    // keeps everything at/above p25; structural 0.85 admits same-pattern
    // matches whose news topics legitimately differ. Uniform cut, measured
    // basis — not a guess.
    private const double HybridThreshold = 0.85;
    private const double StructuralThreshold = 0.85;
    private const int PatternTopK = 10;
    private const int NarrativeTopK = 10;
    // Merge policy: strong (both queries agree) first, structural-only
    // second, hybrid-only third — then thread-level narrative fills what
    // remains. Pattern still leads, but can no longer starve the narrative
    // layer (the pre-cap behavior hid it entirely).
    private const int PatternLeadSlots = 3;

    private readonly IAiCacheRepository _aiCache;
    private readonly IFilingRepository _filings;
    private readonly IGeminiClient _gemini;
    private readonly IVectorReader _vectors;
    private readonly ILogger<HypeResemblanceService> _logger;
    // Per-request memo: article embeddings are immutable rows and one case's
    // signals overlap heavily in trigger articles. The service is scoped, so
    // caching here removes duplicate batch reads for the life of one request
    // (a null entry records an id with no cached vector, so it is not re-read).
    private readonly Dictionary<(string ArticleId, string Model), IReadOnlyList<float>?> _vectorMemo = new();

    public HypeResemblanceService(
        IAiCacheRepository aiCache,
        IFilingRepository filings,
        IGeminiClient gemini,
        IVectorReader vectors,
        ILogger<HypeResemblanceService> logger)
    {
        _aiCache = aiCache;
        _filings = filings;
        _gemini = gemini;
        _vectors = vectors;
        _logger = logger;
    }

    public async Task<IReadOnlyList<HypeCaseResemblance>> FindResemblingAsync(
        HypeCaseDetail current,
        IReadOnlyList<string> triggerArticleIds,
        IReadOnlyList<HypeCase> library,
        CancellationToken ct = default)
    {
        var empty = Array.Empty<HypeCaseResemblance>();
        if (current is null)
            return empty;
        if (!_gemini.IsEnabled)
            return empty;
        var model = _gemini.EmbeddingModel;
        if (string.IsNullOrWhiteSpace(model))
            return empty;

        // Trigger threads when the signal has a thread basis, else the
        // qualified pre-peak set (volume/sentiment signals carry no
        // articles). Same qualified set the indexer pools, so query and
        // indexed means always agree.
        var wanted = triggerArticleIds.Count > 0
            ? triggerArticleIds
            : HypeCaseProjection.QualifiedArticleIds(current).ToList();
        // No take: every trigger article loads its cached vector (indexed PK
        // reads). The per-vector TopK below — not the article count — is what
        // bounds ANN payload size.
        var currentVectors = await LoadCachedAsync(wanted.ToList(), model, ct);
        if (currentVectors.Count == 0)
            return empty;

        // Dual-query retrieval (Phase 4): structural-dominant signals query
        // BOTH the structural collection (pattern regardless of news topic)
        // and the hybrid collection (pattern + similar content); other
        // signals use the hybrid query only. Thread-level narrative fills
        // the remainder. Exclusions apply to every layer.
        var matches = HypeSignals.Evaluate(current);
        var structuralDominant = matches.Any(m =>
            HypeResemblanceKinds.StructuralSignals.Contains(m.SignalId));
        var structuralHits = structuralDominant
            ? await MatchStructuralAsync(current, matches, ct)
            : new List<HypeCaseResemblance>();
        var hybridHits = await MatchPatternsAsync(current, currentVectors, matches, ct);
        var narrativeHits = await JoinViaVectorStoreAsync(current, currentVectors, model, library, ct)
            ?? await JoinInMemoryAsync(current, currentVectors, model, library, ct);
        var byId = new Dictionary<string, HypeCaseResemblance>(StringComparer.Ordinal);
        // Both queries agree → strong, ranked first.
        foreach (var hit in structuralHits)
        {
            var hybrid = hybridHits.FirstOrDefault(h => h.CaseId == hit.CaseId);
            if (hybrid is not null)
                byId[hit.CaseId] = hit with
                {
                    Similarity = ReportSimilarity(Math.Max(hit.Similarity, hybrid.Similarity)),
                    // Strong is a single-vector agreement between the two
                    // queries, not a set-to-set match: no best match is claimed.
                    BestMatch = null,
                    Kind = HypeResemblanceKinds.Strong,
                };
        }
        var strong = byId.Values.OrderByDescending(h => h.Similarity).ToList();
        var structuralOnly = structuralHits.Where(h => !byId.ContainsKey(h.CaseId)).ToList();
        foreach (var hit in structuralOnly)
            byId[hit.CaseId] = hit with { Kind = HypeResemblanceKinds.Pattern };
        var hybridOnly = hybridHits.Where(h => !byId.ContainsKey(h.CaseId)).ToList();
        foreach (var hit in hybridOnly.Concat(narrativeHits))
        {
            if (byId.ContainsKey(hit.CaseId))
                continue;
            byId[hit.CaseId] = hit.Kind == HypeResemblanceKinds.Pattern
                ? hit with { Kind = HypeResemblanceKinds.Narrative }
                : hit;
        }
        // Strong → structural-only → hybrid/narrative. Strong and
        // structural-only stay ordered by pair similarity; the narrative group
        // is ordered by best match (which equals the pair similarity on the
        // single-vector paths). Pattern still leads overall via the structural
        // cap.
        var merged = strong
            .Concat(structuralOnly.OrderByDescending(h => h.Similarity).Take(PatternLeadSlots))
            .Concat(byId.Values.Where(h => h.Kind == HypeResemblanceKinds.Narrative)
                .OrderByDescending(h => h.BestMatch)
                .ThenByDescending(h => h.Similarity))
            .Take(MaxResults)
            .ToList();
        // Source provenance: vector payloads carry symbol/peak only, so
        // stamp each hit from its registry row. Hits without a row keep ""
        // (unknown — the DTO renders no badge rather than a wrong source).
        var sourceById = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in library)
        {
            if (!string.IsNullOrWhiteSpace(row.NewsSource))
                sourceById[row.Id] = row.NewsSource;
        }
        foreach (var hit in merged)
        {
            hit.EmbeddingModel = model;
            if (sourceById.TryGetValue(hit.CaseId, out var source))
                hit.NewsSource = source;
        }
        // No hindsight (Issue 1): resemblance may only recall peaks no
        // later than the current one. The bound comes from the current
        // case itself, so every retrieval path (structural, hybrid,
        // narrative, in-memory) is covered by this single drop.
        return merged.Where(h => h.PeakDate <= current.PeakDate).ToList();
    }

    private async Task<IReadOnlyList<HypeCaseResemblance>> MatchStructuralAsync(
        HypeCaseDetail current,
        IReadOnlyList<HypeSignalMatch> matches,
        CancellationToken ct)
    {
        var empty = Array.Empty<HypeCaseResemblance>();
        try
        {
            if (!await _vectors.IsAvailableAsync(ct))
                return empty;
            var filingInputs = await LoadFilingInputsAsync(current, ct);
            var query = HypeCaseVector.BuildStructural(current, matches, filingInputs);
            if (query.All(x => x == 0))
                return empty;
            var hits = await _vectors.SearchStructuralAsync(query, PatternTopK, ct);
            var scored = new List<HypeCaseResemblance>();
            foreach (var hit in hits)
            {
                if (string.Equals(hit.CaseId,
                        current.CompanySymbol + ":" + current.PeakDate.ToString("yyyy-MM-dd"),
                        StringComparison.Ordinal))
                    continue;
                if (Excluded(current, hit.Symbol, hit.PeakDate))
                    continue;
                var sim = EmbeddingClustering.Cosine(query, hit.Vector);
                if (sim >= StructuralThreshold)
                    scored.Add(new HypeCaseResemblance
                    {
                        CaseId = hit.CaseId,
                        Symbol = hit.Symbol,
                        PeakDate = hit.PeakDate,
                        Similarity = ReportSimilarity(sim),
                        // One vector per side on this path: no set-to-set
                        // score exists, so no best match is reported.
                        BestMatch = null,
                        Kind = HypeResemblanceKinds.Pattern,
                    });
            }
            return scored.OrderByDescending(h => h.Similarity).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Structural match failed; continuing with hybrid matches");
            return empty;
        }
    }

    private async Task<IReadOnlyList<HypeCaseVector.FilingVectorInput>> LoadFilingInputsAsync(
        HypeCaseDetail detail, CancellationToken ct)
    {
        var inputs = new List<HypeCaseVector.FilingVectorInput>();
        // No take (reason: same as indexer — every stored summary shapes
        // the query vector). One key-set read for the whole filing list.
        // Same legacy fallback as indexer/briefs: derive from directory URL
        // when the frozen row predates accession storage.
        var accessions = detail.Evidence.Filings
            .Select(f => string.IsNullOrWhiteSpace(f.AccessionNumber)
                ? HypeFilingService.DeriveAccessionNumber(f.Url)
                : f.AccessionNumber)
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .ToList();
        if (accessions.Count == 0)
            return inputs;
        IReadOnlyDictionary<string, FilingSummaryRecord> rows;
        try
        {
            rows = await _filings.GetFilingSummaries(accessions, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Structural filing batch read failed; contributing no filing dims");
            return inputs;
        }
        foreach (var accession in accessions)
        {
            if (rows.TryGetValue(accession, out var row))
                inputs.Add(HypeCaseVector.FromRecord(row, row.StructuredJson));
        }
        return inputs;
    }

    private async Task<IReadOnlyList<HypeCaseResemblance>> MatchPatternsAsync(
        HypeCaseDetail current,
        List<(string Id, IReadOnlyList<float> Vector)> currentVectors,
        IReadOnlyList<HypeSignalMatch> matches,
        CancellationToken ct)
    {
        return await MatchHybridAsync(current, currentVectors, matches, ct);
    }

    private async Task<IReadOnlyList<HypeCaseResemblance>> MatchHybridAsync(
        HypeCaseDetail current,
        List<(string Id, IReadOnlyList<float> Vector)> currentVectors,
        IReadOnlyList<HypeSignalMatch> matches,
        CancellationToken ct)
    {
        var empty = Array.Empty<HypeCaseResemblance>();
        try
        {
            if (!await _vectors.IsAvailableAsync(ct))
                return empty;
            var mean = HypeCaseVector.MeanPool(currentVectors.Select(v => v.Vector).ToList());
            var filingInputs = await LoadFilingInputsAsync(current, ct);
            var query = HypeCaseVector.Build(current, matches, mean, filingInputs);
            if (query.All(x => x == 0))
                return empty;
            var hits = await _vectors.SearchCasesAsync(query, PatternTopK, ct);
            var scored = new List<HypeCaseResemblance>();
            foreach (var hit in hits)
            {
                if (string.Equals(hit.CaseId,
                        current.CompanySymbol + ":" + current.PeakDate.ToString("yyyy-MM-dd"),
                        StringComparison.Ordinal))
                    continue;
                if (Excluded(current, hit.Symbol, hit.PeakDate))
                    continue;
                var sim = EmbeddingClustering.Cosine(query, hit.Vector);
                if (sim >= HybridThreshold)
                    scored.Add(new HypeCaseResemblance
                    {
                        CaseId = hit.CaseId,
                        Symbol = hit.Symbol,
                        PeakDate = hit.PeakDate,
                        Similarity = ReportSimilarity(sim),
                        // One vector per side on this path: no set-to-set
                        // score exists, so no best match is reported.
                        BestMatch = null,
                        Kind = HypeResemblanceKinds.Pattern,
                    });
            }
            return scored.OrderByDescending(h => h.Similarity).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Pattern match failed; continuing with narrative matches");
            return empty;
        }
    }

    private async Task<IReadOnlyList<HypeCaseResemblance>> JoinInMemoryAsync(
        HypeCaseDetail current,
        List<(string Id, IReadOnlyList<float> Vector)> currentVectors,
        string model,
        IReadOnlyList<HypeCase> library,
        CancellationToken ct)
    {
        var scored = new List<HypeCaseResemblance>();
        foreach (var row in library.Take(MaxLibraryCases))
        {
            if (row.Id == current.CompanySymbol + ":" + current.PeakDate.ToString("yyyy-MM-dd"))
                continue;
            if (Excluded(current, row.CompanySymbol, row.PeakDate))
                continue;
            var detail = HypeCaseLibrary.TryReadDetail(row);
            if (detail is null)
                continue;
            var ids = detail.PrePeakThreads.SelectMany(t => t.ArticleIds).Distinct().ToList();
            if (ids.Count == 0)
                continue;
            var vectors = await LoadCachedAsync(ids, model, ct);
            if (vectors.Count == 0)
                continue;
            // Same-article pairs (overlapping investigation windows share
            // cached rows) join at 1.0 by construction and prove nothing:
            // resemblance must come from distinct articles only. The keyed
            // units let the best-match pass apply that rule to every pair.
            var best = 0.0;
            foreach (var (aId, a) in currentVectors)
                foreach (var (bId, b) in vectors)
                {
                    if (string.Equals(aId, bId, StringComparison.Ordinal))
                        continue;
                    best = Math.Max(best, EmbeddingClustering.Cosine(a, b));
                }
            // The max article-pair cosine stays the candidate-retrieval gate
            // (the ANN path applies the same one); BBM ranks the full-set join
            // so one hot article cannot outrank a case whose narratives are
            // actually covered.
            if (best < SimilarityThreshold)
                continue;
            var match = NarrativeBestMatch.Compare(
                Units(currentVectors), Units(vectors));
            scored.Add(new HypeCaseResemblance
            {
                CaseId = row.Id,
                Symbol = row.CompanySymbol,
                PeakDate = row.PeakDate,
                Similarity = ReportSimilarity(best),
                BestMatch = ReportSimilarity(match.Overall),
            });
        }
        return scored
            .OrderByDescending(s => s.BestMatch)
            .ThenByDescending(s => s.Similarity)
            .Take(MaxResults)
            .ToList();
    }

    // Cached article vectors as narrative units, keyed by article id so the
    // same cached row on both sides can never match itself.
    private static IReadOnlyList<NarrativeUnit> Units(
        IEnumerable<(string Id, IReadOnlyList<float> Vector)> vectors) =>
        vectors
            .Where(v => v.Vector is { Count: > 0 })
            .Select(v => new NarrativeUnit(
                v.Vector.Select(x => (double)x).ToArray(), 1, v.Id))
            .ToList();

    public async Task<float[]?> BuildCaseQueryAsync(HypeCaseDetail detail, CancellationToken ct = default)
    {
        if (detail is null || !_gemini.IsEnabled)
            return null;
        var model = _gemini.EmbeddingModel;
        if (string.IsNullOrWhiteSpace(model))
            return null;
        var ids = HypeCaseProjection.QualifiedArticleIds(detail).ToList();
        var vectors = await LoadCachedAsync(ids, model, ct);
        var mean = HypeCaseVector.MeanPool(vectors.Select(v => v.Vector).ToList());
        // Same inputs as the live hybrid path (structural + content mean +
        // filing dims) so the distribution endpoint measures what matching
        // actually scores.
        var filingInputs = await LoadFilingInputsAsync(detail, ct);
        var built = HypeCaseVector.Build(detail, HypeSignals.Evaluate(detail), mean, filingInputs);
        return built.Any(x => x != 0) ? built : null;
    }

    // Null = vector store unavailable/failed: caller runs the in-memory join.
    // The ANN query is candidate retrieval only: retrieved cases are re-scored
    // with bidirectional best match over their complete cached article sets, so
    // the single-vector cosine is never reported as a best match.
    private async Task<IReadOnlyList<HypeCaseResemblance>?> JoinViaVectorStoreAsync(
        HypeCaseDetail current,
        List<(string Id, IReadOnlyList<float> Vector)> currentVectors,
        string model,
        IReadOnlyList<HypeCase> library,
        CancellationToken ct)
    {
        try
        {
            if (!await _vectors.IsAvailableAsync(ct))
                return null;
            var bestByCase = new Dictionary<string, (HypeCaseResemblance Hit, double Best)>(StringComparer.Ordinal);
            foreach (var (aId, a) in currentVectors)
            {
                var hits = await _vectors.SearchAsync(a.ToArray(), VectorQueryTopK, ct);
                foreach (var hit in hits)
                {
                    if (string.Equals(aId, hit.Id, StringComparison.Ordinal))
                        continue;
                    if (!Excluded(current, hit.Symbol, hit.PeakDate))
                    {
                        var sim = EmbeddingClustering.Cosine(a, hit.Vector);
                        if (sim >= SimilarityThreshold &&
                            (!bestByCase.TryGetValue(hit.CaseId, out var prev) || sim > prev.Best))
                            bestByCase[hit.CaseId] = (new HypeCaseResemblance
                            {
                                CaseId = hit.CaseId,
                                Symbol = hit.Symbol,
                                PeakDate = hit.PeakDate,
                                Similarity = ReportSimilarity(sim),
                                BestMatch = null,
                            }, sim);
                    }
                }
            }
            var libraryById = library
                .GroupBy(r => r.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var results = new List<HypeCaseResemblance>();
            foreach (var candidate in bestByCase.Values.OrderByDescending(v => v.Best).Take(MaxResults * 2))
            {
                var hit = candidate.Hit;
                if (libraryById.TryGetValue(hit.CaseId, out var row)
                    && HypeCaseLibrary.TryReadDetail(row) is { } detail)
                {
                    var ids = detail.PrePeakThreads.SelectMany(t => t.ArticleIds).Distinct(StringComparer.Ordinal).ToList();
                    var vectors = await LoadCachedAsync(ids, model, ct);
                    if (vectors.Count > 0)
                    {
                        var match = NarrativeBestMatch.Compare(Units(currentVectors), Units(vectors));
                        hit = hit with { BestMatch = ReportSimilarity(match.Overall) };
                    }
                }
                results.Add(hit);
            }
            return results
                .OrderByDescending(h => h.BestMatch.HasValue)
                .ThenByDescending(h => h.BestMatch ?? 0)
                .ThenByDescending(h => h.Similarity)
                .Take(MaxResults)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vector-store resemblance failed; falling back to in-memory join");
            return null;
        }
    }

    // Display clamp: 0.9995+ would print as "1.00". Exact 1.00 is reserved
    // for byte-identical vectors (already excluded as same-article pairs),
    // so anything reaching the ceiling displays capped, honestly.
    private static double ReportSimilarity(double sim) =>
        sim >= 1.0 ? 0.999 : Math.Min(Math.Round(sim, 3), 0.999);

    private bool Excluded(HypeCaseDetail current, string symbol, DateOnly peakDate)
    {
        if (string.Equals(symbol, current.CompanySymbol, StringComparison.OrdinalIgnoreCase) &&
            Math.Abs(peakDate.DayNumber - current.PeakDate.DayNumber) <= SelfExclusionDays)
            return true;
        return false;
    }

    // Cache-only: a missing vector is skipped, never embedded on demand
    // (resemblance must not spend quota or stall the page). Ids ride along
    // so same-article pairs can be excluded from the join. Reads are memoized
    // per request: only ids not seen yet are fetched.
    private async Task<List<(string Id, IReadOnlyList<float> Vector)>> LoadCachedAsync(
        IReadOnlyList<string> ids, string model, CancellationToken ct)
    {
        var vectors = new List<(string, IReadOnlyList<float>)>();
        var missing = ids
            .Where(id => !_vectorMemo.ContainsKey((id, model)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (missing.Count > 0)
        {
            // One key-set read for the whole id set (was one round-trip each).
            IReadOnlyDictionary<string, ArticleEmbedding> cached;
            try
            {
                cached = await _aiCache.GetEmbeddings(missing, model, ct);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Resemblance cache read failed; treating the set as uncached");
                return vectors;
            }
            foreach (var id in missing)
                _vectorMemo[(id, model)] = ReadVector(id, cached);
        }
        foreach (var id in ids)
        {
            if (_vectorMemo.TryGetValue((id, model), out var vec) && vec is not null)
                vectors.Add((id, vec));
        }
        return vectors;
    }

    private IReadOnlyList<float>? ReadVector(string id, IReadOnlyDictionary<string, ArticleEmbedding> cached)
    {
        if (!cached.TryGetValue(id, out var row) || string.IsNullOrWhiteSpace(row.VectorJson))
            return null;
        try
        {
            var vec = JsonSerializer.Deserialize<float[]>(row.VectorJson);
            return vec is { Length: > 0 } ? vec : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Resemblance cached vector unreadable for {Article}", id);
            return null;
        }
    }
}
