namespace StockTimeMachine;

// Multiple-comparison control for the cross-thread pair search. Two jobs,
// kept apart:
//   1. Benjamini-Hochberg (1995) adjusted p-values, so a displayed pair carries
//      a value that accounts for every pair tested in the same comparison.
//      FDR controls the expected SHARE of false discoveries in a set of
//      reported pairs, never the chance that one particular pair is wrong.
//   2. A fitted null tail for the largest pairwise cosine of a thread pair. The
//      raw cosine distribution is not isotropic (shared vocabulary and topic
//      structure lift the whole bulk), so the tail is fitted to the observed
//      cross-pair cosines with a median/MAD normal fit rather than a
//      theoretical 1/sqrt(d) scale.
// The tail is analytic and deterministic (no permutation RNG in the product);
// MultiplicityTests validates it against an empirical permutation-style tail.
public static class Multiplicity
{
    public const double DefaultQ = 0.05;

    public readonly record struct NullTail(double Location, double Scale, int SampleSize);

    // Step-up adjusted p-values (q-values), input order preserved. adjusted_i
    // is the smallest q at which hypothesis i is rejected, monotone enforced.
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

    public static bool[] Reject(IReadOnlyList<double> pValues, double q)
    {
        var adjusted = BenjaminiHochberg(pValues);
        return adjusted.Select(a => a <= q).ToArray();
    }

    // Robust location/scale from the median and the MAD (1.4826-scaled).
    // A degenerate sample (constant cosines) yields Scale 0, which MaxPValue
    // treats as "no evidence" instead of dividing by zero.
    public static NullTail FitNullTail(IEnumerable<double> sample)
    {
        var values = sample.Where(double.IsFinite).OrderBy(v => v).ToArray();
        if (values.Length == 0)
            return new NullTail(0, 0, 0);
        var median = Quantile(values, 0.5);
        var deviations = values.Select(v => Math.Abs(v - median)).OrderBy(v => v).ToArray();
        var mad = Quantile(deviations, 0.5);
        return new NullTail(median, 1.4826 * mad, values.Length);
    }

    // P(max of `pairs` independent cosines >= observed), using the fitted
    // single-pair normal tail. With positively dependent pairs (threads share
    // articles) the independence form over-states the p-value: conservative,
    // never advertised as exact.
    public static double MaxPValue(double observedMax, int pairs, NullTail tail)
    {
        if (pairs <= 0 || tail.Scale <= 0 || !double.IsFinite(tail.Scale))
            return 1.0;
        var z = (observedMax - tail.Location) / tail.Scale;
        var single = 1.0 - NormalCdf(z);
        var combined = 1.0 - Math.Pow(1.0 - single, pairs);
        return Math.Clamp(combined, 0.0, 1.0);
    }

    private static double Quantile(IReadOnlyList<double> sorted, double q)
    {
        if (sorted.Count == 0)
            return 0;
        if (sorted.Count == 1)
            return sorted[0];
        var position = q * (sorted.Count - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
            return sorted[lower];
        var weight = position - lower;
        return sorted[lower] * (1 - weight) + sorted[upper] * weight;
    }

    // Standard normal CDF via the Abramowitz-Stegun 7.1.26 error-function
    // approximation (|error| < 1.5e-7), enough for tail probabilities that are
    // later combined and compared against a 0.05 FDR bar.
    private static double NormalCdf(double z)
    {
        var x = Math.Abs(z) / Math.Sqrt(2.0);
        var t = 1.0 / (1.0 + 0.3275911 * x);
        var poly = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 +
            t * (-1.453152027 + t * 1.061405429))));
        var erf = 1.0 - poly * Math.Exp(-x * x);
        return z >= 0 ? 0.5 * (1.0 + erf) : 0.5 * (1.0 - erf);
    }
}
