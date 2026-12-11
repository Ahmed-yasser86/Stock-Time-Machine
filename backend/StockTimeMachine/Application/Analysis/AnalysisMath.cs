namespace StockTimeMachine;

// Small, dependency-free statistics used by the calibration analyses.
// Deterministic: every routine is a pure function of its inputs, so a report
// can be reproduced exactly from the same corpus and seed.
public static class AnalysisMath
{
    private const double MadConsistency = 1.4826; // MAD -> SD for a normal

    public static double Mean(IReadOnlyList<double> xs)
    {
        if (xs.Count == 0) return 0;
        double sum = 0;
        for (int i = 0; i < xs.Count; i++) sum += xs[i];
        return sum / xs.Count;
    }

    // Type-7 (linear interpolation) quantile, the common "inclusive" default.
    public static double Quantile(IReadOnlyList<double> xs, double q)
    {
        if (xs.Count == 0) return 0;
        var sorted = xs.OrderBy(x => x).ToArray();
        if (sorted.Length == 1) return sorted[0];
        var h = (sorted.Length - 1) * Math.Clamp(q, 0, 1);
        var lo = (int)Math.Floor(h);
        var hi = (int)Math.Ceiling(h);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    public static double Median(IReadOnlyList<double> xs) => Quantile(xs, 0.5);

    // Median absolute deviation, scaled to be comparable with a standard
    // deviation under normality. Robust: one extreme value cannot move it.
    public static double Mad(IReadOnlyList<double> xs, double median) =>
        xs.Count == 0 ? 0 : Median(xs.Select(x => Math.Abs(x - median)).ToArray()) * MadConsistency;

    // Average ranks, 1-based, ties share the mean of their positions.
    public static double[] Ranks(IReadOnlyList<double> xs)
    {
        var order = Enumerable.Range(0, xs.Count).OrderBy(i => xs[i]).ToArray();
        var ranks = new double[xs.Count];
        int i = 0;
        while (i < order.Length)
        {
            int j = i;
            while (j + 1 < order.Length && xs[order[j + 1]] == xs[order[i]]) j++;
            var shared = (i + j) / 2.0 + 1;
            for (int k = i; k <= j; k++) ranks[order[k]] = shared;
            i = j + 1;
        }
        return ranks;
    }

    public static double Pearson(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count != b.Count || a.Count < 2) return 0;
        var ma = Mean(a);
        var mb = Mean(b);
        double num = 0, va = 0, vb = 0;
        for (int i = 0; i < a.Count; i++)
        {
            var da = a[i] - ma;
            var db = b[i] - mb;
            num += da * db;
            va += da * da;
            vb += db * db;
        }
        return va <= 0 || vb <= 0 ? 0 : num / Math.Sqrt(va * vb);
    }

    public static double Spearman(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        Pearson(Ranks(a), Ranks(b));

    public static double Cosine(IReadOnlyList<float> a, IReadOnlyList<float> b)
    {
        if (a.Count != b.Count || a.Count == 0) return 0;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Count; i++)
        {
            dot += (double)a[i] * b[i];
            na += (double)a[i] * a[i];
            nb += (double)b[i] * b[i];
        }
        return na <= 0 || nb <= 0 ? 0 : dot / Math.Sqrt(na * nb);
    }

    public static double Cosine(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count != b.Count || a.Count == 0) return 0;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Count; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        return na <= 0 || nb <= 0 ? 0 : dot / Math.Sqrt(na * nb);
    }

    public static double[] Unit(IReadOnlyList<float> v)
    {
        double norm = 0;
        for (int i = 0; i < v.Count; i++) norm += (double)v[i] * v[i];
        norm = Math.Sqrt(norm);
        var unit = new double[v.Count];
        if (norm <= 0) return unit;
        for (int i = 0; i < v.Count; i++) unit[i] = v[i] / norm;
        return unit;
    }

    public static double[] MeanPool(IReadOnlyList<IReadOnlyList<float>> vectors)
    {
        if (vectors.Count == 0) return Array.Empty<double>();
        var pooled = new double[vectors[0].Count];
        foreach (var v in vectors)
            for (int i = 0; i < pooled.Length && i < v.Count; i++)
                pooled[i] += v[i];
        for (int i = 0; i < pooled.Length; i++) pooled[i] /= vectors.Count;
        return pooled;
    }

    public static double Autocorrelation(IReadOnlyList<double> xs, int lag)
    {
        if (lag <= 0 || lag >= xs.Count) return 0;
        var mean = Mean(xs);
        double num = 0, den = 0;
        for (int i = 0; i < xs.Count; i++)
        {
            var d = xs[i] - mean;
            den += d * d;
            if (i + lag < xs.Count) num += d * (xs[i + lag] - mean);
        }
        return den <= 0 ? 0 : num / den;
    }

    // Block length for a circular block permutation: the first lag whose
    // autocorrelation has decayed below 1/e, so blocks cover the dependence
    // span. Never below minBlock, never above maxBlock.
    public static int BlockLengthFromAutocorrelation(IReadOnlyList<double> xs, int minBlock, int maxBlock)
    {
        var cap = Math.Max(minBlock, Math.Min(maxBlock, xs.Count));
        for (int lag = 1; lag <= cap; lag++)
            if (Autocorrelation(xs, lag) <= 1 / Math.E)
                return Math.Max(minBlock, lag);
        return cap;
    }

    // Cohen's kappa for two label sequences over the same units.
    public static double Kappa(IReadOnlyList<int> a, IReadOnlyList<int> b, int labelCount)
    {
        if (a.Count == 0 || a.Count != b.Count) return 0;
        double observed = 0;
        var ca = new int[labelCount];
        var cb = new int[labelCount];
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] == b[i]) observed++;
            ca[a[i]]++;
            cb[b[i]]++;
        }
        observed /= a.Count;
        double expected = 0;
        for (int l = 0; l < labelCount; l++) expected += (double)ca[l] / a.Count * cb[l] / a.Count;
        return expected >= 1 ? 0 : (observed - expected) / (1 - expected);
    }
}
