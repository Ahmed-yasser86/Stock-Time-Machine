using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Aftermath math: fixed +5 trading-day horizon (primary), variable
// first→last window (secondary), benchmark-adjusted and market-model excess
// returns, and honest degradation when data is thin. Pure over supplied rows.
public class AftermathAnalysisTests
{
    private static DateOnly Day(int offset) => new DateOnly(2026, 1, 1).AddDays(offset);

    // Consecutive weekdays starting at offset: real trading-day spacing
    // without depending on a market calendar.
    private static List<DateOnly> Weekdays(int count, int startOffset = 0)
    {
        var days = new List<DateOnly>();
        var d = Day(startOffset);
        while (days.Count < count)
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                days.Add(d);
            d = d.AddDays(1);
        }
        return days;
    }

    private static PricePoint Point(DateOnly date, decimal close) =>
        new() { Date = date, Close = close, CompanySymbol = "TEST" };

    private static Dictionary<DateOnly, decimal> Series(IReadOnlyList<DateOnly> dates, Func<int, decimal> close) =>
        dates.Select((d, i) => (Date: d, Close: close(i))).ToDictionary(x => x.Date, x => x.Close);

    // Flat benchmark through the pre-peak window (so return pairs exist) and a
    // known move over the five post-peak days.
    private static Dictionary<DateOnly, decimal> FlatThenMove(
        IReadOnlyList<DateOnly> pre, IReadOnlyList<DateOnly> post, decimal step)
    {
        var series = pre.ToDictionary(d => d, _ => 100m);
        for (var i = 0; i < post.Count; i++)
            series[post[i]] = 100m + step * (i + 1);
        return series;
    }

    private static AftermathCaseData Case(
        IReadOnlyList<PricePoint> stock,
        IReadOnlyDictionary<DateOnly, decimal> market,
        IReadOnlyDictionary<DateOnly, decimal>? sector = null,
        IReadOnlyList<HypeCaseReaction>? reaction = null,
        DateOnly? peak = null) =>
        new(
            "TEST:2026-01-01",
            "TEST",
            peak ?? stock[^1].Date,
            reaction ?? stock.TakeLast(5).Select(p => new HypeCaseReaction { Date = p.Date, Close = p.Close }).ToList(),
            stock,
            market,
            sector);

    // Peak is the 130th weekday; 130 pre-peak closes give a full 120-return
    // estimation window after the 5-day gap.
    private static (List<PricePoint> Stock, Dictionary<DateOnly, decimal> Market, DateOnly Peak)
        LinearSeries(double beta, double alpha, int preDays = 130, int postDays = 5)
    {
        var days = Weekdays(preDays + 1 + postDays);
        var peak = days[preDays];
        var stock = new List<PricePoint>();
        var market = new Dictionary<DateOnly, decimal>();
        decimal stockClose = 100m, marketClose = 100m;
        for (var i = 0; i < days.Count; i++)
        {
            if (i > 0)
            {
                // Deterministic, varied benchmark return; stock follows the
                // market model exactly so OLS recovers alpha/beta.
                var x = (double)((i % 7) - 3) / 100.0 + 0.0005;
                var y = alpha + beta * x;
                marketClose = Math.Round(marketClose * (decimal)(1 + x), 4);
                stockClose = Math.Round(stockClose * (decimal)(1 + y), 4);
            }
            market[days[i]] = marketClose;
            stock.Add(Point(days[i], stockClose));
        }
        return (stock, market, peak);
    }

    [Fact]
    public void Analyze_FiveDayHorizon_UsesFifthPostPeakClose()
    {
        var pre = Weekdays(10);
        var post = Weekdays(5, startOffset: 14);
        var peak = pre[^1];
        var stock = pre.Select((d, i) => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 101m), Point(post[1], 102m), Point(post[2], 103m),
            Point(post[3], 104m), Point(post[4], 105m),
        }).ToList();

        var result = AftermathAnalyzer.Analyze(new[]
        {
            Case(stock, new Dictionary<DateOnly, decimal>(), peak: peak),
        });

        Assert.Equal(5, result.HorizonTradingDays);
        Assert.Equal(1, result.CasesAtHorizon);
        Assert.Equal(0, result.CasesIncompleteHorizon);
        Assert.Equal(5m, result.MedianHorizonMovePct);
        Assert.Equal(5m, result.HorizonObservedHighPct);
    }

    [Fact]
    public void Analyze_FewerThanFivePostPeakCloses_LabelsIncompleteNeverPads()
    {
        var pre = Weekdays(10);
        var post = Weekdays(3, startOffset: 14);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m))
            .Concat(post.Select((d, i) => Point(d, 101m + i))).ToList();

        var result = AftermathAnalyzer.Analyze(new[]
        {
            Case(stock, new Dictionary<DateOnly, decimal>(), peak: peak),
        });

        Assert.Equal(0, result.CasesAtHorizon);
        Assert.Equal(1, result.CasesIncompleteHorizon);
        Assert.Null(result.MedianHorizonMovePct);
        // The variable first→last figure survives as the labeled secondary.
        Assert.Equal(1, result.CasesWithVariableWindow);
        Assert.Equal(3m, result.MedianVariableMovePct);
    }

    [Fact]
    public void Analyze_MarketAdjusted_SubtractsSpyReturn()
    {
        var pre = Weekdays(40);
        var post = Weekdays(5, startOffset: 60);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = FlatThenMove(pre, post, step: 1m);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        // Stock +10%; SPY from 100 to 105 = +5%.
        Assert.Equal("market-adjusted", result.AdjustmentStatus);
        Assert.Equal(5m, result.MedianMarketAdjustedPct);
    }

    [Fact]
    public void Analyze_SectorAdjusted_ReportedAlongsideMarket()
    {
        var pre = Weekdays(40);
        var post = Weekdays(5, startOffset: 60);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = FlatThenMove(pre, post, step: 1m);
        var sector = FlatThenMove(pre, post, step: 2m);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, sector, peak: peak) });

        Assert.Equal(5m, result.MedianMarketAdjustedPct);
        // Sector +10%: stock +10% → sector-adjusted 0%.
        Assert.Equal(0m, result.MedianSectorAdjustedPct);
        Assert.Equal(1, result.CasesSectorAdjusted);
    }

    [Fact]
    public void Analyze_MarketModel_RecoversAlphaBetaAndAbnormalReturn()
    {
        var (stock, market, peak) = LinearSeries(beta: 1.5, alpha: 0.001);
        var post = stock.Where(p => p.Date > peak).ToList();
        // Event-window benchmark +2% while stock moves +10%: the model's
        // expected move is alpha + beta*0.02, so AR is the residual.
        var horizonMarketDates = new[] { peak }.Concat(post.Select(p => p.Date)).ToList();
        decimal bench = 100m;
        var marketFull = new Dictionary<DateOnly, decimal>(market);
        marketFull[peak] = bench;
        foreach (var d in horizonMarketDates.Skip(1))
        {
            bench = Math.Round(bench * 1.004m, 4);
            marketFull[d] = bench;
        }

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, marketFull, peak: peak) });

        Assert.Equal("market-model", result.AdjustmentStatus);
        Assert.NotNull(result.MedianBeta);
        Assert.Equal(1.5, result.MedianBeta!.Value, 1);
        Assert.NotNull(result.MedianR2);
        Assert.True(result.MedianR2!.Value > 0.99);
        Assert.Equal(1, result.CasesMarketModel);
        Assert.NotNull(result.MedianMarketModelArPct);
    }

    [Fact]
    public void Analyze_ThirtyEstimationPairs_DegradesToMarketAdjusted()
    {
        var pre = Weekdays(36);
        var post = Weekdays(5, startOffset: 55);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = FlatThenMove(pre, post, step: 1m);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal("market-adjusted", result.AdjustmentStatus);
        Assert.Equal(30, result.MedianEstimationPairs);
        Assert.Null(result.MedianBeta);
        Assert.Null(result.MedianMarketModelArPct);
        Assert.NotNull(result.MedianMarketAdjustedPct);
    }

    [Theory]
    [InlineData(65, 59, 0)] // 59 pairs: market-adjusted only
    [InlineData(66, 60, 1)] // 60 pairs: market model engages
    public void Analyze_MarketModelPairBoundary(int preDays, int expectedPairs, int expectedModelCases)
    {
        var pre = Weekdays(preDays);
        var post = Weekdays(5, startOffset: 300);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = Series(pre.Concat(post).ToList(), i => 100m + i % 5);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal(expectedPairs, result.MedianEstimationPairs);
        Assert.Equal(expectedModelCases, result.CasesMarketModel);
    }

    [Theory]
    [InlineData(25, 19, "unadjusted")]      // 19 pairs: raw, labeled
    [InlineData(26, 20, "market-adjusted")] // 20 pairs: market-adjusted
    public void Analyze_MarketAdjustedPairBoundary(int preDays, int expectedPairs, string expectedStatus)
    {
        var pre = Weekdays(preDays);
        var post = Weekdays(5, startOffset: 300);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = FlatThenMove(pre, post, step: 1m);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal(expectedPairs, result.MedianEstimationPairs);
        Assert.Equal(expectedStatus, result.AdjustmentStatus);
    }

    [Fact]
    public void Analyze_MarketModelHighBetaStandardError_FlagsUnreliable()
    {
        // 60 pairs with a low signal-to-noise ratio: R² and beta stay in the
        // accepted range but the slope is imprecise (SE > 0.5·|beta|).
        const int n = 60;
        var pre = Weekdays(66);
        var post = Weekdays(5, startOffset: 300);
        var peak = pre[^1];
        var stock = new List<PricePoint>();
        var market = new Dictionary<DateOnly, decimal>();
        decimal stockClose = 100m, marketClose = 100m;
        var sxx = 0.0;
        for (var i = 0; i < n; i++)
            sxx += Math.Pow(0.01 * Math.Sin(2 * Math.PI * i / n), 2);
        const double targetR2 = 0.058;
        var noise = Math.Sqrt(sxx * (1 - targetR2) / targetR2 / 15); // Σcos² = n/2
        for (var i = 0; i < pre.Count; i++)
        {
            var k = i % n;
            var x = 0.01 * Math.Sin(2 * Math.PI * k / n);
            var y = 0.001 + x + noise * Math.Cos(2 * Math.PI * k / n);
            marketClose = Math.Round(marketClose * (decimal)(1 + x), 6);
            stockClose = Math.Round(stockClose * (decimal)(1 + y), 6);
            market[pre[i]] = marketClose;
            stock.Add(Point(pre[i], stockClose));
        }
        foreach (var d in post)
        {
            market[d] = marketClose;
            stock.Add(Point(d, stockClose));
        }

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal("unreliable", result.AdjustmentStatus);
        Assert.NotNull(result.MedianBeta);
        Assert.NotNull(result.MedianBetaStandardError);
        Assert.True(result.MedianBetaStandardError > 0.5 * Math.Abs(result.MedianBeta!.Value));
        Assert.Contains("SE(beta)", result.Limitation);
    }

    [Fact]
    public void EstimationReturnIndexRange_EnforcesFiveDayGapAndClampsAtStart()
    {
        var (start, end) = AftermathAnalyzer.EstimationReturnIndexRange(200);
        Assert.Equal(75, start);   // 200 − 125
        Assert.Equal(194, end);    // 200 − 6
        Assert.Equal(120, end - start + 1);
        // The last realized return uses closes 194 → 195: exactly 5 trading
        // days before the peak.
        Assert.Equal(AftermathAnalyzer.EstimationGapDays, 200 - (end + 1));

        var clamped = AftermathAnalyzer.EstimationReturnIndexRange(10);
        Assert.Equal(0, clamped.Start);
        Assert.Equal(4, clamped.End);
    }

    [Theory]
    [InlineData(126, 120)] // full window: 120 returns
    [InlineData(125, 119)] // one close short: the 5-day gap costs a return
    public void Analyze_EstimationWindow_ExcludesFiveClosesBeforePeak(int preDays, int expectedPairs)
    {
        var pre = Weekdays(preDays);
        var post = Weekdays(5, startOffset: 300);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = Series(pre.Concat(post).ToList(), i => 100m + i % 5);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal(expectedPairs, result.MedianEstimationPairs);
    }

    [Fact]
    public void Analyze_FewerThanTwentyPairs_IsUnadjustedWithReason()
    {
        var pre = Weekdays(8);
        var post = Weekdays(5, startOffset: 20);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 101m), Point(post[1], 102m), Point(post[2], 103m),
            Point(post[3], 104m), Point(post[4], 105m),
        }).ToList();
        var market = Series(new[] { peak }.Concat(post).ToList(), i => i == 0 ? 100m : 100m + i);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.Null(result.MedianMarketAdjustedPct);
        Assert.NotNull(result.MedianHorizonMovePct);
        Assert.Contains("estimation", result.Limitation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Analyze_BenchmarkUnavailable_DegradesToLabeledUnadjusted()
    {
        var pre = Weekdays(130);
        var post = Weekdays(5, startOffset: 200);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 101m), Point(post[1], 102m), Point(post[2], 103m),
            Point(post[3], 104m), Point(post[4], 105m),
        }).ToList();

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, new Dictionary<DateOnly, decimal>(), peak: peak) });

        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.Equal(5m, result.MedianHorizonMovePct);
        Assert.Contains("benchmark", result.Limitation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Analyze_NoPrePeakHistory_NeverUsesEventWindowForEstimation()
    {
        var peak = Weekdays(1)[0];
        var post = Weekdays(10, startOffset: 5);
        var stock = post.Select((d, i) => Point(d, 100m + i)).ToList();

        var result = AftermathAnalyzer.Analyze(new[]
        {
            Case(stock, Series(post, i => 100m + i), peak: peak),
        });

        // No baseline close at the peak and no pre-event returns: nothing may
        // be estimated from the post-peak rows.
        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.Equal(0, result.CasesAtHorizon);
        Assert.Equal(1, result.CasesIncompleteHorizon);
    }

    [Fact]
    public void Analyze_InnerJoinOnDates_DoesNotForwardFillMissingBenchmarkDay()
    {
        var pre = Weekdays(40);
        var post = Weekdays(5, startOffset: 60);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        // Full pre-peak series, but the horizon day itself is absent: the
        // return cannot be adjusted across the gap and is never forward-filled.
        var market = pre.ToDictionary(d => d, _ => 100m);
        for (var i = 0; i < 4; i++)
            market[post[i]] = 100m + i + 1;

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.NotNull(result.MedianHorizonMovePct);
    }

    [Fact]
    public void Analyze_LowR2_FlagsUnreliable()
    {
        var days = Weekdays(136);
        var peak = days[130];
        // Stock zig-zags deterministically while the market trends: R² ≈ 0.
        var stock = days.Select((d, i) => Point(d, 100m + (i % 2 == 0 ? i : -i))).ToList();
        var market = Series(days, i => 100m + i);

        var result = AftermathAnalyzer.Analyze(new[]
        {
            new AftermathCaseData("X", "TEST", peak,
                days.Skip(131).Take(5).Select((d, i) => new HypeCaseReaction { Date = d, Close = stock[i + 131].Close }).ToList(),
                stock, market, null),
        });

        Assert.Equal("unreliable", result.AdjustmentStatus);
    }

    [Fact]
    public void Analyze_BetaOutsideRange_FlagsUnreliable()
    {
        var (stock, market, peak) = LinearSeries(beta: 5.0, alpha: 0);
        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal("unreliable", result.AdjustmentStatus);
        Assert.NotNull(result.MedianBeta);
    }

    [Fact]
    public void Analyze_Empty_ReturnsEmptySummary()
    {
        var result = AftermathAnalyzer.Analyze(Array.Empty<AftermathCaseData>());

        Assert.Equal(0, result.CasesConsidered);
        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.Null(result.MedianHorizonMovePct);
        Assert.Null(result.MedianVariableMovePct);
    }

    [Fact]
    public void Analyze_MarketModel_AlphaIsScaledOverFiveDayHorizon()
    {
        var (stock, market, peak) = LinearSeries(beta: 1.5, alpha: 0.001);
        var peakClose = stock.Single(p => p.Date == peak).Close;
        var post = stock.Where(p => p.Date > peak).Select(p => p.Date).ToList();
        var stockFull = stock.Where(p => p.Date <= peak).ToList();
        for (var i = 0; i < post.Count; i++)
            stockFull.Add(Point(post[i], peakClose * (1m + 0.02m * (i + 1)))); // 5th = +10%
        var marketFull = new Dictionary<DateOnly, decimal>(market) { [peak] = 100m };
        for (var i = 0; i < post.Count; i++)
            marketFull[post[i]] = 100m + 0.4m * (i + 1); // 5th = +2%

        var result = AftermathAnalyzer.Analyze(new[] { Case(stockFull, marketFull, peak: peak) });

        Assert.Equal("market-model", result.AdjustmentStatus);
        Assert.Equal(1.5, result.MedianBeta!.Value, 1);
        // 5-day expected return = 5*alpha + beta*Rm = 0.005 + 0.03 = 0.035,
        // so the abnormal return is 10% - 3.5% = 6.5% (not 10% - 3.1%).
        Assert.NotNull(result.MedianMarketModelArPct);
        Assert.Equal(6.5m, result.MedianMarketModelArPct!.Value, 1);
    }

    [Fact]
    public void Analyze_SectorFigure_OnlyShownAlongsideMarketAdjustment()
    {
        var pre = Weekdays(40);
        var post = Weekdays(5, startOffset: 60);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m)).Concat(new[]
        {
            Point(post[0], 102m), Point(post[1], 104m), Point(post[2], 106m),
            Point(post[3], 108m), Point(post[4], 110m),
        }).ToList();
        var market = FlatThenMove(pre, post, step: 1m);
        market.Remove(post[4]); // horizon market close missing
        var sector = FlatThenMove(pre, post, step: 2m);

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, sector, peak: peak) });

        // A sector figure must never be displayed under an "unadjusted" label.
        Assert.Equal("unadjusted", result.AdjustmentStatus);
        Assert.Null(result.MedianSectorAdjustedPct);
    }

    [Fact]
    public void Analyze_ZeroBenchmarkVariance_DoesNotClaimInsufficientPairs()
    {
        var pre = Weekdays(130);
        var post = Weekdays(5, startOffset: 200);
        var peak = pre[^1];
        var stock = pre.Select(d => Point(d, 100m))
            .Concat(post.Select((d, i) => Point(d, 101m + i))).ToList();
        var market = pre.ToDictionary(d => d, _ => 100m);
        for (var i = 0; i < post.Count; i++)
            market[post[i]] = 100m + i + 1;

        var result = AftermathAnalyzer.Analyze(new[] { Case(stock, market, peak: peak) });

        Assert.Equal("market-adjusted", result.AdjustmentStatus);
        Assert.NotNull(result.Limitation);
        // 120 pairs exist: the fit failed for zero benchmark variance, and the
        // text must not blame a pair shortage.
        Assert.DoesNotContain("< 60", result.Limitation);
        Assert.Contains("could not be estimated", result.Limitation, StringComparison.OrdinalIgnoreCase);
    }

    // Every sector the shipped directory uses must resolve; the full GICS set
    // is covered so a new directory label cannot silently lose its ETF.
    [Theory]
    [InlineData("Technology", "XLK")]
    [InlineData("Communication Services", "XLC")]
    [InlineData("Consumer Discretionary", "XLY")]
    [InlineData("Consumer Staples", "XLP")]
    [InlineData("Financials", "XLF")]
    [InlineData("Health Care", "XLV")]
    [InlineData("Energy", "XLE")]
    [InlineData("Industrials", "XLI")]
    [InlineData("Materials", "XLB")]
    [InlineData("Utilities", "XLU")]
    [InlineData("Real Estate", "XLRE")]
    public void SectorBenchmarks_MapsEveryDirectorySector(string sector, string etf)
    {
        Assert.Equal(etf, SectorBenchmarks.EtfForSector(sector));
        Assert.Equal("SPY", SectorBenchmarks.Market);
    }

    [Fact]
    public void SectorBenchmarks_RejectsUnknownAndEmpty()
    {
        Assert.Null(SectorBenchmarks.EtfForSector("Nonsense"));
        Assert.Null(SectorBenchmarks.EtfForSector(null));
        Assert.Null(SectorBenchmarks.EtfForSector("  "));
    }
}
