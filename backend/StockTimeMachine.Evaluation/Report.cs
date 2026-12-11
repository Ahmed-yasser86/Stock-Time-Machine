namespace StockTimeMachine.Evaluation;

// Serializable shape of the study. Optional values are nullable rather than
// NaN so the JSON stays valid and "not defined" is explicit.
public sealed record AccuracyRow(
    string Mechanism, string Scenario, int Pairs, int Positives,
    double? Auc, double? AucLow, double? AucHigh, double? AveragePrecision, double? SpearmanWithTruth);

public sealed record CalibrationRow(
    string Mechanism, int Pairs, int Permutations,
    double Brier, double Ece, double KsDistance, double KsPValue,
    double FalsePositiveRate05, int Discoveries, int TrueDiscoveries, double RealizedFdr,
    double MedianZPositive, double MedianZNull,
    double MedianPValuePositive, double MedianAnalyticPValuePositive, int DegenerateNulls);

public sealed record InvarianceRow(
    string Mechanism, double PermutationMaxDelta, double SplitMergeMedianDelta,
    double AppendedNoiseMedianDelta, double ReassignmentMedianDelta, double WeightSchemeSpearman);

public sealed record StabilityRow(
    string Mechanism, double SubSampleSpearman, double DropClusterSpearman, double ReassignSpearman);

public sealed record CostPoint(int Clusters, double Microseconds);

public sealed record CostRow(string Mechanism, IReadOnlyList<CostPoint> Points, double LogLogSlope);

public sealed record EdgeRow(
    string Case, string Mechanism, double Overall, double? Shared, double? Specific);

public sealed record RankRow(
    string Case, string Mechanism, int Rank, int Candidates, double TrueScore, double BestOtherScore);

public sealed record RealRow(string Mechanism, string Analysis, int Pairs, double Value, double Low, double High);

public sealed record SensitivityRow(
    string Mechanism, string Parameter, double Value,
    double PooledAuc, double PooledSpearman, double OneMatchingNarrative, double BroadVsDistinct);

public sealed record RankStabilityRow(
    string Metric, int Resamples, double MedianKendallTau, double P05KendallTau);

public sealed record CorpusSummary(
    int Articles, int Symbols, int CrossSymbolNearDuplicates, IReadOnlyList<string> ClusterCounts);

public sealed record StudyReport(
    int Permutations,
    int BootstrapResamples,
    ulong Seed,
    IReadOnlyList<AccuracyRow> Accuracy,
    IReadOnlyList<CalibrationRow> Calibration,
    IReadOnlyList<InvarianceRow> Invariance,
    IReadOnlyList<StabilityRow> Stability,
    IReadOnlyList<CostRow> Cost,
    IReadOnlyList<SensitivityRow> Sensitivity,
    IReadOnlyList<RankStabilityRow> RankStability,
    IReadOnlyList<EdgeRow> EdgeCases,
    IReadOnlyList<RankRow> Ranks,
    CorpusSummary? RealCorpus,
    IReadOnlyList<RealRow> RealData,
    IReadOnlyList<string> Notes);
