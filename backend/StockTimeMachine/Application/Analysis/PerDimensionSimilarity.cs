namespace StockTimeMachine;

// The production implementation of the per-dimension contract. It reports a
// vector, never one fused number:
//
//   company  lexical token overlap (+ metadata exact as a secondary)
//   event    symbolic family-set Jaccard (+ multiset, event-unit BBM)
//   topical  mean raw-embedding cosine
//   stance / negation / temporal / narrative  null with a reason
//
// The company/event/topical split is the research result applied: raw
// embeddings win topical relatedness, the symbolic family set wins event
// identity, and lexical overlap wins company identity. The unsupported
// dimensions stay unsupported because the shipped schema has no field for
// them - a cosine cannot measure stance, and no human narrative label exists.
public sealed class PerDimensionSimilarity : IPerDimensionSimilarity
{
    private readonly IEventFamilyExtractor _events;

    public PerDimensionSimilarity(IEventFamilyExtractor events)
    {
        _events = events;
    }

    public IReadOnlyList<SimilarityContract> Build(
        IReadOnlyList<ThreadSimilarityInput> pairs, bool includeEventLayer)
    {
        if (pairs is null || pairs.Count == 0)
            return Array.Empty<SimilarityContract>();

        var rows = pairs.Select(p => Score(p, includeEventLayer)).ToList();
        var company = Population(rows.Select(r => r.Company.Score));
        var events = Population(rows.Select(r => r.Event.Score));
        var topical = Population(rows.Select(r => r.Topical.Score));

        return rows.Select(r => new SimilarityContract(
            SimilarityContract.CurrentVersion,
            Finish(r.Company, company),
            Finish(r.Event, events),
            Finish(r.Topical, topical),
            Unsupported(SimilarityDimensions.Stance, "Stance",
                "the production article schema carries no stance field; an embedding cosine cannot measure it"),
            Unsupported(SimilarityDimensions.Negation, "Negation",
                "the production article schema carries no negation field; an embedding cosine cannot measure it"),
            Unsupported(SimilarityDimensions.Temporal, "Temporal status",
                "the production article schema carries no temporal-status field for a compared pair"),
            Unsupported(SimilarityDimensions.Narrative, "Narrative / framing",
                "no human narrative label exists and no framing view beat symbolic event matching; not shipped without labels")
        )).ToList();
    }

    private Row Score(ThreadSimilarityInput pair, bool includeEventLayer) =>
        new(Company(pair),
            includeEventLayer ? Event(pair) : EventDisabled(),
            Topical(pair));

    // Company identity: a lexical/topical detector, explicitly not semantics.
    // The directory match is metadata and is reported as a secondary value.
    private static Raw Company(ThreadSimilarityInput pair)
    {
        var a = Tokens(pair.A);
        var b = Tokens(pair.B);
        var union = new HashSet<string>(a, StringComparer.Ordinal);
        union.UnionWith(b);
        var intersection = a.Count(b.Contains);
        var score = union.Count == 0 ? 0 : (double)intersection / union.Count;
        var metadata = string.Equals(pair.ASymbol, pair.BSymbol, StringComparison.OrdinalIgnoreCase) ? 1.0 : 0.0;
        return new Raw(
            SimilarityDimensions.Company,
            score,
            "lexical_token_jaccard",
            new Dictionary<string, double> { ["metadata_exact"] = metadata },
            union.Count,
            a.Count > 0 && b.Count > 0 ? 1 : 0.5,
            "Company identity (lexical, explicitly not semantic)",
            "Token overlap between the two threads' text. The company-directory match is reported separately as metadata_exact. This is a lexical/topical detector, not a semantic identity claim.");
    }

    // Event identity: exact overlap of the closed family sets. Zero embedding
    // cost; BBM is the embedded companion, reported apart.
    private Raw Event(ThreadSimilarityInput pair)
    {
        var a = pair.A.Select(m => _events.Extract(m.Title, m.Description)).ToList();
        var b = pair.B.Select(m => _events.Extract(m.Title, m.Description)).ToList();
        var aSet = new HashSet<string>(a.SelectMany(s => s.Families), StringComparer.Ordinal);
        var bSet = new HashSet<string>(b.SelectMany(s => s.Families), StringComparer.Ordinal);
        var aCounts = MergeCounts(a);
        var bCounts = MergeCounts(b);
        var total = a.Count + b.Count;
        var covered = a.Count(s => s.Covered) + b.Count(s => s.Covered);
        var coverage = total == 0 ? 0 : (double)covered / total;

        if (aSet.Count == 0 && bSet.Count == 0)
            return new Raw(
                SimilarityDimensions.Event,
                null, "symbolic_family_jaccard",
                new Dictionary<string, double> { ["thread_bbm"] = pair.ThreadBbm },
                0, coverage, "Event identity (symbolic family set)",
                "No closed event family matched either thread, so there is nothing to compare.",
                "no event family matched");

        return new Raw(
            SimilarityDimensions.Event,
            EventFamilySet.Jaccard(aSet, bSet),
            "symbolic_family_jaccard",
            new Dictionary<string, double>
            {
                ["multiset_jaccard"] = EventFamilySet.MultisetJaccard(aCounts, bCounts),
                ["thread_bbm"] = pair.ThreadBbm,
            },
            aSet.Count + bSet.Count,
            coverage,
            "Event identity (symbolic family set)",
            "Exact overlap of the closed event-family sets extracted per article. thread_bbm is the existing bidirectional best match over the threads' raw embedding vectors, reported separately as the embedded companion; it is neither the primary event identity nor an event-unit score.");
    }

    private static Raw EventDisabled() => new(
        SimilarityDimensions.Event,
        null, "disabled", new Dictionary<string, double>(), 0, 0,
        "Event identity (symbolic family set)",
        "The symbolic event layer is disabled.",
        "Similarity:SymbolicEventLayer is off");

    // Topical relatedness: raw embeddings, the measured best topical view.
    private static Raw Topical(ThreadSimilarityInput pair)
    {
        if (pair.CrossCosines.Count == 0)
            return new Raw(
                SimilarityDimensions.Topical,
                null, "raw_embedding_mean_cosine", new Dictionary<string, double>(), 0, 0,
                "Topical relatedness (raw embedding)",
                "No distinct-id article pair connected the two threads.",
                "no distinct-id article pairs");

        return new Raw(
            SimilarityDimensions.Topical,
            pair.CrossCosines.Average(),
            "raw_embedding_mean_cosine",
            new Dictionary<string, double>(),
            pair.CrossCosines.Count,
            1,
            "Topical relatedness (raw embedding)",
            "Mean cosine over distinct-id article pairs. Raw embeddings are the best measured topical view; this is retrieval/discovery evidence, never proof of a shared narrative.");
    }

    private static DimensionScore Unsupported(string dimension, string label, string reason) => new(
        dimension, label, null, "unsupported", new Dictionary<string, double>(),
        0, 0, null, 0, reason, reason);

    // Mid-rank percentile: ties count half, so a binary or heavily tied score
    // does not read as a perfect rank. Null below two observations.
    private static DimensionScore Finish(Raw raw, IReadOnlyList<double> population)
    {
        double? percentile = null;
        if (raw.Score is { } score && population.Count >= 2)
        {
            var lo = LowerBound(population, score);
            var hi = UpperBound(population, score);
            percentile = (lo + 0.5 * (hi - lo)) / population.Count;
        }
        return new DimensionScore(
            raw.Dimension,
            raw.Label,
            raw.Score,
            raw.Primary,
            raw.Secondary,
            raw.N,
            raw.Coverage,
            percentile,
            population.Count,
            raw.Explanation,
            raw.Reason);
    }

    private static IReadOnlyList<double> Population(IEnumerable<double?> scores) =>
        scores.Where(s => s.HasValue).Select(s => s!.Value).OrderBy(s => s).ToList();

    private static HashSet<string> Tokens(IReadOnlyList<ThreadMember> members) =>
        new(members.SelectMany(m => TopicClustering.Tokenize($"{m.Title} {m.Description}")),
            StringComparer.Ordinal);

    private static Dictionary<string, int> MergeCounts(IEnumerable<EventFamilySet> sets)
    {
        var merged = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var set in sets)
            foreach (var (family, count) in set.Counts)
                merged[family] = merged.TryGetValue(family, out var c) ? c + count : count;
        return merged;
    }

    private static int LowerBound(IReadOnlyList<double> sorted, double value)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (sorted[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private static int UpperBound(IReadOnlyList<double> sorted, double value)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (sorted[mid] <= value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private sealed record Raw(
        string Dimension,
        double? Score,
        string Primary,
        IReadOnlyDictionary<string, double> Secondary,
        int N,
        double Coverage,
        string Label,
        string Explanation,
        string? Reason = null);

    private sealed record Row(Raw Company, Raw Event, Raw Topical);
}
