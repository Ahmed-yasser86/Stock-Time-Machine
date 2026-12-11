namespace StockTimeMachine.AttributionStudy;

public static class Metrics
{
    // Wilson score interval for a proportion. Unlike a normal approximation it
    // stays inside [0,1] and is usable at the small claim counts this study has.
    public static (double Low, double High) Wilson(int successes, int n, double z = 1.96)
    {
        if (n <= 0)
            return (double.NaN, double.NaN);
        var p = successes / (double)n;
        var z2 = z * z;
        var denominator = 1 + z2 / n;
        var center = (p + z2 / (2 * n)) / denominator;
        var margin = z * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n)) / denominator;
        return (Math.Max(0, center - margin), Math.Min(1, center + margin));
    }

    public static double Brier(IReadOnlyList<(double Confidence, bool Correct)> pairs) =>
        pairs.Count == 0 ? double.NaN : pairs.Average(p => Math.Pow(p.Confidence - (p.Correct ? 1 : 0), 2));

    public static double Ece(IReadOnlyList<(double Confidence, bool Correct)> pairs, int bins = 5)
    {
        if (pairs.Count == 0)
            return double.NaN;
        var total = 0.0;
        for (var b = 0; b < bins; b++)
        {
            var low = b / (double)bins;
            var high = (b + 1) / (double)bins;
            var inBin = pairs
                .Where(p => p.Confidence >= low && (b == bins - 1 ? p.Confidence <= high : p.Confidence < high))
                .ToList();
            if (inBin.Count == 0)
                continue;
            var accuracy = inBin.Count(p => p.Correct) / (double)inBin.Count;
            var confidence = inBin.Average(p => p.Confidence);
            total += Math.Abs(accuracy - confidence) * inBin.Count / pairs.Count;
        }
        return total;
    }

    // Risk-coverage curve for abstention: claims sorted by confidence, risk is
    // the error rate among the accepted prefix, coverage is the share accepted.
    public static IReadOnlyList<(double Coverage, double Risk)> RiskCoverage(
        IReadOnlyList<(double Confidence, bool Correct)> claims)
    {
        if (claims.Count == 0)
            return Array.Empty<(double, double)>();
        var ordered = claims.OrderByDescending(c => c.Confidence).ToList();
        var points = new List<(double Coverage, double Risk)>(ordered.Count);
        var correct = 0;
        for (var k = 0; k < ordered.Count; k++)
        {
            if (ordered[k].Correct)
                correct++;
            var accepted = k + 1;
            points.Add((accepted / (double)ordered.Count, 1 - correct / (double)accepted));
        }
        return points;
    }

    public static double RiskAt(IReadOnlyList<(double Coverage, double Risk)> curve, double coverage)
    {
        if (curve.Count == 0)
            return double.NaN;
        var point = curve.LastOrDefault(p => p.Coverage <= coverage);
        return point == default ? curve[0].Risk : point.Risk;
    }

    // Clustered bootstrap by story: resample whole stories with replacement, so
    // documents from one story never count as independent observations.
    public static (double Low, double High) Bootstrap<T>(
        IReadOnlyList<T> clusters,
        Func<IReadOnlyList<T>, double> statistic,
        int resamples = 2000,
        int seed = 20261211)
    {
        if (clusters.Count == 0)
            return (double.NaN, double.NaN);
        var rng = new Random(seed);
        var values = new List<double>(resamples);
        for (var r = 0; r < resamples; r++)
        {
            var sample = new List<T>(clusters.Count);
            for (var i = 0; i < clusters.Count; i++)
                sample.Add(clusters[rng.Next(clusters.Count)]);
            var value = statistic(sample);
            if (!double.IsNaN(value))
                values.Add(value);
        }
        if (values.Count == 0)
            return (double.NaN, double.NaN);
        values.Sort();
        return (values[(int)(0.025 * (values.Count - 1))], values[(int)(0.975 * (values.Count - 1))]);
    }
}

public sealed record RelationCounts(int TruePositives, int FalsePositives, int FalseNegatives)
{
    public static readonly RelationCounts Zero = new(0, 0, 0);

    public int Claims => TruePositives + FalsePositives;

    public double Precision => Claims == 0
        ? (FalseNegatives == 0 ? 1 : 0)
        : TruePositives / (double)Claims;

    public double Recall => TruePositives + FalseNegatives == 0
        ? 1
        : TruePositives / (double)(TruePositives + FalseNegatives);

    public double F1 => Precision + Recall == 0 ? 0 : 2 * Precision * Recall / (Precision + Recall);

    public static RelationCounts operator +(RelationCounts a, RelationCounts b) =>
        new(a.TruePositives + b.TruePositives, a.FalsePositives + b.FalsePositives, a.FalseNegatives + b.FalseNegatives);
}
