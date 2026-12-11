namespace StockTimeMachine.Evaluation;

// SplitMix64: tiny, fully specified PRNG so every resampling result is
// reproducible from the printed seed regardless of runtime version.
public sealed class Random64
{
    private ulong _state;

    public Random64(ulong seed) => _state = seed;

    public ulong NextUInt64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        ulong z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    // Uniform in [0,1).
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    // Uniform integer in [0, exclusive).
    public int NextInt(int exclusive) => exclusive <= 0 ? 0 : (int)(NextUInt64() % (ulong)exclusive);

    // Box-Muller standard normal.
    public double NextGaussian()
    {
        double u1 = Math.Max(NextDouble(), 1e-12);
        double u2 = NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    public double NextGaussian(double mean, double sd) => mean + sd * NextGaussian();

    public void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = NextInt(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}

internal static class Stats
{
    public static double Quantile(IReadOnlyList<double> xs, double q)
    {
        if (xs.Count == 0) return 0;
        var sorted = xs.OrderBy(x => x).ToArray();
        if (sorted.Length == 1) return sorted[0];
        var h = (sorted.Length - 1) * Math.Clamp(q, 0, 1);
        int lo = (int)Math.Floor(h), hi = (int)Math.Ceiling(h);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    public static double Mean(IReadOnlyList<double> xs)
    {
        if (xs.Count == 0) return 0;
        double sum = 0;
        for (int i = 0; i < xs.Count; i++) sum += xs[i];
        return sum / xs.Count;
    }

    public static double Median(IReadOnlyList<double> xs) => Quantile(xs, 0.5);

    public static double Mad(IReadOnlyList<double> xs)
    {
        var median = Median(xs);
        return Median(xs.Select(x => Math.Abs(x - median)).ToArray()) * 1.4826;
    }

    // Standard normal CDF (Zelen & Severo rational approximation, |error| <
    // 7.5e-8), enough for a tail probability that is itself estimated.
    public static double NormalCdf(double x)
    {
        double t = 1 / (1 + 0.2316419 * Math.Abs(x));
        double density = 0.3989423 * Math.Exp(-x * x / 2);
        double tail = density * t * (0.3193815 + t * (-0.3565638 + t * (1.781478 + t * (-1.821256 + t * 1.330274))));
        return x > 0 ? 1 - tail : tail;
    }
}
