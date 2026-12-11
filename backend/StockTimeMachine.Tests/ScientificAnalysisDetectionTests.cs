using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// SCI-008: robust (median/MAD) z beside the classic mean/SD z on the same
// windows; SCI-006: regime agreement against i.i.d. and circular-block nulls.
public class ScientificAnalysisDetectionTests
{
    private static List<PricePoint> Series(IEnumerable<(decimal Close, long Volume)> rows, decimal high, decimal low)
    {
        var list = new List<PricePoint>();
        int i = 0;
        foreach (var (close, volume) in rows)
        {
            list.Add(new PricePoint
            {
                Date = new DateOnly(2026, 1, 1).AddDays(i++),
                Open = close, High = high, Low = low, Close = close, Volume = volume,
            });
        }
        return list;
    }

    private static List<PricePoint> Alternating(int days, decimal basePrice, decimal step)
    {
        var rows = Enumerable.Range(0, days)
            .Select(i => (basePrice + (i % 2 == 0 ? step : 0), 1_000_000L));
        return Series(rows, basePrice + step * 2, basePrice - step);
    }

    [Fact]
    public void RobustScan_MatchesTheProductionScorerOnReturnedMoves()
    {
        var prices = Alternating(80, 100m, 2m);
        var production = MoveScorer.ScoreDays(prices, prices, take: 5);
        var scan = RobustMoveDetection.Scan(prices);
        foreach (var move in production)
        {
            var day = scan.Single(s => s.Date == move.Date);
            Assert.Equal(move.ZScore, Math.Round(day.Z, 2), 10);
            Assert.Equal(move.Score, Math.Round(day.Score, 4), 10);
        }
    }

    [Fact]
    public void RobustScan_FlagsASingleExtremeDay_WhereClassicZIsDiluted()
    {
        // 40 quiet alternating days, then one large jump: the classic SD is
        // inflated by the jump itself, MAD is not.
        // The extreme day sits inside the *baseline* of the next evaluated
        // day: it inflates the classic SD but not the MAD.
        var rows = Enumerable.Range(0, 40)
            .Select(i => (100m + (i % 2 == 0 ? 0.2m : 0m), 1_000_000L))
            .ToList();
        rows.Add((140m, 1_000_000L)); // the outlier
        rows.Add((141m, 1_000_000L)); // evaluated against a baseline holding it
        var prices = Series(rows, 141m, 99m);
        var scan = RobustMoveDetection.Scan(prices);
        var last = scan[^1];
        Assert.True(Math.Abs(last.RobustZ) > Math.Abs(last.Z));
        Assert.True(Math.Abs(last.RobustZ) > 2);
        Assert.True(Math.Abs(last.Z) < 2);
    }

    [Fact]
    public void Compare_CountsDifferingDetections_AndTheMultiplicityFamily()
    {
        var prices = Alternating(60, 100m, 3m);
        var result = RobustMoveDetection.Compare(prices, topK: 5);
        Assert.Equal(39, result.DaysEvaluated); // i >= 21 over 60 rows
        Assert.Equal(result.FlagOverlap + result.FlagOnlyClassic, result.ClassicFlags);
        Assert.Equal(result.FlagOverlap + result.FlagOnlyRobust, result.RobustFlags);
        // Two-sided |z|>2 tail is 4.55%; the family is every evaluated day.
        Assert.Equal(39 * 0.04550026389635842, result.ExpectedFalsePositives, 8);
        Assert.Equal(1 - Math.Pow(1 - 0.04550026389635842, 39), result.FamilyWiseError, 8);
        // Deterministic: no seed involved, same input same output.
        Assert.Equal(result, RobustMoveDetection.Compare(prices, topK: 5));
    }

    [Fact]
    public void RegimeOverlap_PerfectAgreement_IsOneWithASmallPValue()
    {
        var labels = RunLabels(120);
        var result = RegimeOverlapAnalysis.Compare(ToMap(labels), ToMap(labels),
            permutations: 200, seed: 7);
        Assert.Equal(1.0, result.ObservedAgreement, 10);
        Assert.Equal(1.0, result.Kappa, 10);
        Assert.True(result.NaivePValue <= 0.01);
        Assert.True(result.BlockPValue <= 0.01);
        Assert.False(result.NullsDisagree);
    }

    [Fact]
    public void RegimeOverlap_BlockNullIsMoreConservative_ForAutocorrelatedSeries()
    {
        // Long runs, then the second series rotated: i.i.d. shuffling destroys
        // the runs and calls the ~50% agreement surprising; block shuffling
        // keeps them and does not.
        // Long runs keep the autocorrelation-derived blocks long, so the block
        // null has far fewer effective samples than the i.i.d. one.
        var first = RunLabels(120, runLength: 20);
        var second = first.Skip(10).Concat(first.Take(10)).ToArray();
        var result = RegimeOverlapAnalysis.Compare(ToMap(first), ToMap(second),
            permutations: 500, seed: 11);
        Assert.True(result.BlockLength >= 5);
        Assert.True(result.NaivePValue < 0.05);
        Assert.True(result.BlockPValue >= 0.05);
        Assert.True(result.NullsDisagree);
        Assert.True(result.Kappa < 0.5);
    }

    [Fact]
    public void RegimeOverlap_DropsWarmingDays_AndIsSeededDeterministic()
    {
        var first = RunLabels(60);
        var second = RunLabels(60);
        var mapFirst = ToMap(first);
        var mapSecond = ToMap(second);
        mapFirst["2026-01-02"] = MarketRegimes.Warming;
        mapSecond["2026-01-03"] = MarketRegimes.Warming;
        var one = RegimeOverlapAnalysis.Compare(mapFirst, mapSecond, permutations: 100, seed: 3);
        var two = RegimeOverlapAnalysis.Compare(mapFirst, mapSecond, permutations: 100, seed: 3);
        Assert.Equal(58, one.UsableDays); // 60 common days minus the 2 warming dates
        Assert.Equal(one, two);
    }

    private static string[] RunLabels(int days, int runLength = 10) =>
        Enumerable.Range(0, days)
            .Select(i => ((i / runLength) % 3) switch
            {
                0 => MarketRegimes.Calm,
                1 => MarketRegimes.Normal,
                _ => MarketRegimes.Tense,
            })
            .ToArray();

    private static Dictionary<string, string> ToMap(string[] labels)
    {
        var map = new Dictionary<string, string>();
        for (int i = 0; i < labels.Length; i++)
            map[new DateOnly(2026, 1, 1).AddDays(i).ToString("yyyy-MM-dd")] = labels[i];
        return map;
    }
}
