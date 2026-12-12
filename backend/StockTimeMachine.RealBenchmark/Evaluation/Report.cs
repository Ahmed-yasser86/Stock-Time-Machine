namespace StockTimeMachine.RealBenchmark;

public sealed record EmbeddingRunStats(
    string Model,
    string Revision,
    long Chunks,
    long Requests,
    long CacheHits,
    double EstimatedTokens,
    double EstimatedUsd,
    int Articles,
    string GeneratedAtUtc,
    int Dimensions = 0,
    int BatchSize = 0,
    string Note = "");

public sealed record MechanismMetric(
    string Mechanism,
    string Dataset,
    string Level,
    string Split,
    string Weighting,
    int Pairs,
    int Positives,
    double Auc,
    double AucLow,
    double AucHigh,
    double AveragePrecision,
    double SpearmanGrade,
    double Threshold,
    double Precision,
    double Recall,
    double F1,
    // Conservative independent-unit count for clustered inference: distinct
    // companies contributing to the pairs. It is not a variance-based ESS.
    int Clusters = 0,
    double EffectiveN = 0);

// Measured dataset composition, used to explain why the embedding space
// clusters by company for one source and by event for the other.
public sealed record CompositionRow(
    string Dataset,
    int Articles,
    int Companies,
    int SingleArticleCompanies,
    double MedianArticlesPerCompany,
    int MaxArticlesPerCompany,
    int EventTypes,
    int EventSubtypes,
    double MeanEventsPerArticle,
    double MeanTextChars,
    int DatedArticles);

public sealed record CategoryScore(
    string Mechanism,
    string Dataset,
    PairCategory Category,
    int Pairs,
    double MeanScore,
    double MedianScore);

public sealed record ClusteringRow(
    string Mechanism,
    string Dataset,
    string Reference,
    int Units,
    int ReferenceClusters,
    double Ari,
    double Nmi);

public sealed record ArticleClusteringRow(
    string Dataset,
    string Reference,
    int Articles,
    int PredictedClusters,
    int ReferenceClusters,
    double Ari,
    double Nmi);

public sealed record DuplicateRow(
    string Mechanism,
    string Dataset,
    double AucAll,
    double AucWithoutDuplicates,
    double Delta,
    int DuplicatePairs,
    double MeanDuplicateScore,
    double MeanEquivalentNonDuplicateScore);

public sealed record WeightingRow(
    string Mechanism,
    string Dataset,
    double SpearmanArticlesVsSqrt,
    double AucArticles,
    double AucSqrt,
    double DeltaAuc);

public sealed record StressRow(
    string Mechanism,
    string Dataset,
    string Experiment,
    int Pairs,
    double MeanDelta,
    double MeanAbsDelta,
    double Spearman,
    double MeanScore,
    double Auc);

public sealed record PowerRow(
    string Dataset,
    string Level,
    string Contrast,
    int Pairs,
    double AucA,
    double AucB,
    double AucDiff,
    double SeDiff,
    double MinimumDetectableDiff);

public sealed record IdentityDiagnosticRow(
    string Dataset,
    string Mechanism,
    int Pairs,
    int Positives,
    double Auc);

public sealed record SplitInventory(
    string Dataset,
    string Split,
    int Units,
    int Pairs,
    int Positives,
    IReadOnlyDictionary<string, int> ByCategory);

public sealed record BenchmarkReport(
    string GeneratedAtUtc,
    string Seed,
    string EmbeddingModel,
    string EmbeddingRevision,
    long EmbeddingChunks,
    long EmbeddingRequests,
    long EmbeddingCacheHits,
    double EstimatedTokens,
    double EstimatedUsd,
    int EmbeddingDimensions,
    int EmbeddingBatchSize,
    int Articles,
    int Units,
    int Pairs,
    IReadOnlyList<SplitInventory> Splits,
    IReadOnlyList<MechanismMetric> Metrics,
    IReadOnlyList<CategoryScore> Categories,
    IReadOnlyList<ClusteringRow> UnitClustering,
    IReadOnlyList<ArticleClusteringRow> ArticleClustering,
    IReadOnlyList<DuplicateRow> Duplicates,
    IReadOnlyList<WeightingRow> Weighting,
    IReadOnlyList<StressRow> Stress,
    IReadOnlyList<PowerRow> Power,
    IReadOnlyList<IdentityDiagnosticRow> IdentityDiagnostic,
    IReadOnlyList<string> Notes,
    IReadOnlyList<CompositionRow>? Composition = null);
