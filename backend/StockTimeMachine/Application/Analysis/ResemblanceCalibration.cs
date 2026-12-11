namespace StockTimeMachine;

// One resemblance unit: a case/article vector plus the membership label that
// the permutation null shuffles and, when known, its peak date for the
// temporal split.
public sealed record ResemblanceUnit(string Id, double[] Vector, string Label, DateOnly? Date);

public sealed record ResemblanceNullResult(
    int Units,
    int Permutations,
    int PairSamples,
    double ThresholdPercentile070,
    double ThresholdPercentile085,
    double ImpliedFpr070,
    double ImpliedFpr085,
    double NullMedian,
    double NullP95,
    double ObservedMedian);

public sealed record TemporalSplitResult(
    int CalibrationUnits,
    int EvaluationUnits,
    double CalibratedThreshold,
    double CalibrationRate,
    double EvaluationRate,
    double TargetRate);

// Resemblance diagnostic. Signal membership (a case's pattern/company/thread
// label) is shuffled while preserving its marginals; the null distribution of
// pair similarities then says what a cosine threshold admits when membership
// carries no information. The temporal split calibrates a cut on earlier
// peaks and measures it on later ones. That is a diagnostic, NOT out-of-sample
// validation: the null is permutation-based and in-sample, the corpus is
// small, and no future information model is fitted.
public static class ResemblanceCalibration
{
    public const int DefaultPermutations = 1000;
    public const int DefaultPairSamples = 20000;
    public const ulong DefaultSeed = 20261211;
    public const double JoinThreshold = 0.70;
    public const double HybridThreshold = 0.85;

    private readonly record struct Pair(int I, int J, double Cosine);

    public static ResemblanceNullResult PermutationNull(
        IReadOnlyList<ResemblanceUnit> units,
        int permutations = DefaultPermutations,
        ulong seed = DefaultSeed,
        int pairSamples = DefaultPairSamples)
    {
        var rng = new SeededRandom(seed);
        var pairs = SamplePairs(units, pairSamples, rng);
        var labels = units.Select(u => u.Label).ToArray();
        var observed = pairs.Where(p => labels[p.I] == labels[p.J]).Select(p => p.Cosine).ToList();
        var nulls = new List<double>();
        for (int k = 0; k < permutations; k++)
        {
            var shuffled = Resampling.Permute(labels, rng);
            foreach (var p in pairs)
                if (shuffled[p.I] == shuffled[p.J])
                    nulls.Add(p.Cosine);
        }

        double Percentile(double value) =>
            nulls.Count == 0 ? 0 : (double)nulls.Count(c => c <= value) / nulls.Count;
        double Fpr(double threshold) =>
            nulls.Count == 0 ? 0 : (double)nulls.Count(c => c >= threshold) / nulls.Count;

        return new ResemblanceNullResult(
            units.Count, permutations, pairs.Count,
            Percentile(JoinThreshold), Percentile(HybridThreshold),
            Fpr(JoinThreshold), Fpr(HybridThreshold),
            AnalysisMath.Median(nulls), AnalysisMath.Quantile(nulls, 0.95),
            AnalysisMath.Median(observed));
    }

    public static TemporalSplitResult TemporalSplit(
        IReadOnlyList<ResemblanceUnit> units,
        double targetRate = 0.05,
        int permutations = DefaultPermutations,
        ulong seed = DefaultSeed)
    {
        var dated = units.Where(u => u.Date.HasValue).OrderBy(u => u.Date!.Value).ToList();
        var half = dated.Count / 2;
        var calibration = dated.Take(half).ToList();
        var evaluation = dated.Skip(half).ToList();
        if (calibration.Count < 2 || evaluation.Count < 2)
            return new TemporalSplitResult(calibration.Count, evaluation.Count, 0, 0, 0, targetRate);

        var calibrationNull = NullSameLabel(calibration, permutations, seed, out _);
        var threshold = AnalysisMath.Quantile(calibrationNull, 1 - targetRate);
        var calibrationRate = RateAtLeast(ObservedSameLabel(calibration, seed + 1), threshold);
        var evaluationRate = RateAtLeast(ObservedSameLabel(evaluation, seed + 2), threshold);
        return new TemporalSplitResult(
            calibration.Count, evaluation.Count, threshold,
            calibrationRate, evaluationRate, targetRate);
    }

    private static List<double> NullSameLabel(
        IReadOnlyList<ResemblanceUnit> units, int permutations, ulong seed, out int pairCount)
    {
        var rng = new SeededRandom(seed);
        var pairs = SamplePairs(units, DefaultPairSamples, rng);
        pairCount = pairs.Count;
        var labels = units.Select(u => u.Label).ToArray();
        var nulls = new List<double>();
        for (int k = 0; k < permutations; k++)
        {
            var shuffled = Resampling.Permute(labels, rng);
            foreach (var p in pairs)
                if (shuffled[p.I] == shuffled[p.J])
                    nulls.Add(p.Cosine);
        }
        return nulls;
    }

    private static List<double> ObservedSameLabel(IReadOnlyList<ResemblanceUnit> units, ulong seed)
    {
        var rng = new SeededRandom(seed);
        var pairs = SamplePairs(units, DefaultPairSamples, rng);
        var labels = units.Select(u => u.Label).ToArray();
        return pairs.Where(p => labels[p.I] == labels[p.J]).Select(p => p.Cosine).ToList();
    }

    private static double RateAtLeast(IReadOnlyList<double> values, double threshold) =>
        values.Count == 0 ? 0 : (double)values.Count(v => v >= threshold) / values.Count;

    private static List<Pair> SamplePairs(
        IReadOnlyList<ResemblanceUnit> units, int count, SeededRandom rng)
    {
        var pairs = new List<Pair>(count);
        if (units.Count < 2) return pairs;
        for (int k = 0; k < count; k++)
        {
            var i = rng.NextInt(units.Count);
            var j = rng.NextInt(units.Count);
            if (i == j) { k--; continue; }
            pairs.Add(new Pair(i, j, AnalysisMath.Cosine(units[i].Vector, units[j].Vector)));
        }
        return pairs;
    }
}
