using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// SCI-007: uncertainty-weight sensitivity (+/-25% one-at-a-time and seeded
// Latin hypercube); SCI-015: cosine threshold calibration per representation;
// SCI-002: resemblance permutation null and a temporal calibration split.
public class ScientificAnalysisCalibrationTests
{
    // ---- SCI-007 -------------------------------------------------------

    [Fact]
    public void UncertaintyScore_ReproducesTheProductionComposite()
    {
        // The live MSFT window: coverage 0.4778, conflict 0.2239, instability
        // 0.6536, production weights 0.35/0.35/0.30 -> 44.2.
        var input = new UncertaintyInput(0.4778, true, 0.2239, true, 0.6536, true);
        var score = UncertaintyWeightSensitivity.Score(input, new[] { 0.35, 0.35, 0.30 });
        Assert.Equal(44.2, Math.Round(score, 1), 1);
    }

    [Fact]
    public void UncertaintyScore_RenormalizesOverMeasuredComponentsOnly()
    {
        var input = new UncertaintyInput(1.0, true, 0.0, false, 0.5, true);
        // Only coverage and instability count: (0.35*1 + 0.30*0.5) / 0.65.
        Assert.Equal((0.35 * 1 + 0.30 * 0.5) / 0.65 * 100,
            UncertaintyWeightSensitivity.Score(input, new[] { 0.35, 0.35, 0.30 }), 10);
        var none = new UncertaintyInput(0, false, 0, false, 0, false);
        Assert.Equal(100, UncertaintyWeightSensitivity.Score(none, new[] { 0.35, 0.35, 0.30 }));
    }

    [Fact]
    public void WeightSensitivity_DetectsRankInstabilityWhenComponentsDisagree()
    {
        // Coverage rises while conflict falls: reweighting them reverses the
        // ranking, so Spearman must drop well below 1 for some perturbation.
        var windows = Enumerable.Range(0, 10)
            .Select(i => new UncertaintyInput(i / 10.0, true, 1 - i / 10.0, true, 0.5, true))
            .ToList();
        var result = UncertaintyWeightSensitivity.Run(windows, latinSamples: 200, seed: 13);
        Assert.Equal(10, result.Windows);
        Assert.Equal(6, result.OneAtATime.Count); // 3 weights x 2 directions
        Assert.Contains(result.OneAtATime, p => p.Spearman < 0.5);
        Assert.True(result.LatinSpearmanMin < 1);
        Assert.InRange(result.LatinBandChangeShare, 0, 1);
    }

    [Fact]
    public void WeightSensitivity_IsSeededDeterministic()
    {
        var windows = Enumerable.Range(0, 8)
            .Select(i => new UncertaintyInput(0.1 * i, true, 0.9 - 0.1 * i, true, 0.4, true))
            .ToList();
        var one = UncertaintyWeightSensitivity.Run(windows, latinSamples: 100, seed: 99);
        var two = UncertaintyWeightSensitivity.Run(windows, latinSamples: 100, seed: 99);
        Assert.Equal(one.LatinSpearmanMean, two.LatinSpearmanMean, 12);
        Assert.Equal(one.OneAtATime.Select(p => p.Spearman), two.OneAtATime.Select(p => p.Spearman));
    }

    [Fact]
    public void RollingInputs_UsesTheLiveWindowEvidence_AndStaysBounded()
    {
        var window = new MovesWindow();
        var start = new DateOnly(2026, 4, 1);
        for (int i = 0; i < 45; i++)
            window.WindowPrices.Add(new PricePoint
            {
                Date = start.AddDays(i),
                Open = 100 + i % 3, High = 101 + i % 3, Low = 99 + i % 3,
                Close = 100 + i % 3, Volume = 1_000_000,
            });
        window.EvidenceByDate["2026-04-20"] = new MoveEvidence
        {
            News = { new NewsArticle { Id = "n1", PublishedAt = new DateTime(2026, 4, 20) } },
            Filings = { new SecFiling { AccessionNumber = "a1", FiledAt = new DateTime(2026, 4, 21) } },
            UnavailableLayers = { "social" },
        };
        window.Uncertainty = new UncertaintyIndex
        {
            Components =
            {
                new UncertaintyComponent { Name = "evidence-conflict", Value = 0.2 },
            },
        };

        var inputs = UncertaintyWeightSensitivity.RollingInputs(window);
        Assert.NotEmpty(inputs);
        Assert.All(inputs, input =>
        {
            Assert.InRange(input.Coverage, 0, 1);
            Assert.InRange(input.Instability, 0, 1);
            Assert.Equal(0.2, input.Conflict, 10);
            Assert.True(input.CoverageMeasured && input.ConflictMeasured && input.InstabilityMeasured);
        });
    }

    // ---- SCI-015 -------------------------------------------------------

    private static double[] Axis(int dimensions, int axis, double noise, SeededRandom rng)
    {
        var v = new double[dimensions];
        for (int i = 0; i < dimensions; i++) v[i] = noise * (rng.NextDouble() - 0.5);
        v[axis] += 1;
        var norm = Math.Sqrt(v.Sum(x => x * x));
        return v.Select(x => x / norm).ToArray();
    }

    [Fact]
    public void CosineCalibration_NullIsCrossGroup_AndThresholdHitsTheTargetFpr()
    {
        var rng = new SeededRandom(21);
        var units = new List<(string Group, double[] Vector)>();
        for (int i = 0; i < 60; i++) units.Add(("A", Axis(32, 0, 0.3, rng)));
        for (int i = 0; i < 60; i++) units.Add(("B", Axis(32, 1, 0.3, rng)));

        var result = CosineCalibration.Calibrate("synthetic", units, nullPairs: 5000, seed: 21);
        Assert.Equal("synthetic", result.Representation);
        Assert.Equal(120, result.Units);
        // Orthogonal clusters: cross-group null is near zero, same-group is high.
        Assert.True(result.NullMedian < 0.2);
        Assert.True(result.ObservedMedian > 0.7);
        // 0.85 is far into the null tail, so its implied FPR is tiny.
        Assert.True(result.FalsePositiveRateAt085 < 0.01);
        // The 5%-FPR threshold is much lower than the current cuts.
        Assert.True(result.ThresholdAtFivePercent < 0.70);
        Assert.True(result.GapTo070 < 0);
        Assert.InRange(result.PercentileOf070, 0, 1);
    }

    [Fact]
    public void CosineCalibration_IsSeededDeterministic()
    {
        var rng = new SeededRandom(5);
        var units = Enumerable.Range(0, 40)
            .Select(i => (Group: (i % 2).ToString(), Vector: Axis(16, i % 2, 0.5, rng)))
            .ToList();
        var one = CosineCalibration.Calibrate("x", units, nullPairs: 1000, seed: 5);
        var two = CosineCalibration.Calibrate("x", units, nullPairs: 1000, seed: 5);
        Assert.Equal(one, two);
    }

    // ---- SCI-002 -------------------------------------------------------

    [Fact]
    public void ResemblanceNull_ThresholdPercentileAndFpr_AreConsistent()
    {
        // Two tight clusters with arbitrary labels: label membership carries
        // little information, so a high cut is rarely reached under the null.
        var rng = new SeededRandom(33);
        var units = new List<ResemblanceUnit>();
        for (int i = 0; i < 40; i++)
            units.Add(new ResemblanceUnit($"u{i}", Axis(24, i % 2, 0.6, rng), $"g{i % 2}", null));

        var result = ResemblanceCalibration.PermutationNull(units, permutations: 200, seed: 33);
        Assert.Equal(40, result.Units);
        Assert.InRange(result.ThresholdPercentile070, 0, 1);
        Assert.InRange(result.ThresholdPercentile085, 0, 1);
        Assert.True(result.ThresholdPercentile085 >= result.ThresholdPercentile070);
        Assert.True(result.ImpliedFpr085 <= result.ImpliedFpr070);
    }

    [Fact]
    public void TemporalSplit_CalibratesEarlyAndEvaluatesLate()
    {
        // Real dated units, strong early structure: the calibrated cut should
        // fire often on the later half too (diagnostic, not a guarantee).
        var rng = new SeededRandom(44);
        var start = new DateOnly(2026, 1, 1);
        var units = new List<ResemblanceUnit>();
        for (int i = 0; i < 60; i++)
            units.Add(new ResemblanceUnit($"u{i}", Axis(24, i % 3, 0.25, rng), $"g{i % 3}", start.AddDays(i)));

        var result = ResemblanceCalibration.TemporalSplit(units, targetRate: 0.05, permutations: 200, seed: 44);
        Assert.Equal(30, result.CalibrationUnits);
        Assert.Equal(30, result.EvaluationUnits);
        Assert.InRange(result.CalibratedThreshold, -1, 1);
        Assert.InRange(result.CalibrationRate, 0, 1);
        Assert.InRange(result.EvaluationRate, 0, 1);
        Assert.Equal(0.05, result.TargetRate, 10);
    }

    [Fact]
    public void TemporalSplit_DropsUndatedUnits_AndIsDeterministic()
    {
        var rng = new SeededRandom(8);
        var start = new DateOnly(2026, 1, 1);
        var units = Enumerable.Range(0, 20)
            .Select(i => new ResemblanceUnit($"u{i}", Axis(12, i % 2, 0.4, rng),
                $"g{i % 2}", i < 10 ? start.AddDays(i) : null))
            .ToList();
        var one = ResemblanceCalibration.TemporalSplit(units, 0.05, 50, 8);
        var two = ResemblanceCalibration.TemporalSplit(units, 0.05, 50, 8);
        Assert.Equal(10, one.CalibrationUnits + one.EvaluationUnits);
        Assert.Equal(one, two);
    }
}
