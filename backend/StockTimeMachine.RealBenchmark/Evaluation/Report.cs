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

// Company-level weighting evidence for BBM: AUC under each weight scheme with
// company-cluster bootstrap intervals, plus paired bootstrap intervals for the
// AUC differences. A difference is only evidence when its interval excludes 0.
public sealed record WeightingComparisonRow(
    string Dataset,
    string Scope,
    int Pairs,
    int Positives,
    int Clusters,
    double AucArticles,
    double AucArticlesLow,
    double AucArticlesHigh,
    double AucSqrt,
    double AucSqrtLow,
    double AucSqrtHigh,
    double AucEqual,
    double AucEqualLow,
    double AucEqualHigh,
    double DeltaSqrt,
    double DeltaSqrtLow,
    double DeltaSqrtHigh,
    bool SqrtSignificant,
    double DeltaEqual,
    double DeltaEqualLow,
    double DeltaEqualHigh,
    bool EqualSignificant,
    double SpearmanArticlesVsSqrt,
    double SpearmanArticlesVsEqual);

// Effect of duplicate mass on BBM under each weight scheme. Inflation is
// score(after duplicate augmentation) - score(before); a scheme that resists
// duplicates keeps it near zero without losing rank agreement.
// One pre-registered BBM design variant compared with the production BBM on
// the same company pairs. Delta intervals are paired company-cluster
// bootstraps, so a variant is only accepted when its interval excludes zero.
public sealed record BbmAblationRow(
    string Dataset,
    string Variant,
    int Pairs,
    int Positives,
    int Clusters,
    double Auc,
    double AucLow,
    double AucHigh,
    double DeltaVsBaseline,
    double DeltaLow,
    double DeltaHigh,
    bool Significant,
    double SpearmanVsBaseline);

public sealed record DuplicateInjectionRow(
    string Dataset,
    string Scheme,
    string Experiment,
    int Pairs,
    int Positives,
    double MeanInflationPositive,
    double MeanInflationNegative,
    double MeanAbsInflation,
    double SpearmanWithBaseline,
    double AucBaseline,
    double AucWithInjected);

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
    double MinimumDetectableDiff,
    // Paired company-cluster bootstrap interval for the AUC difference and
    // whether it excludes zero. Optional so older report readers still parse.
    double AucDiffLow = double.NaN,
    double AucDiffHigh = double.NaN,
    bool Significant = false,
    int Clusters = 0,
    int Resamples = 0,
    // AucDiff relative to the second mechanism's AUC (A - B over B).
    double RelativeDiff = double.NaN);

// Influence of individual companies on a paired AUC contrast: the difference
// recomputed with every pair touching that company removed.
public sealed record JackknifeRow(
    string Dataset,
    string Level,
    string Contrast,
    int Companies,
    double FullDiff,
    double MinDiff,
    double MaxDiff,
    int SignFlips,
    string MostInfluentialCompany,
    double MostInfluentialDiff);

// Company-pair AUC after capping each company at `cap` articles (repeated
// deterministic subsamples), to test whether a mechanism only wins because it
// sees very different narrative set sizes.
public sealed record SizeControlledRow(
    string Dataset,
    int Cap,
    string Mechanism,
    int Pairs,
    double MeanAuc,
    double SdAuc,
    double DeltaVsBbm);

// Company-pair AUC grouped by how much the two companies' event-type
// vocabularies overlap, independent of the binary similarity label.
public sealed record NarrativeCategoryRow(
    string Dataset,
    string Category,
    string Mechanism,
    int Pairs,
    int Positives,
    double Auc);

// Company-pair AUC stratified by how unequal the two companies' article
// counts are.
public sealed record ArticleCountStratumRow(
    string Dataset,
    string Stratum,
    string Mechanism,
    int Pairs,
    int Positives,
    double Auc,
    double MeanMinArticles,
    double MeanMaxArticles);

// Company-level AUC under alternative ground-truth label definitions, to show
// whether a mechanism ranking is an artifact of one threshold.
public sealed record LabelSensitivityRow(
    string Dataset,
    string Definition,
    string Mechanism,
    int Pairs,
    int Positives,
    double Auc,
    int Rank);

// Company-pair AUC and mean score by temporal distance between the two
// companies' articles (dated datasets only).
public sealed record TemporalRow(
    string Dataset,
    string Bucket,
    string Mechanism,
    int Pairs,
    int Positives,
    double Auc,
    double MeanScore);

// Cosine between embeddings of articles the duplicate detector considers the
// same text. Identical text should embed identically; the spread is the
// measured embedding noise floor.
public sealed record EmbeddingNoiseRow(
    string Dataset,
    int DuplicateGroups,
    int Comparisons,
    double MeanCosine,
    double MinCosine);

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
    IReadOnlyList<CompositionRow>? Composition = null,
    IReadOnlyList<JackknifeRow>? Jackknife = null,
    IReadOnlyList<SizeControlledRow>? SizeControlled = null,
    IReadOnlyList<ArticleCountStratumRow>? ArticleCountStrata = null,
    IReadOnlyList<LabelSensitivityRow>? LabelSensitivity = null,
    IReadOnlyList<TemporalRow>? Temporal = null,
    IReadOnlyList<EmbeddingNoiseRow>? EmbeddingNoise = null,
    IReadOnlyList<NarrativeCategoryRow>? NarrativeCategories = null,
    IReadOnlyList<WeightingComparisonRow>? WeightingComparison = null,
    IReadOnlyList<DuplicateInjectionRow>? DuplicateInjection = null,
    IReadOnlyList<BbmAblationRow>? BbmAblations = null);
