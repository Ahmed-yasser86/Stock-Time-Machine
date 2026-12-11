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
        var pre = Weekdays(35);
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
        Assert.Null(result.MedianBeta);
        Assert.Null(result.MedianMarketModelArPct);
        Assert.NotNull(result.MedianMarketAdjustedPct);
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
    public void SectorBenchmarks_MapsKnownSectorsAndRejectsUnknown()
    {
        Assert.Equal("XLK", SectorBenchmarks.EtfForSector("Technology"));
        Assert.Equal("XLF", SectorBenchmarks.EtfForSector("Financials"));
        Assert.Equal("XLV", SectorBenchmarks.EtfForSector("Health Care"));
        Assert.Equal("XLC", SectorBenchmarks.EtfForSector("Communication Services"));
        Assert.Null(SectorBenchmarks.EtfForSector("Nonsense"));
        Assert.Null(SectorBenchmarks.EtfForSector(null));
        Assert.Equal("SPY", SectorBenchmarks.Market);
    }
}
