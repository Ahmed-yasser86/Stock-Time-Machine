namespace StockTimeMachine;

public class NewsCandidate
{
    public NewsArticle Article { get; set; } = new();
    public ArticleRelevance Relevance { get; set; } = new();
}

public class NarrativeTopicsResult
{
    public string CompanySymbol { get; set; } = "";
    public DateOnly AsOfDate { get; set; }
    public string NewsSource { get; set; } = NewsSources.Gdelt;
    public int ArticlesConsidered { get; set; }
    // Articles actually sent through relevance classification. Must equal
    // ArticlesConsidered — any gap means unevaluated input, which the
    // census invariant below would expose.
    public int ArticlesEvaluated { get; set; }
    public int ArticlesClustered { get; set; }
    // Actual gate output over the evaluated candidates: relevant admitted to
    // embeddings/threads/evidence; irrelevant and uncertain excluded (never
    // silent — the UI prints all three from these fields).
    public int RelevantCount { get; set; }
    public int IrrelevantCount { get; set; }
    public int UncertainCount { get; set; }
    public int ExpansionQueries { get; set; }
    public int ExpansionNew { get; set; }
    public int ExpansionRelevant { get; set; }
    public List<TopicCluster> Topics { get; set; } = new();
    // "gemini-embeddings" when the AI path held end to end, else
    // "tf-idf-fallback" — the UI prints whichever it was.
    public string ClusteringMethod { get; set; } = "tf-idf-fallback";
    // Exact embedding model that produced the vectors behind this result.
    // Empty on the TF-IDF path and when embeddings are disabled: an absent id
    // is the honest "no embedding model was used", never a guessed default.
    public string EmbeddingModel { get; set; } = "";
}

public interface INarrativeService
{
    // Window-level narrative threads from CACHED news only (no live provider
    // fetch; warmed automatically by snapshot/moves investigations). Empty
    // cache yields empty topics — an honest reflection of coverage.
    // AI path (Gemini embeddings + per-thread briefs) is attempted first when
    // configured; any failure degrades to the deterministic TF-IDF path.
    Task<NarrativeTopicsResult> GetTopics(string symbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null);

    // Uncertain candidates awaiting explicit user approval (cutoff-filtered,
    // highest confidence first). Approval/rejection flips the verdict with
    // USER provenance; approved rows enter the normal pipeline downstream.
    Task<IReadOnlyList<NewsCandidate>> GetCandidates(string symbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default);

    // Thread member inspection (traceability): resolves exact article ids
    // from the SAME cached read the clustering consumed — no re-clustering,
    // no similarity search, no approximation. Order follows the requested
    // ids; ids absent from cache are skipped and logged (the response
    // carries the requested count so shortfalls are visible, never silent).
    // Relevance metadata comes from stored verdicts only — nothing here
    // classifies, embeds, or spends quota.
    Task<IReadOnlyList<NewsCandidate>> GetThreadArticles(
        string symbol, DateOnly asOfDate, string? newsSource,
        IReadOnlyList<string> articleIds, CancellationToken ct = default);

    // Cross-pick shared-story brief: articles matching the shared terms across
    // the given symbols' caches, briefed as ONE story with per-article
    // citations. Never a joint verdict — the prompt bans cross-company
    // causation and pooled conclusions. Null when nothing matches or AI is off.
    Task<ClusterBrief?> BriefSharedThread(
        IReadOnlyList<string> symbols, DateOnly asOfDate, string? newsSource,
        IReadOnlyList<string> terms, CancellationToken ct = default);

    // Cross-pick thread similarity: per-symbol embedding clusters joined
    // thread-to-thread. Deterministic given the vectors; vectors themselves
    // are model-generated. Empty when AI is off.
    Task<CrossThreadResult> CrossThreadSimilarity(
        IReadOnlyList<string> symbols, DateOnly asOfDate, string? newsSource,
        CancellationToken ct = default);
}

// One surfaced cross-company candidate: two threads that may be related.
// The unit of comparison is the complete thread on each side — never a
// single representative article. Dimensions stay separate (no composite
// "shared narrative score"): cohesion says how tight each thread is,
// MeanSimilarity says how close the threads are on average, and BestMatch
// (bidirectional best match) is the narrative-similarity mechanism used for
// ranking. The max article-pair cosine is candidate retrieval only and is
// deliberately not exposed as a similarity.
public class CrossThreadPair
{
    public string ASymbol { get; set; } = "";
    // Longest member title: a human label, not the semantic identity.
    public string ATitle { get; set; } = "";
    public string BSymbol { get; set; } = "";
    public string BTitle { get; set; } = "";
    // Mean pairwise cosine over ALL cross pairs (thread-level closeness).
    public double MeanSimilarity { get; set; }
    // Bidirectional best match over the two threads' member sets: harmonic
    // mean of the directed best-match averages, so one hot article pair cannot
    // stand in for the threads as wholes. Shared is the matched member mass and
    // Specific the remainder. Ranked ahead of the raw mean.
    public double BestMatch { get; set; }
    public double BestMatchShared { get; set; }
    public double BestMatchSpecific { get; set; }
    // Mean internal pairwise cosine per thread; null on singletons.
    public double? CohesionA { get; set; }
    public double? CohesionB { get; set; }
    // Label-term intersection (deterministic "why", not proof).
    public List<string> SharedTerms { get; set; } = new();
    // Full membership for inspection (traceable ids + canonical URLs).
    public List<CrossThreadArticle> AMembers { get; set; } = new();
    public List<CrossThreadArticle> BMembers { get; set; } = new();
    // Multiplicity: raw p-value for this thread pair's max cosine under the
    // fitted null tail, the Benjamini-Hochberg adjusted value over every pair
    // tested in the comparison, and whether the adjusted value clears q=0.05.
    // FDR bounds the expected share of false discoveries among reported
    // pairs, not the chance that this particular pair is wrong.
    public double PValue { get; set; } = 1;
    public double AdjustedPValue { get; set; } = 1;
    public bool Significant { get; set; }
    // Per-dimension similarity contract (company, event, topical, and the
    // honest nulls). Null whenever the feature flags are off, so the default
    // payload is unchanged.
    public SimilarityContract? Dimensions { get; set; }
}

public class CrossThreadArticle
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public class CrossThreadResult
{
    public List<CrossThreadPair> Pairs { get; set; } = new();
    // Distinct-id pairs at/above the duplicate bar, excluded from ranking:
    // same wire story in both caches is one story twice, not a relationship.
    public int DuplicatePairsSkipped { get; set; }
    // m for the multiplicity control: every thread pair with at least one
    // distinct-article cross pair, counted before any display threshold.
    public int TestedPairs { get; set; }
    // Exact embedding model behind the vectors (empty when AI is disabled).
    public string EmbeddingModel { get; set; } = "";
}
