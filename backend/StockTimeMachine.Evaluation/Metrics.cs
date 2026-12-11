namespace StockTimeMachine.Evaluation;

// Ranking, calibration, null-calibration and stability statistics for the
// pooling study. Every routine is deterministic; resampling takes a seed.
public static class EvaluationMetrics
{
    // Probability that a positive outranks a negative (ties count 0.5),
    // computed from average ranks.
    public static double RocAuc(IReadOnlyList<double> scores, IReadOnlyList<bool> labels)
    {
        if (scores.Count != labels.Count) throw new ArgumentException("scores and labels differ in length");
        int positives = labels.Count(l => l);
        int negatives = labels.Count - positives;
        if (positives == 0 || negatives == 0) return 0;
        var ranks = Ranks(scores);
        double rankSum = 0;
        for (int i = 0; i < labels.Count; i++) if (labels[i]) rankSum += ranks[i];
        return (rankSum - positives * (positives + 1) / 2.0) / ((double)positives * negatives);
    }

    // Average precision: mean precision at each positive, ranked by score.
    public static double AveragePrecision(IReadOnlyList<double> scores, IReadOnlyList<bool> labels)
    {
        if (scores.Count != labels.Count) throw new ArgumentException("scores and labels differ in length");
        if (!labels.Any(l => l)) return 0;
        var order = Enumerable.Range(0, scores.Count).OrderByDescending(i => scores[i]).ToArray();
        double hits = 0, sum = 0;
        for (int k = 0; k < order.Length; k++)
        {
            if (!labels[order[k]]) continue;
            hits++;
            sum += hits / (k + 1.0);
        }
        return hits == 0 ? 0 : sum / hits;
    }

    public static double Brier(IReadOnlyList<double> probabilities, IReadOnlyList<bool> labels)    {
        double sum = 0;
        for (int i = 0; i < probabilities.Count; i++)
        {
            double target = labels[i] ? 1 : 0;
            double d = probabilities[i] - target;
            sum += d * d;
        }
        return probabilities.Count == 0 ? 0 : sum / probabilities.Count;
    }

    public static (double Ece, IReadOnlyList<ReliabilityBin> Bins) Reliability(
        IReadOnlyList<double> probabilities, IReadOnlyList<bool> labels, int binCount = 10)
    {
        var bins = new List<ReliabilityBin>();
        double ece = 0;
        for (int b = 0; b < binCount; b++)
        {
            double lower = (double)b / binCount, upper = (double)(b + 1) / binCount;
            int count = 0, positive = 0;
            double sum = 0;
            for (int i = 0; i < probabilities.Count; i++)
            {
                var p = Math.Clamp(probabilities[i], 0, 1);
                var bin = Math.Min(binCount - 1, (int)(p * binCount));
                if (bin != b) continue;
                count++;
                sum += p;
                if (labels[i]) positive++;
            }
            if (count == 0) continue;
            var meanProbability = sum / count;
            var observed = (double)positive / count;
            ece += (double)count / probabilities.Count * Math.Abs(meanProbability - observed);
            bins.Add(new ReliabilityBin(lower, upper, count, meanProbability, observed));
        }
        return (ece, bins);
    }

    // One-sample Kolmogorov-Smirnov distance from Uniform(0,1) plus the
    // asymptotic Kolmogorov p-value.
    public static (double Distance, double PValue) KsUniform(IReadOnlyList<double> pValues)
    {
        int n = pValues.Count;
        if (n == 0) return (0, 1);
        var sorted = pValues.OrderBy(x => x).ToArray();
        double dPlus = 0, dMinus = 0;
        for (int i = 0; i < n; i++)
        {
            dPlus = Math.Max(dPlus, (i + 1.0) / n - sorted[i]);
            dMinus = Math.Max(dMinus, sorted[i] - i / (double)n);
        }
        var d = Math.Max(dPlus, dMinus);
        var lambda = (Math.Sqrt(n) + 0.12 + 0.11 / Math.Sqrt(n)) * d;
        double p = 0;
        for (int k = 1; k <= 100; k++)
        {
            var term = 2 * Math.Pow(-1, k - 1) * Math.Exp(-2 * k * k * lambda * lambda);
            p += term;
            if (Math.Abs(term) < 1e-12) break;
        }
        return (d, Math.Clamp(p, 0, 1));
    }

    // Benjamini-Hochberg step-up adjusted p-values, monotone and in input order.
    public static IReadOnlyList<double> BhAdjust(IReadOnlyList<double> pValues)
    {
        int m = pValues.Count;
        var order = Enumerable.Range(0, m).OrderByDescending(i => pValues[i]).ToArray();
        var adjusted = new double[m];
        double running = 1;
        for (int k = 0; k < m; k++)
        {
            int i = order[k];
            int rank = m - k; // 1-based rank from the largest
            running = Math.Min(running, pValues[i] * m / rank);
            adjusted[i] = Math.Clamp(running, 0, 1);
        }
        return adjusted;
    }

    public static double FalsePositiveRate(IReadOnlyList<double> pValues, double alpha) =>
        pValues.Count == 0 ? 0 : pValues.Count(p => p <= alpha) / (double)pValues.Count;

    // Kendall tau-b (tie aware).
    public static double KendallTau(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count != b.Count) throw new ArgumentException("vectors differ in length");
        int n = a.Count;
        double concordant = 0, discordant = 0, tieA = 0, tieB = 0, tieBoth = 0;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                int da = Math.Sign(a[i] - a[j]);
                int db = Math.Sign(b[i] - b[j]);
                if (da == 0 && db == 0) tieBoth++;
                else if (da == 0) tieA++;
                else if (db == 0) tieB++;
                else if (da == db) concordant++;
                else discordant++;
            }
        double n0 = n * (n - 1) / 2.0;
        double denom = Math.Sqrt((n0 - tieA - tieBoth) * (n0 - tieB - tieBoth));
        return denom <= 0 ? 0 : (concordant - discordant) / denom;
    }

    // Percentile bootstrap confidence interval of a statistic over units.
    public static (double Lower, double Upper) BootstrapCi<T>(
        IReadOnlyList<T> units, Func<IReadOnlyList<T>, double> statistic,
        int resamples, double confidence, ulong seed)
    {
        if (units.Count == 0) return (0, 0);
        var random = new Random64(seed);
        var values = new double[resamples];
        var sample = new T[units.Count];
        for (int r = 0; r < resamples; r++)
        {
            for (int i = 0; i < sample.Length; i++) sample[i] = units[random.NextInt(units.Count)];
            values[r] = statistic(sample);
        }
        var alpha = (1 - confidence) / 2;
        return (Stats.Quantile(values, alpha), Stats.Quantile(values, 1 - alpha));
    }

    public static double Spearman(IReadOnlyList<double> a, IReadOnlyList<double> b) => Pearson(Ranks(a), Ranks(b));

    public static double Pearson(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count != b.Count || a.Count < 2) return 0;
        var meanA = Stats.Mean(a.ToArray());
        var meanB = Stats.Mean(b.ToArray());
        double numerator = 0, varianceA = 0, varianceB = 0;
        for (int i = 0; i < a.Count; i++)
        {
            var da = a[i] - meanA;
            var db = b[i] - meanB;
            numerator += da * db;
            varianceA += da * da;
            varianceB += db * db;
        }
        return varianceA <= 0 || varianceB <= 0 ? 0 : numerator / Math.Sqrt(varianceA * varianceB);
    }

    private static double[] Ranks(IReadOnlyList<double> values)
    {
        var order = Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ToArray();
        var ranks = new double[values.Count];
        int i = 0;
        while (i < order.Length)
        {
            int j = i;
            while (j + 1 < order.Length && values[order[j + 1]] == values[order[i]]) j++;
            var shared = (i + j) / 2.0 + 1;
            for (int k = i; k <= j; k++) ranks[order[k]] = shared;
            i = j + 1;
        }
        return ranks;
    }
}

public sealed record ReliabilityBin(double Lower, double Upper, int Count, double MeanProbability, double ObservedRate);
