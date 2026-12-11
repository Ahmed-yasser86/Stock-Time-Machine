namespace StockTimeMachine;

// One representation level (article, thread, case) calibrated against a
// cross-group null. All rates are shares of the null pair distribution.
public sealed record RepresentationCalibration(
    string Representation,
    int Units,
    int NullPairs,
    int ObservedPairs,
    double NullMedian,
    double NullP90,
    double NullP95,
    double NullP99,
    double FalsePositiveRateAt070,
    double FalsePositiveRateAt085,
    double ThresholdAtFivePercent,
    double GapTo070,
    double GapTo085,
    double PercentileOf070,
    double PercentileOf085,
    double ObservedMedian);

// Calibration diagnostic: a raw cosine cut is only comparable within one
// representation, and only if we know what that cut admits by chance. The
// null is the cross-group pair distribution (pairs from different companies /
// threads), i.e. unrelated content at the same representation level. The
// reported 5%-FPR threshold is what a cut would have to be to keep the null
// false-positive rate at 5%; the gap says how far the current cut sits from it.
public static class CosineCalibration
{
    public const int DefaultNullPairs = 30000;
    public const ulong DefaultSeed = 20261211;
    public const double JoinThreshold = 0.70;
    public const double HybridThreshold = 0.85;
    public const double TargetFalsePositiveRate = 0.05;

    public static RepresentationCalibration Calibrate(
        string representation,
        IReadOnlyList<(string Group, double[] Vector)> units,
        int nullPairs = DefaultNullPairs,
        ulong seed = DefaultSeed)
    {
        var rng = new SeededRandom(seed);
        var groups = units.Select(u => u.Group).Distinct().ToList();
        var nullCosines = new List<double>(nullPairs);
        for (int k = 0; k < nullPairs && units.Count >= 2 && groups.Count >= 2; k++)
        {
            var i = rng.NextInt(units.Count);
            var j = rng.NextInt(units.Count);
            if (units[i].Group == units[j].Group) { k--; continue; }
            nullCosines.Add(AnalysisMath.Cosine(units[i].Vector, units[j].Vector));
        }
        var observedCosines = new List<double>();
        var byGroup = units.GroupBy(u => u.Group).Where(g => g.Count() >= 2).ToList();
        if (byGroup.Count > 0)
        {
            for (int k = 0; k < nullPairs; k++)
            {
                var group = byGroup[rng.NextInt(byGroup.Count)].ToList();
                var i = rng.NextInt(group.Count);
                var j = rng.NextInt(group.Count);
                if (i == j) { k--; continue; }
                observedCosines.Add(AnalysisMath.Cosine(group[i].Vector, group[j].Vector));
            }
        }

        double Fpr(double threshold) =>
            nullCosines.Count == 0 ? 0 : (double)nullCosines.Count(c => c >= threshold) / nullCosines.Count;
        double Percentile(double value) =>
            nullCosines.Count == 0 ? 0 : (double)nullCosines.Count(c => c <= value) / nullCosines.Count;

        var thresholdAtFive = AnalysisMath.Quantile(nullCosines, 1 - TargetFalsePositiveRate);
        return new RepresentationCalibration(
            representation,
            units.Count,
            nullCosines.Count,
            observedCosines.Count,
            AnalysisMath.Median(nullCosines),
            AnalysisMath.Quantile(nullCosines, 0.90),
            AnalysisMath.Quantile(nullCosines, 0.95),
            AnalysisMath.Quantile(nullCosines, 0.99),
            Fpr(JoinThreshold),
            Fpr(HybridThreshold),
            thresholdAtFive,
            thresholdAtFive - JoinThreshold,
            thresholdAtFive - HybridThreshold,
            Percentile(JoinThreshold),
            Percentile(HybridThreshold),
            AnalysisMath.Median(observedCosines));
    }
}
