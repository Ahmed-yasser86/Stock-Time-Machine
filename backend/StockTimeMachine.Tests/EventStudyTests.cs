using Xunit;
using StockTimeMachine.Analysis.EventStudy;

namespace StockTimeMachine.Tests;

// Red-first coverage for the isolated outcome-anchored event study. The
// harness lives in StockTimeMachine.Analysis; nothing here touches the
// production signal path, thresholds or schema.
public class EventStudyTests
{
    // ---- price series and alignment -------------------------------------

    [Fact]
    public void PriceSeries_SortsByDate_DeduplicatesLastWrite_AndIndexes()
    {
        var d = new DateOnly(2025, 1, 2);
        var series = PriceSeries.FromBars("AAA", new[]
        {
            (d.AddDays(2), 12.0),
            (d, 10.0),
            (d.AddDays(1), 11.0),
            (d.AddDays(1), 11.5),
        });

        Assert.Equal(3, series.Count);
        Assert.Equal(new[] { d, d.AddDays(1), d.AddDays(2) }, series.Dates.ToArray());
        Assert.Equal(10.0, series.CloseAt(0));
        Assert.Equal(11.5, series.CloseAt(1));
        Assert.True(series.TryIndex(d.AddDays(2), out var index));
        Assert.Equal(2, index);
        Assert.False(series.TryIndex(d.AddDays(9), out _));
    }

    [Fact]
    public void EqualWeightMarket_IsTheMeanOfAvailableReturns_AndSkipsMissingSymbols()
    {
        var d = new DateOnly(2025, 1, 2);
        var a = PriceSeries.FromBars("AAA", new[] { (d, 100.0), (d.AddDays(1), 110.0), (d.AddDays(2), 121.0) });
        var b = PriceSeries.FromBars("BBB", new[] { (d, 50.0), (d.AddDays(2), 55.0) });

        var market = MarketProxy.EqualWeight(new[] { a, b });

        // Day 1: only AAA has a return (10%). Day 2: AAA (10%) and BBB (10%).
        Assert.Equal(3, market.Count);
        Assert.Equal(100.0, market.CloseAt(0), 6);
        Assert.Equal(110.0, market.CloseAt(1), 6);
        Assert.Equal(121.0, market.CloseAt(2), 6);
    }

    // ---- market model and CAR -------------------------------------------

    [Fact]
    public void EstimationReturnIndexRange_IsStrictlyPreEvent_WithFiveDayGap()
    {
        var (start, end) = MarketModelStudy.EstimationReturnIndexRange(130);

        Assert.Equal(5, start);
        Assert.Equal(124, end);
        // The last estimation return is realized on index 125, five days
        // before the event index 130.
        Assert.Equal(MarketModelStudy.GapDays, 130 - (end + 1));
        Assert.True(end + 1 < 130);
    }

    // A varying benchmark is required: a constant market return leaves beta
    // unidentified (zero benchmark variance), which is correctly rejected.
    private static double[] VaryingMarket(int count) =>
        Enumerable.Range(0, count).Select(i => ((i % 7) - 3) * 0.002).ToArray();

    [Fact]
    public void Car_RecoversAKnownBetaAndAlpha_FromAConstantRatioSeries()
    {
        var marketReturns = VaryingMarket(140);
        var stockReturns = marketReturns.Select(r => 2 * r).ToArray();
        var market = SyntheticFixtures.PricesFromReturns("SPY", marketReturns);
        var stock = SyntheticFixtures.PricesFromReturns("AAA", stockReturns);

        var outcome = MarketModelStudy.Car(stock, market, 130);

        Assert.True(outcome.Included, outcome.Reason);
        Assert.Equal(2.0, outcome.Beta, 6);
        Assert.Equal(0.0, outcome.Alpha, 9);
        Assert.Equal(120, outcome.EstimationPairs);
        Assert.Equal(5, outcome.EventMarketDays);
        Assert.Equal(0.0, outcome.Car, 9);
    }

    [Fact]
    public void Car_IsTheExactSumOfEventWindowAbnormalReturns()
    {
        var marketReturns = VaryingMarket(140);
        var stockReturns = marketReturns.Select(r => 2 * r).ToArray();
        // Return realized on trading index 132 is 3 points above the model.
        stockReturns[132] += 0.03;
        var market = SyntheticFixtures.PricesFromReturns("SPY", marketReturns);
        var stock = SyntheticFixtures.PricesFromReturns("AAA", stockReturns);

        var outcome = MarketModelStudy.Car(stock, market, 130);

        Assert.True(outcome.Included, outcome.Reason);
        Assert.Equal(0.03, outcome.Car, 9);
        Assert.Equal(2.0, outcome.Beta, 6);
    }

    [Fact]
    public void Car_DoesNotLetEventWindowRowsIntoTheEstimationFit()
    {
        var marketReturns = VaryingMarket(140);
        var stockReturns = marketReturns.Select(r => 2 * r).ToArray();
        for (var i = 130; i < 135; i++)
        {
            marketReturns[i] = i % 2 == 0 ? 0.5 : -0.4;
            stockReturns[i] = i % 2 == 0 ? -0.9 : 0.7;
        }
        var market = SyntheticFixtures.PricesFromReturns("SPY", marketReturns);
        var stock = SyntheticFixtures.PricesFromReturns("AAA", stockReturns);

        var outcome = MarketModelStudy.Car(stock, market, 130);

        Assert.True(outcome.Included, outcome.Reason);
        Assert.Equal(2.0, outcome.Beta, 6);
        Assert.Equal(0.0, outcome.Alpha, 9);
    }

    [Fact]
    public void Car_ExcludesAnEventWithTooLittleEstimationHistory()
    {
        var market = SyntheticFixtures.PricesFromReturns("SPY", Enumerable.Repeat(0.01, 40).ToArray());
        var stock = SyntheticFixtures.PricesFromReturns("AAA", Enumerable.Repeat(0.02, 40).ToArray());

        var outcome = MarketModelStudy.Car(stock, market, 38);

        Assert.False(outcome.Included);
        Assert.Equal("insufficient-estimation-pairs", outcome.Reason);
    }

    [Fact]
    public void Car_ExcludesAnEventWithTooFewAlignedBenchmarkDays()
    {
        var marketReturns = VaryingMarket(140);
        var stockReturns = marketReturns.Select(r => 2 * r).ToArray();
        var market = SyntheticFixtures.PricesFromReturns("SPY", marketReturns);
        var stock = SyntheticFixtures.PricesFromReturns("AAA", stockReturns);
        // Drop most benchmark dates inside the event window only, so the
        // estimation window stays intact and the exclusion is about the event.
        var eventDates = stock.Dates.Skip(131).Take(5).ToHashSet();
        var kept = market.Dates.Where((d, i) => !eventDates.Contains(d) || i == 132 || i == 134).ToArray();
        var sparseMarket = PriceSeries.FromBars(
            "SPY", kept.Select(d => (d, market.CloseAt(market.Dates.ToList().IndexOf(d)))));

        var outcome = MarketModelStudy.Car(stock, sparseMarket, 130);

        Assert.False(outcome.Included);
        Assert.Equal("insufficient-event-benchmark-days", outcome.Reason);
    }

    // ---- purging --------------------------------------------------------

    [Fact]
    public void Purge_DropsOverlappingSameCompanySpans_KeepsTheEarliest_AndKeepsOtherCompanies()
    {
        var d = new DateOnly(2025, 1, 2);
        var candidates = new[]
        {
            new EventCandidate("AAA", d, 100),
            new EventCandidate("AAA", d.AddDays(1), 120), // span overlaps index 100
            new EventCandidate("AAA", d.AddDays(2), 300), // far enough apart
            new EventCandidate("BBB", d, 120),            // different company
        };

        var result = EventSelection.Purge(candidates);

        Assert.Equal(3, result.Kept.Count);
        Assert.Equal(1, result.Dropped);
        Assert.Contains(result.Kept, c => c.Symbol == "AAA" && c.Index == 100);
        Assert.DoesNotContain(result.Kept, c => c.Symbol == "AAA" && c.Index == 120);
        Assert.Contains(result.Kept, c => c.Symbol == "BBB");
    }

    // ---- metrics --------------------------------------------------------

    [Fact]
    public void Auc_PerfectSeparation_IsOne_AndReversedIsZero()
    {
        Assert.Equal(1.0, EventStudyStats.Auc(new[] { 3.0, 2.0, 1.0 }, new[] { true, true, false })!.Value, 9);
        Assert.Equal(0.0, EventStudyStats.Auc(new[] { 3.0, 2.0, 1.0 }, new[] { false, false, true })!.Value, 9);
    }

    [Fact]
    public void Auc_HandExample_CountsTiesAsOneHalf()
    {
        // positives at score 1 and 3; negatives at 2 and 4.
        var auc = EventStudyStats.Auc(new[] { 1.0, 2.0, 3.0, 4.0 }, new[] { true, false, true, false });

        Assert.Equal(0.25, auc!.Value, 9);
        Assert.Equal(0.5, EventStudyStats.Auc(new[] { 7.0, 7.0, 7.0 }, new[] { true, false, true })!.Value, 9);
    }

    [Fact]
    public void Auc_IsUndefined_WhenOneClassIsMissing()
    {
        Assert.Null(EventStudyStats.Auc(new[] { 1.0, 2.0 }, new[] { true, true }));
    }

    [Fact]
    public void PrecisionAtK_UsesTheTopKScores_AndRefusesWhenKExceedsN()
    {
        var scores = new[] { 4.0, 3.0, 2.0, 1.0 };
        var positive = new[] { true, true, false, false };

        Assert.Equal(1.0, EventStudyStats.PrecisionAtK(scores, positive, 2)!.Value, 9);
        Assert.Equal(2.0 / 3.0, EventStudyStats.PrecisionAtK(scores, positive, 3)!.Value, 9);
        Assert.Null(EventStudyStats.PrecisionAtK(scores, positive, 5));
    }

    [Fact]
    public void BenjaminiHochberg_MatchesHandComputation_AndIsMonotoneInInputOrder()
    {
        Assert.All(
            EventStudyStats.BenjaminiHochberg(new[] { 0.01, 0.02, 0.03, 0.04, 0.05 }),
            a => Assert.Equal(0.05, a, 10));

        var adjusted = EventStudyStats.BenjaminiHochberg(new[] { 0.04, 0.01, 0.03, 0.02 });
        Assert.Equal(new[] { 0.04, 0.04, 0.04, 0.04 }, adjusted.Select(a => Math.Round(a, 10)).ToArray());
    }

    [Fact]
    public void Wilson_Interval_BracketsTheProportion_AndClampsAtTheBoundaries()
    {
        var (low, high) = EventStudyStats.Wilson(5, 10);
        Assert.Equal(0.2366, low, 3);
        Assert.Equal(0.7634, high, 3);

        var (zeroLow, zeroHigh) = EventStudyStats.Wilson(0, 10);
        Assert.Equal(0.0, zeroLow, 9);
        Assert.True(zeroHigh < 0.3);

        var (allLow, allHigh) = EventStudyStats.Wilson(10, 10);
        Assert.True(allLow > 0.7);
        Assert.Equal(1.0, allHigh, 9);
    }

    [Fact]
    public void CalibrationBins_PartitionEveryEvent_AndSuppressThinBinRates()
    {
        var scores = Enumerable.Range(0, 60).Select(i => (double)i).ToArray();
        var cars = scores.Select(s => s - 30).ToArray(); // half positive

        var bins = EventStudyStats.CalibrationBins(scores, cars, 10);

        Assert.Equal(60, bins.Sum(b => b.Count));
        Assert.Equal(10, bins.Count);
        Assert.All(bins, b =>
        {
            Assert.Equal(6, b.Count);
            Assert.NotNull(b.PositiveShare);
            Assert.True(b.WilsonLow <= b.PositiveShare && b.PositiveShare <= b.WilsonHigh);
        });

        // Fewer than 5 events per bin: a count, never a rate.
        var thin = EventStudyStats.CalibrationBins(new[] { 1.0, 2.0, 3.0 }, new[] { 1.0, 2.0, 3.0 }, 10);
        Assert.All(thin, b => Assert.Null(b.PositiveShare));
    }

    [Fact]
    public void Spearman_IsOneForAMonotoneTransform_AndZeroForAConstant()
    {
        Assert.Equal(1.0, EventStudyStats.Spearman(new[] { 1.0, 2.0, 3.0 }, new[] { 10.0, 20.0, 60.0 }), 9);
        Assert.Equal(0.0, EventStudyStats.Spearman(new[] { 1.0, 2.0, 3.0 }, new[] { 5.0, 5.0, 5.0 }), 9);
    }

    // ---- resampling -----------------------------------------------------

    [Fact]
    public void ClusterBootstrap_IsSeededAndKeepsACompanyTogether()
    {
        var units = new List<(string Cluster, double Value)>
        {
            ("A", 1.0), ("A", 1.0), ("B", 5.0), ("C", 9.0),
        };

        var first = EventStudyStats.ClusterBootstrap(units, xs => xs.Average(), 500, 20261211);
        var second = EventStudyStats.ClusterBootstrap(units, xs => xs.Average(), 500, 20261211);

        Assert.Equal(first.Low, second.Low);
        Assert.Equal(first.High, second.High);
        Assert.NotNull(first.Low);
        Assert.True(first.Low < first.High);
        Assert.True(first.Low <= 4.0 && first.High >= 4.0);
    }

    [Fact]
    public void ClusterBootstrap_DegenerateSample_HasAZeroWidthInterval()
    {
        var units = new List<(string Cluster, double Value)> { ("A", 3.0), ("B", 3.0), ("C", 3.0) };

        var outcome = EventStudyStats.ClusterBootstrap(units, xs => xs.Average(), 200, 7);

        Assert.Equal(3.0, outcome.Low!.Value, 9);
        Assert.Equal(3.0, outcome.High!.Value, 9);
    }

    [Fact]
    public void PermuteScores_APerfectlySeparatingScore_ReachesTheResolutionFloor()
    {
        // 20 distinct scores, positives exactly the top half: no random
        // permutation reaches AUC 1 by accident, so p is the floor 1/(B+1).
        var scores = Enumerable.Range(1, 20).Select(i => (double)i).ToArray();
        var positive = scores.Select(s => s > 10).ToArray();

        var outcome = EventStudyStats.PermuteScores(scores, positive, 200, 20261211);

        Assert.Equal(1.0, outcome.ObservedAuc, 9);
        Assert.Equal(1.0 / 201, outcome.PValue, 9);
        Assert.InRange(outcome.NullMedian, 0.3, 0.7);
    }

    // ---- external anchors ----------------------------------------------

    [Fact]
    public void FixtureAnchorSource_FiltersBySymbolAndDateRange()
    {
        var d = new DateOnly(2025, 3, 1);
        var source = new FixtureAnchorSource(new[]
        {
            new AnchorRecord("AAA", d, AnchorKind.SecFiling, "f1"),
            new AnchorRecord("AAA", d.AddDays(10), AnchorKind.Earnings, "f2"),
            new AnchorRecord("BBB", d, AnchorKind.SecFiling, "f3"),
        });

        var result = source.Load("AAA", d, d.AddDays(5));

        Assert.True(result.Available);
        Assert.Single(result.Anchors);
        Assert.Equal("f1", result.Anchors[0].SourceId);
    }

    [Fact]
    public void CsvAnchorSource_ParsesTheExport_AndReportsUnavailableWhenTheFileIsMissing()
    {
        var dir = Directory.CreateTempSubdirectory("stm-anchors-");
        var path = Path.Combine(dir.FullName, "anchors.csv");
        File.WriteAllLines(path, new[]
        {
            "symbol|date|kind|sourceId",
            "AAA|2025-03-03|SecFiling|acc-1",
            "AAA|2025-04-01|Earnings|earn-1",
            "garbage",
        });

        try
        {
            var loaded = new CsvAnchorSource(path).Load("AAA", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
            Assert.True(loaded.Available);
            Assert.Equal(2, loaded.Anchors.Count);
            Assert.Equal(AnchorKind.Earnings, loaded.Anchors[1].Kind);

            var missing = new CsvAnchorSource(Path.Combine(dir.FullName, "absent.csv"))
                .Load("AAA", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
            Assert.False(missing.Available);
            Assert.Contains("NEEDS-LIVE", missing.Status);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void UnavailableAnchorSource_SaysNeedsLive_AndNeverInventsAnchors()
    {
        var result = new UnavailableAnchorSource("SEC/EDGAR network not reachable; run the documented command.")
            .Load("AAA", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        Assert.False(result.Available);
        Assert.Empty(result.Anchors);
        Assert.Contains("NEEDS-LIVE", result.Status);
    }

    // ---- end to end -----------------------------------------------------

    [Fact]
    public void PlantedSignalFixture_IsRecovered_WithAucAbovePointEight()
    {
        var input = SyntheticFixtures.Planted();
        var options = EventStudyOptions.Default with { Permutations = 2000, BootstrapResamples = 300 };

        var report = EventStudyPipeline.Run(input, options);

        Assert.NotNull(report.Metrics);
        Assert.True(report.Metrics!.Auc > 0.8, $"AUC was {report.Metrics.Auc}");
        Assert.True(report.Metrics.PrecisionAt5 is null or > 0.5);
        var aucTest = report.Family.Single(t => t.Name == "auc");
        Assert.True(aucTest.RawP < 0.05);
        Assert.True(aucTest.AdjustedP < 0.05);
    }

    [Fact]
    public void NullFixture_IsNotManufacturedIntoASignal()
    {
        var input = SyntheticFixtures.Null();
        var options = EventStudyOptions.Default with { Permutations = 2000, BootstrapResamples = 300 };

        var report = EventStudyPipeline.Run(input, options);

        Assert.NotNull(report.Metrics);
        Assert.InRange(report.Metrics!.Auc, 0.4, 0.6);
        Assert.True(report.Family.Single(t => t.Name == "auc").RawP > 0.05);
    }

    [Fact]
    public void TemporalSplit_IsTheEarlierHalfByAnchorDate_AndIsReported()
    {
        var input = SyntheticFixtures.Planted();
        var options = EventStudyOptions.Default with { Permutations = 500, BootstrapResamples = 100 };

        var report = EventStudyPipeline.Run(input, options);

        Assert.Equal(report.IncludedEvents / 2, report.DevelopmentCount);
        Assert.Equal(report.IncludedEvents - report.IncludedEvents / 2, report.ConfirmatoryCount);
        Assert.NotNull(report.SplitDate);
        // A date shared by several events is split by symbol, so the halves
        // can share the cutoff date; they never cross it.
        Assert.All(report.DevelopmentDates, d => Assert.True(d <= report.SplitDate!.Value));
        Assert.All(report.ConfirmatoryDates, d => Assert.True(d >= report.SplitDate!.Value));
    }
}
