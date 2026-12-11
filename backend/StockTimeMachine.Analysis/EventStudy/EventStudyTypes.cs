namespace StockTimeMachine.Analysis.EventStudy;

// One externally verifiable dated disclosure. Anchors are outcomes: they are
// never derived from the platform's detector, score or narrative.
public enum AnchorKind
{
    SecFiling,
    Earnings,
}

public sealed record AnchorRecord(string Symbol, DateOnly Date, AnchorKind Kind, string SourceId);

// A candidate event on a company's trading grid. Index is the position of the
// event day in that company's price series.
public sealed record EventCandidate(string Symbol, DateOnly Date, int Index);

public sealed record PurgeOutcome(IReadOnlyList<EventCandidate> Kept, int Dropped);

public readonly record struct MarketModelFit(double Alpha, double Beta, double R2, double BetaStandardError);

public readonly record struct CarOutcome(
    bool Included,
    string Reason,
    double Car,
    int EstimationPairs,
    int EventMarketDays,
    double Alpha,
    double Beta,
    double R2)
{
    public static CarOutcome Excluded(string reason, int pairs = 0, int eventDays = 0) =>
        new(false, reason, 0, pairs, eventDays, 0, 0, 0);
}

// Frozen knobs. The defaults are the pre-registered values; a run that changes
// them is no longer confirmatory.
public sealed record EventStudyOptions
{
    public int EstimationStartOffset { get; init; } = MarketModelStudy.EstimationStartOffset;
    public int EstimationDays { get; init; } = MarketModelStudy.EstimationDays;
    public int GapDays { get; init; } = MarketModelStudy.GapDays;
    public int EventWindowStart { get; init; } = MarketModelStudy.EventWindowStart;
    public int EventWindowEnd { get; init; } = MarketModelStudy.EventWindowEnd;
    public int MinEstimationPairs { get; init; } = MarketModelStudy.MinEstimationPairs;
    public int MinEventBenchmarkDays { get; init; } = MarketModelStudy.MinEventBenchmarkDays;
    public int Permutations { get; init; } = 10_000;
    public int BootstrapResamples { get; init; } = 2_000;
    public ulong Seed { get; init; } = 20261211;
    public int VolatilityWindow { get; init; } = 20;
    public double VolatilityRatioLow { get; init; } = 0.8;
    public double VolatilityRatioHigh { get; init; } = 1.25;
    public int ControlAnchorExclusion { get; init; } = 10;
    public double Q { get; init; } = 0.05;

    public static EventStudyOptions Default { get; } = new();
}

public sealed record EventStudyInput(
    string Label,
    PriceSeries Market,
    IReadOnlyDictionary<string, PriceSeries> Stocks,
    IReadOnlyList<AnchorRecord> Anchors,
    IReadOnlyDictionary<(string Symbol, DateOnly Date), double> Scores,
    string MarketSource);

public sealed record CarSummary(int Count, double Mean, double Median, double SharePositive, double P25, double P75)
{
    public static CarSummary Empty { get; } = new(0, 0, 0, 0, 0, 0);
}

public sealed record CalibrationBin(
    int Index,
    int Count,
    double MeanScore,
    double? PositiveShare,
    double? WilsonLow,
    double? WilsonHigh,
    double MeanCar);

public sealed record SignalMetrics(
    int N,
    int Positives,
    double Prevalence,
    double Auc,
    double? PrecisionAt5,
    double? PrecisionAt10,
    double Spearman,
    IReadOnlyList<CalibrationBin> Calibration);

public sealed record PairedOutcome(int Pairs, double MeanDifference, double MedianDifference, double RawP);

public sealed record AdjustedTest(string Name, double Value, double RawP, double AdjustedP, bool Significant);

public sealed record BootstrapIntervals(
    double? AucLow,
    double? AucHigh,
    double? Precision5Low,
    double? Precision5High,
    double? Precision10Low,
    double? Precision10High,
    double? SpearmanLow,
    double? SpearmanHigh,
    double? PairedLow,
    double? PairedHigh);

public sealed record EventStudyReport
{
    public required string Label { get; init; }
    public required string MarketSource { get; init; }
    public required IReadOnlyDictionary<string, int> Exclusions { get; init; }
    public required int IncludedEvents { get; init; }
    public required int DevelopmentCount { get; init; }
    public required int ConfirmatoryCount { get; init; }
    public DateOnly? SplitDate { get; init; }
    public required IReadOnlyList<DateOnly> DevelopmentDates { get; init; }
    public required IReadOnlyList<DateOnly> ConfirmatoryDates { get; init; }
    public required CarSummary CarAll { get; init; }
    public required CarSummary CarConfirmatory { get; init; }
    public SignalMetrics? Metrics { get; init; }
    public PairedOutcome? Paired { get; init; }
    public required IReadOnlyList<AdjustedTest> Family { get; init; }
    public BootstrapIntervals? Bootstrap { get; init; }
    public required int Permutations { get; init; }
    public required int BootstrapResamples { get; init; }
    public required ulong Seed { get; init; }
    public required IReadOnlyList<string> Limitations { get; init; }
}
