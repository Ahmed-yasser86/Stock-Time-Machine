namespace StockTimeMachine;

public sealed record RegimeOverlapResult(
    int CommonDays,
    int UsableDays,
    double ObservedAgreement,
    double Kappa,
    double NaiveExpectedAgreement,
    double NaivePValue,
    double BlockExpectedAgreement,
    double BlockP95Agreement,
    double BlockPValue,
    int BlockLength,
    bool NullsDisagree);

// Chance baseline for "regime overlap" between two picks. With three labels a
// bare agreement percentage is uninterpretable, and an i.i.d. shuffle is the
// wrong null for volatility regimes (they are strongly autocorrelated). This
// reports both: a naive i.i.d. permutation and a circular block permutation
// whose block length comes from the series' own autocorrelation (min 5 days).
public static class RegimeOverlapAnalysis
{
    public const int DefaultPermutations = 1000;
    public const ulong DefaultSeed = 20261211;
    private const double Significance = 0.05;
    private const double MaterialExpectedGap = 0.05;

    public static RegimeOverlapResult Compare(
        IReadOnlyDictionary<string, string> first,
        IReadOnlyDictionary<string, string> second,
        int permutations = DefaultPermutations,
        ulong seed = DefaultSeed)
    {
        var dates = first.Keys.Intersect(second.Keys).OrderBy(d => d, StringComparer.Ordinal).ToList();
        var a = new List<int>();
        var b = new List<int>();
        foreach (var date in dates)
        {
            var la = Encode(first[date]);
            var lb = Encode(second[date]);
            if (la < 0 || lb < 0) continue; // warming / unknown is not a regime
            a.Add(la);
            b.Add(lb);
        }
        int n = a.Count;
        if (n == 0)
            return new RegimeOverlapResult(dates.Count, 0, 0, 0, 0, 1, 0, 0, 1, 0, false);

        double Agreement(IReadOnlyList<int> x, IReadOnlyList<int> y)
        {
            int same = 0;
            for (int i = 0; i < x.Count; i++) if (x[i] == y[i]) same++;
            return (double)same / x.Count;
        }

        var observed = Agreement(a, b);
        var kappa = AnalysisMath.Kappa(a, b, 3);

        // Naive null: i.i.d. shuffle of the second label sequence.
        var naiveRng = new SeededRandom(seed);
        var naive = new double[permutations];
        for (int p = 0; p < permutations; p++)
            naive[p] = Agreement(a, Resampling.Permute(b, naiveRng));

        // Block null: circular blocks sized from the second series' own
        // autocorrelation, so runs survive the permutation.
        var encoded = b.Select(x => (double)x).ToArray();
        var blockLength = AnalysisMath.BlockLengthFromAutocorrelation(
            encoded, minBlock: 5, maxBlock: Math.Max(5, n / 4));
        var blockRng = new SeededRandom(seed ^ 0x9E3779B97F4A7C15UL);
        var block = new double[permutations];
        for (int p = 0; p < permutations; p++)
            block[p] = Agreement(a, Resampling.CircularBlockPermute(b, blockLength, blockRng));

        static double PValue(double[] nulls, double observed) =>
            (1 + nulls.Count(x => x >= observed)) / (1.0 + nulls.Length);

        var naiveP = PValue(naive, observed);
        var blockP = PValue(block, observed);
        var naiveExpected = AnalysisMath.Mean(naive);
        var blockExpected = AnalysisMath.Mean(block);
        var disagree = (naiveP < Significance) != (blockP < Significance)
            || Math.Abs(naiveExpected - blockExpected) > MaterialExpectedGap;

        return new RegimeOverlapResult(
            dates.Count, n, observed, kappa,
            naiveExpected, naiveP,
            blockExpected, AnalysisMath.Quantile(block, 0.95), blockP,
            blockLength, disagree);
    }

    private static int Encode(string label) => label switch
    {
        MarketRegimes.Calm => 0,
        MarketRegimes.Normal => 1,
        MarketRegimes.Tense => 2,
        _ => -1,
    };
}
