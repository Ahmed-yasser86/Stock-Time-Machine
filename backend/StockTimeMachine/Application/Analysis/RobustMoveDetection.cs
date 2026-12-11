namespace StockTimeMachine;

// One evaluated day: the classic mean/SD z and the robust median/MAD z on the
// same trailing 20 returns, with the production score and a robust variant.
public sealed record MoveDayStat(
    DateOnly Date,
    double Z,
    double RobustZ,
    double Score,
    double RobustScore,
    double AbsReturn);

public sealed record RobustZComparisonResult(
    int DaysEvaluated,
    int ClassicFlags,
    int RobustFlags,
    int FlagOverlap,
    int FlagOnlyClassic,
    int FlagOnlyRobust,
    int TopK,
    int TopKOverlap,
    int TopKOnlyClassic,
    int TopKOnlyRobust,
    double ExpectedFalsePositives,
    double FamilyWiseError);

// Diagnostic only: recomputes the documented move-window statistics with a
// robust location/scale (median and scaled MAD) beside the production
// mean/SD z. It never changes the detector; it answers "how many detections
// depend on the normality assumption, and how large is the multiplicity
// family they were selected from".
public static class RobustMoveDetection
{
    public const int Rolling = 20;
    public const double FlagZ = 2.0;
    private const double VolatilityFloor = 0.0005;

    // Two-sided normal tail P(|Z| > 2) under the null.
    public static readonly double TwoSidedTailAtFlag = 2 * (1 - NormalCdf(FlagZ));

    public static List<MoveDayStat> Scan(IReadOnlyList<PricePoint> ascending)
    {
        var indexOf = new Dictionary<DateOnly, int>();
        for (int i = 0; i < ascending.Count; i++) indexOf[ascending[i].Date] = i;

        var stats = new List<MoveDayStat>();
        foreach (var p in ascending)
        {
            var i = indexOf[p.Date];
            if (i < Rolling + 1) continue;

            var prevClose = (double)ascending[i - 1].Close;
            var ret = prevClose == 0 ? 0 : ((double)p.Close - prevClose) / prevClose;

            var rets = new double[Rolling];
            for (int k = 0; k < Rolling; k++)
            {
                int j = i - Rolling + k;
                var pc = (double)ascending[j - 1].Close;
                rets[k] = pc == 0 ? 0 : ((double)ascending[j].Close - pc) / pc;
            }
            var mean = RollingStats.Average(rets);
            var std = Math.Max(RollingStats.SampleStdDev(rets, mean), VolatilityFloor);
            var z = (ret - mean) / std;

            var median = RollingStats.Median(rets);
            var mad = Math.Max(AnalysisMath.Mad(rets, median), VolatilityFloor);
            var robustZ = (ret - median) / mad;

            var vols = new double[Rolling];
            for (int k = 0; k < Rolling; k++) vols[k] = ascending[i - Rolling + k].Volume;
            var medVolume = RollingStats.Median(vols);
            var volRatio = medVolume <= 0 ? 1 : p.Volume / medVolume;

            double hi = double.MinValue, lo = double.MaxValue;
            for (int k = 0; k < Rolling; k++)
            {
                hi = Math.Max(hi, (double)ascending[i - Rolling + k].High);
                lo = Math.Min(lo, (double)ascending[i - Rolling + k].Low);
            }
            var close = (double)p.Close;
            var rangeBreak = close > hi && hi > 0 ? (close - hi) / hi
                : close < lo && lo > 0 ? (lo - close) / lo : 0;

            static double Score(double zValue, double volRatio, double rangeBreak) =>
                0.5 * Math.Min(Math.Abs(zValue) / 3, 1)
                + 0.3 * Math.Min(Math.Max(volRatio - 1, 0) / 4, 1)
                + 0.2 * Math.Min(rangeBreak * 20, 1);

            stats.Add(new MoveDayStat(
                p.Date, z, robustZ,
                Score(z, volRatio, rangeBreak),
                Score(robustZ, volRatio, rangeBreak),
                Math.Abs(ret)));
        }
        return stats;
    }

    public static RobustZComparisonResult Compare(IReadOnlyList<PricePoint> ascending, int topK = 5)
    {
        var stats = Scan(ascending);
        var classicFlags = stats.Where(s => Math.Abs(s.Z) > FlagZ).Select(s => s.Date).ToHashSet();
        var robustFlags = stats.Where(s => Math.Abs(s.RobustZ) > FlagZ).Select(s => s.Date).ToHashSet();
        var overlap = classicFlags.Intersect(robustFlags).Count();

        static List<DateOnly> Top(List<MoveDayStat> days, Func<MoveDayStat, double> score, int k) =>
            days.OrderByDescending(score).ThenByDescending(d => d.Date).ThenByDescending(d => d.AbsReturn)
                .Take(k).Select(d => d.Date).ToList();
        var classicTop = Top(stats, s => s.Score, topK);
        var robustTop = Top(stats, s => s.RobustScore, topK);
        var topOverlap = classicTop.Intersect(robustTop).Count();

        int m = stats.Count;
        var expected = m * TwoSidedTailAtFlag;
        var familyWise = 1 - Math.Pow(1 - TwoSidedTailAtFlag, m);
        return new RobustZComparisonResult(
            m,
            classicFlags.Count, robustFlags.Count, overlap,
            classicFlags.Count - overlap, robustFlags.Count - overlap,
            Math.Min(topK, m), topOverlap,
            classicTop.Count - topOverlap, robustTop.Count - topOverlap,
            expected, familyWise);
    }

    // Standard normal CDF via the Taylor series for erf (machine precision in
    // the range this analysis uses).
    public static double NormalCdf(double x) => 0.5 * (1 + Erf(x / Math.Sqrt(2)));

    private static double Erf(double x)
    {
        var sign = Math.Sign(x);
        x = Math.Abs(x);
        double sum = 0, term = x;
        for (int n = 1; n < 200; n++)
        {
            sum += term;
            term *= -x * x / n * (2.0 * n - 1) / (2.0 * n + 1);
            if (Math.Abs(term) < 1e-18) break;
        }
        sum += term;
        return sign * 2 / Math.Sqrt(Math.PI) * sum;
    }
}
