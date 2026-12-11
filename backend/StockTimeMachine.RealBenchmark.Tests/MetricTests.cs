namespace StockTimeMachine.RealBenchmark.Tests;

public class MetricTests
{
    [Fact]
    public void Prf_hand_computed()
    {
        var scores = new[] { 0.9, 0.8, 0.7, 0.6 };
        var labels = new[] { true, false, true, false };
        var (p, r, f1) = BenchmarkRunner.Prf(scores, labels, 0.75);
        Assert.Equal(0.5, p, 12);
        Assert.Equal(0.5, r, 12);
        Assert.Equal(0.5, f1, 12);
    }

    [Fact]
    public void Best_threshold_maximizes_f1_on_given_split()
    {
        var scores = new[] { 0.9, 0.8, 0.7, 0.2 };
        var labels = new[] { true, true, false, false };
        var threshold = BenchmarkRunner.BestThreshold(scores, labels);
        Assert.True(threshold <= 0.8 && threshold > 0.7);
    }

    [Fact]
    public void Nmi_is_one_for_identical_partitions_and_zero_for_independent_blocks()
    {
        var a = new[] { 0, 0, 1, 1 };
        Assert.Equal(1.0, ClusteringMetrics.NormalizedMutualInformation(a, a), 12);
        var b = new[] { 0, 1, 0, 1 };
        Assert.Equal(0.0, ClusteringMetrics.NormalizedMutualInformation(a, b), 12);
    }

    [Fact]
    public void Average_linkage_recovers_two_blocks()
    {
        var similarity = new double[4, 4];
        for (int i = 0; i < 4; i++) similarity[i, i] = 1;
        foreach (var (i, j) in new[] { (0, 1), (2, 3) })
            similarity[i, j] = similarity[j, i] = 0.9;
        var labels = ClusteringMetrics.AverageLinkageToK(similarity, 2);
        Assert.Equal(labels[0], labels[1]);
        Assert.Equal(labels[2], labels[3]);
        Assert.NotEqual(labels[0], labels[2]);
    }

    [Fact]
    public void Standard_ari_agrees_with_production_helper()
    {
        var a = new[] { 0, 0, 1, 1 };
        var b = new[] { 0, 1, 0, 1 };
        Assert.Equal(-0.5, StockTimeMachine.StructuralInvariance.AdjustedRandIndex(a, b), 12);
    }
}
