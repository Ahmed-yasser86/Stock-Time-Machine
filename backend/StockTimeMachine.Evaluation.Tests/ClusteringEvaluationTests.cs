using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

// Hand-computed cases for the clustering-evaluation metric layer. Every
// expected number is derived on paper from the definitions, not from a run.
public class ClusteringEvaluationTests
{
    [Fact]
    public void Pairs_HandComputedConfusion()
    {
        // truth   0 0 1 1
        // predict 0 0 0 1
        // same-truth pairs: (0,1) (2,3). same-predicted: (0,1) (0,2) (1,2).
        // TP (0,1)=1, FP (0,2),(1,2)=2, FN (2,3)=1.
        var c = ClusteringEvaluation.Pairs(new[] { 0, 0, 1, 1 }, new[] { 0, 0, 0, 1 });
        Assert.Equal(1, c.TruePositive);
        Assert.Equal(2, c.FalsePositive);
        Assert.Equal(1, c.FalseNegative);
        Assert.Equal(1.0 / 3.0, c.Precision, 12);
        Assert.Equal(0.5, c.Recall, 12);
    }

    [Fact]
    public void Pairs_NoisePredictionIsNeverSameCluster()
    {
        // Two duplicates predicted as noise (-1) must not count as a TP.
        var c = ClusteringEvaluation.Pairs(new[] { 0, 0, 1 }, new[] { -1, -1, 1 });
        Assert.Equal(0, c.TruePositive);
        Assert.Equal(1, c.FalseNegative);
    }

    [Fact]
    public void Pairs_AmbiguousTruthIsExcluded()
    {
        // Article 2 is declared ambiguous (-1): only pair (0,1) is scored.
        var c = ClusteringEvaluation.Pairs(new[] { 0, 0, -1 }, new[] { 0, 0, 0 });
        Assert.Equal(1, c.TruePositive);
        Assert.Equal(0, c.FalsePositive);
        Assert.Equal(0, c.FalseNegative);
    }

    [Fact]
    public void OverSplit_OnlyTheFragmentedNarrativeCounts()
    {
        // truth   0 0 1 1
        // predict 0 1 0 0
        // narrative 0: 2 members in 2 clusters -> 1 - 1/2 = 0.5
        // narrative 1: 2 members in 1 cluster -> 0
        Assert.Equal(0.25, ClusteringEvaluation.OverSplit(new[] { 0, 0, 1, 1 }, new[] { 0, 1, 0, 0 }), 12);
    }

    [Fact]
    public void OverMerge_IsOneMinusSizeWeightedPurity()
    {
        // predicted 0 = {0,2,3} truths {0,1,1} -> purity 2/3
        // predicted 1 = {1}       truth  {0}     -> purity 1
        // weighted: (3 * 2/3 + 1 * 1) / 4 = 0.75 -> over-merge 0.25
        Assert.Equal(0.25, ClusteringEvaluation.OverMerge(new[] { 0, 0, 1, 1 }, new[] { 0, 1, 0, 0 }), 12);
    }

    [Fact]
    public void Metrics_PerfectLabelingScoresPerfect()
    {
        var m = ClusteringEvaluation.Metrics(new[] { 0, 0, 1, 1, 2 }, new[] { 0, 0, 1, 1, 2 });
        Assert.Equal(1.0, m.Ari, 12);
        Assert.Equal(1.0, m.PairF1, 12);
        Assert.Equal(0.0, m.OverSplit, 12);
        Assert.Equal(0.0, m.OverMerge, 12);
        Assert.Equal(3, m.Clusters);
        // Cluster 2 is a singleton: one of five articles.
        Assert.Equal(0.2, m.SingletonRate, 12);
        Assert.Equal(0.0, m.NoiseRate, 12);
    }

    [Fact]
    public void Metrics_AllSingletons_IsZeroAriAgainstABlock()
    {
        var m = ClusteringEvaluation.Metrics(new[] { 0, 0, 0 }, new[] { 0, 1, 2 });
        Assert.Equal(0.0, m.Ari, 12);
        // One narrative spread over three singleton clusters: 1 - 1/3.
        Assert.Equal(2.0 / 3.0, m.OverSplit, 12);
        Assert.Equal(1.0, m.SingletonRate, 12);
    }
}
