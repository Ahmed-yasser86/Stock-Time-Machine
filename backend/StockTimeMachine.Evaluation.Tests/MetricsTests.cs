using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

public class MetricsTests
{
    [Fact]
    public void Auc_PerfectSeparation_IsOne()
    {
        var scores = new[] { 0.1, 0.2, 0.8, 0.9 };
        var labels = new[] { false, false, true, true };
        Assert.Equal(1.0, EvaluationMetrics.RocAuc(scores, labels), 9);
        Assert.Equal(0.0, EvaluationMetrics.RocAuc(scores, labels.Select(l => !l).ToArray()), 9);
    }

    [Fact]
    public void Auc_AllTies_IsHalf()
    {
        var scores = new[] { 0.5, 0.5, 0.5, 0.5 };
        var labels = new[] { false, true, false, true };
        Assert.Equal(0.5, EvaluationMetrics.RocAuc(scores, labels), 9);
    }

    [Fact]
    public void Auc_SingleClass_IsUndefinedZero()
    {
        Assert.Equal(0.0, EvaluationMetrics.RocAuc(new[] { 0.1, 0.2 }, new[] { true, true }), 9);
    }

    [Fact]
    public void AveragePrecision_RewardsEarlyPositives()
    {
        var early = EvaluationMetrics.AveragePrecision(new[] { 0.9, 0.8, 0.2, 0.1 }, new[] { true, true, false, false });
        var late = EvaluationMetrics.AveragePrecision(new[] { 0.9, 0.8, 0.2, 0.1 }, new[] { false, false, true, true });
        Assert.Equal(1.0, early, 9);
        Assert.True(late < early);
        Assert.Equal(1.0, EvaluationMetrics.AveragePrecision(new[] { 0.9, 0.8 }, new[] { true, false }), 9);
    }

    [Fact]
    public void Brier_IsMeanSquaredError()
    {
        Assert.Equal(0.25, EvaluationMetrics.Brier(new[] { 0.5, 0.5 }, new[] { true, false }), 9);
        Assert.Equal(0.0, EvaluationMetrics.Brier(new[] { 1.0, 0.0 }, new[] { true, false }), 9);
    }

    [Fact]
    public void KsUniform_UniformInputs_HaveSmallDistance()
    {
        var uniform = Enumerable.Range(1, 100).Select(i => (i - 0.5) / 100.0).ToList();
        var (distance, pValue) = EvaluationMetrics.KsUniform(uniform);
        Assert.True(distance < 0.06, $"D={distance}");
        Assert.True(pValue > 0.5, $"p={pValue}");
    }

    [Fact]
    public void KsUniform_AllSmallPValues_RejectsUniformity()
    {
        var tiny = Enumerable.Repeat(0.001, 50).ToList();
        var (distance, pValue) = EvaluationMetrics.KsUniform(tiny);
        Assert.True(distance > 0.9, $"D={distance}");
        Assert.True(pValue < 0.01, $"p={pValue}");
    }

    [Fact]
    public void BhAdjust_HandExample_IsMonotoneAndBoundedByQ()
    {
        var p = new[] { 0.01, 0.02, 0.03, 0.04, 0.05 };
        var adjusted = EvaluationMetrics.BhAdjust(p);
        Assert.All(adjusted, q => Assert.Equal(0.05, q, 9));
    }

    [Fact]
    public void BhAdjust_ClassicExample()
    {
        // Benjamini-Hochberg 1995 worked example at q = 0.05.
        var p = new[] { 0.001, 0.008, 0.039, 0.041, 0.042, 0.06, 0.074, 0.205, 0.212, 0.216 };
        var adjusted = EvaluationMetrics.BhAdjust(p);
        // p_(1)=0.001 <= 0.005 and p_(2)=0.008 <= 0.010, p_(3)=0.039 > 0.015:
        // exactly the first two are significant at 0.05.
        Assert.True(adjusted.Take(2).All(q => q <= 0.05));
        Assert.True(adjusted.Skip(2).All(q => q > 0.05));
        Assert.Equal(0.001 * 10.0 / 1.0, adjusted[0], 6);
        Assert.Equal(0.008 * 10.0 / 2.0, adjusted[1], 6);
    }

    [Fact]
    public void FalsePositiveRate_CountsCalls()
    {
        Assert.Equal(0.5, EvaluationMetrics.FalsePositiveRate(new[] { 0.01, 0.2, 0.03, 0.9 }, 0.05), 9);
    }

    [Fact]
    public void KendallTau_IdenticalAndReversed()
    {
        var a = new[] { 1.0, 2.0, 3.0, 4.0 };
        Assert.Equal(1.0, EvaluationMetrics.KendallTau(a, a), 9);
        Assert.Equal(-1.0, EvaluationMetrics.KendallTau(a, a.Reverse().ToArray()), 9);
    }

    [Fact]
    public void BootstrapCi_IsDeterministicForASeed()
    {
        var units = Enumerable.Range(0, 50).Select(i => (double)i).ToList();
        var first = EvaluationMetrics.BootstrapCi(units, xs => xs.Average(), 200, 0.95, 7);
        var second = EvaluationMetrics.BootstrapCi(units, xs => xs.Average(), 200, 0.95, 7);
        Assert.Equal(first, second);
        Assert.True(first.Lower < 24.5 && first.Upper > 24.5);
    }

    [Fact]
    public void Reliability_EmptyBinsAreSkipped()
    {
        var (ece, bins) = EvaluationMetrics.Reliability(
            new[] { 0.05, 0.95, 0.15, 0.85 }, new[] { false, true, false, true }, 10);
        Assert.Equal(4, bins.Sum(b => b.Count));
        Assert.InRange(ece, 0.0, 0.100001);
    }
}
