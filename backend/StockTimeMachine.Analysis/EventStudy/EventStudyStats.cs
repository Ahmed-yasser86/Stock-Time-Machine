namespace StockTimeMachine.Analysis.EventStudy;

public sealed record BootstrapOutcome(double? Low, double? High, int ValidResamples);

public sealed record PermutationOutcome(double ObservedAuc, double PValue, int Permutations, double NullMedian);

// Small, dependency-free statistics for the study. Deterministic: every
// resampling routine takes a seed, so a report can be replayed exactly.
public static class EventStudyStats
{
    // AUC with ties counted one half. Undefined when one class is absent.
    public static double? Auc(IReadOnlyList<double> scores, IReadOnlyList<bool> positive)
    {
        if (scores.Count != positive.Count || scores.Count == 0)
            return null;
        var pos = new List<double>();
        var neg = new List<double>();
        for (var i = 0; i < scores.Count; i++)
            (positive[i] ? pos : neg).Add(scores[i]);
        if (pos.Count == 0 || neg.Count == 0)
            return null;
        double wins = 0;
        foreach (var p in pos)
            foreach (var n in neg)
                wins += p > n ? 1 : p == n ? 0.5 : 0;
        return wins / ((double)pos.Count * neg.Count);
    }

    public static double? PrecisionAtK(IReadOnlyList<double> scores, IReadOnlyList<bool> positive, int k)
    {
        if (scores.Count != positive.Count || k <= 0 || k > scores.Count)
            return null;
        var top = Enumerable.Range(0, scores.Count)
            .OrderByDescending(i => scores[i])
            .ThenBy(i => i)
            .Take(k);
        return top.Count(i => positive[i]) / (double)k;
    }

    // Average-rank Spearman. A constant vector has no rank information and
    // returns 0 rather than a division by zero.
    public static double Spearman(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count != b.Count || a.Count < 2)
            return 0;
        var ra = Ranks(a);
        var rb = Ranks(b);
        double meanA = ra.Average(), meanB = rb.Average();
        double num = 0, va = 0, vb = 0;
        for (var i = 0; i < ra.Length; i++)
        {
            var da = ra[i] - meanA;
            var db = rb[i] - meanB;
            num += da * db;
            va += da * da;
            vb += db * db;
        }
        return va <= 0 || vb <= 0 ? 0 : num / Math.Sqrt(va * vb);
    }

    private static double[] Ranks(IReadOnlyList<double> values)
    {
        var order = Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ToArray();
        var ranks = new double[values.Count];
        var i = 0;
        while (i < order.Length)
        {
            var j = i;
            while (j + 1 < order.Length && values[order[j + 1]] == values[order[i]])
                j++;
            var shared = (i + j) / 2.0 + 1;
            for (var k = i; k <= j; k++)
                ranks[order[k]] = shared;
            i = j + 1;
        }
        return ranks;
    }

    // Step-up Benjamini-Hochberg adjusted p-values, input order preserved.
    // Independent implementation of the same procedure as the production
    // Multiplicity class; the study owns its copy so it stays isolated.
    public static double[] BenjaminiHochberg(IReadOnlyList<double> pValues)
    {
        var m = pValues.Count;
        var adjusted = new double[m];
        if (m == 0)
            return adjusted;
        var order = Enumerable.Range(0, m).OrderBy(i => pValues[i]).ToArray();
        var running = 1.0;
        for (var rank = m; rank >= 1; rank--)
        {
            var index = order[rank - 1];
            var raw = pValues[index] * m / rank;
            running = Math.Min(running, Math.Min(raw, 1.0));
            adjusted[index] = running;
        }
        return adjusted;
    }

    public static (double Low, double High) Wilson(int successes, int n, double z = 1.959963984540054)
    {
        if (n <= 0)
            return (0, 0);
        var p = (double)successes / n;
        var denominator = 1 + z * z / n;
        var center = (p + z * z / (2.0 * n)) / denominator;
        var half = z / denominator * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n));
        return (Math.Max(0, center - half), Math.Min(1, center + half));
    }

    // Equal-count score bins. A bin with fewer than 5 events reports no rate:
    // a proportion over 1-4 events is noise dressed as a percentage.
    public static IReadOnlyList<CalibrationBin> CalibrationBins(
        IReadOnlyList<double> scores,
        IReadOnlyList<double> cars,
        int bins = 10)
    {
        if (scores.Count != cars.Count || scores.Count == 0)
            return Array.Empty<CalibrationBin>();
        var n = scores.Count;
        var binCount = Math.Min(bins, n);
        var order = Enumerable.Range(0, n).OrderBy(i => scores[i]).ThenBy(i => i).ToArray();
        var result = new List<CalibrationBin>(binCount);
        for (var b = 0; b < binCount; b++)
        {
            var lo = b * n / binCount;
            var hi = (b + 1) * n / binCount;
            var members = order[lo..hi];
            var count = members.Length;
            var positives = members.Count(i => cars[i] > 0);
            double? share = null, wilsonLow = null, wilsonHigh = null;
            if (count >= 5)
            {
                share = (double)positives / count;
                var (low, high) = Wilson(positives, count);
                wilsonLow = low;
                wilsonHigh = high;
            }
            result.Add(new CalibrationBin(
                b,
                count,
                members.Average(i => scores[i]),
                share,
                wilsonLow,
                wilsonHigh,
                members.Average(i => cars[i])));
        }
        return result;
    }

    // Cluster bootstrap: a company is drawn as a whole, so its events keep
    // their shared price path. Percentile interval over valid resamples.
    public static BootstrapOutcome ClusterBootstrap<T>(
        IReadOnlyList<(string Cluster, T Value)> units,
        Func<IReadOnlyList<T>, double?> statistic,
        int resamples,
        ulong seed)
    {
        var clusters = units
            .GroupBy(u => u.Cluster)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Select(u => u.Value).ToArray())
            .ToArray();
        if (clusters.Length == 0)
            return new BootstrapOutcome(null, null, 0);

        var rng = new SeededRandom(seed);
        var values = new List<double>(resamples);
        for (var b = 0; b < resamples; b++)
        {
            var sample = new List<T>();
            for (var c = 0; c < clusters.Length; c++)
                sample.AddRange(clusters[rng.NextInt(clusters.Length)]);
            if (statistic(sample) is { } value && double.IsFinite(value))
                values.Add(value);
        }
        if (values.Count == 0)
            return new BootstrapOutcome(null, null, 0);
        values.Sort();
        return new BootstrapOutcome(Quantile(values, 0.025), Quantile(values, 0.975), values.Count);
    }

    // One-sided permutation test for the pre-registered direction (higher
    // score -> positive label). p = (1 + #{null >= observed}) / (1 + B).
    public static PermutationOutcome PermuteScores(
        IReadOnlyList<double> scores,
        IReadOnlyList<bool> positive,
        int permutations,
        ulong seed)
    {
        var observed = Auc(scores, positive) ?? double.NaN;
        var rng = new SeededRandom(seed);
        var shuffled = scores.ToArray();
        var nulls = new List<double>(permutations);
        var atLeastObserved = 0;
        for (var b = 0; b < permutations; b++)
        {
            rng.Shuffle(shuffled);
            if (Auc(shuffled, positive) is not { } auc)
                continue;
            nulls.Add(auc);
            if (auc >= observed)
                atLeastObserved++;
        }
        var pValue = (1.0 + atLeastObserved) / (1.0 + nulls.Count);
        var median = nulls.Count == 0 ? double.NaN : Quantile(nulls.OrderBy(v => v).ToList(), 0.5);
        return new PermutationOutcome(observed, pValue, nulls.Count, median);
    }

    public static double Quantile(IReadOnlyList<double> sortedValues, double q)
    {
        if (sortedValues.Count == 0)
            return double.NaN;
        if (sortedValues.Count == 1)
            return sortedValues[0];
        var position = Math.Clamp(q, 0, 1) * (sortedValues.Count - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
            return sortedValues[lower];
        var weight = position - lower;
        return sortedValues[lower] * (1 - weight) + sortedValues[upper] * weight;
    }
}
