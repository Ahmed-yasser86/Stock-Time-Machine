using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

// The hand-built edge cases were previously exercised only by the runner.
// These tests pin the behaviour that the report cites. Where a mechanism is
// known to fail a case, the assertion records the failure deliberately as a
// characterisation guard: fixing it should require updating this test.
public class EdgeCaseTests
{
    private static ISimilarityMechanism Find(string name) =>
        MechanismCatalog.All.Single(m => m.Name == name);

    private static double Score(string mechanism, string caseName) =>
        EdgeCaseStudy.Score(Find(mechanism), caseName);

    [Fact]
    public void BroadNarrative_MeanPoolCannotTellMixtureFromParts()
    {
        // A's one cluster is the centroid of B's three distinct narratives.
        Assert.Equal(1.0, Score("mean-pool", "broad-vs-distinct"), 9);
        Assert.True(Score("bidirectional-best-match", "broad-vs-distinct") < 0.7);
        Assert.True(Score("hybrid-refinement", "broad-vs-distinct") < 0.3);
        Assert.True(Score("unbalanced-ot", "broad-vs-distinct") < 0.5);
    }

    [Fact]
    public void DifferentClusterCounts_MassMechanismsSurviveOverSegmentation()
    {
        // Three clean narratives on one side, thirty noisy members on the other.
        Assert.True(Score("mean-pool", "different-cluster-counts") > 0.9);
        Assert.True(Score("unbalanced-ot", "different-cluster-counts") > 0.9);
        Assert.True(Score("bidirectional-best-match", "different-cluster-counts") > 0.8);

        // Known failure of one-to-one matching when granularity differs: only
        // three pairs can be matched, so most of B's mass is called unmatched.
        Assert.True(Score("hybrid-refinement", "different-cluster-counts") < 0.2);
        Assert.True(Score("weighted-jaccard", "different-cluster-counts") < 0.2);
    }

    [Fact]
    public void OutlierDominance_MeanPoolCollapsesWhileOtherMechanismsStayHigher()
    {
        var meanWith = Score("mean-pool", "outlier-dominance-with-outlier");
        var meanWithout = Score("mean-pool", "outlier-dominance-without-outlier");
        Assert.Equal(1.0, meanWithout, 9);
        Assert.True(meanWith < 0.1, $"mean pool with outlier {meanWith}");
        Assert.True(Score("bidirectional-best-match", "outlier-dominance-with-outlier") > meanWith);
        Assert.True(Score("unbalanced-ot", "outlier-dominance-with-outlier") > meanWith);
        Assert.True(Score("sinkhorn", "outlier-dominance-with-outlier") > meanWith);

        // The true match still ranks first for every mechanism, including the
        // one that collapsed: ranking survives, the absolute score does not.
        var (_, ranks) = EdgeCaseStudy.Run();
        Assert.All(ranks, rank => Assert.Equal(1, rank.Rank));
    }

    [Fact]
    public void SingleClusterEach_MatchesCosine_ButJaccardIgnoresMagnitude()
    {
        // Two single clusters at cosine 0.7.
        Assert.Equal(0.7, Score("mean-pool", "single-cluster-each"), 9);
        Assert.Equal(0.7, Score("bidirectional-best-match", "single-cluster-each"), 9);
        Assert.Equal(0.7, Score("chamfer", "single-cluster-each"), 9);
        Assert.Equal(0.7, Score("hybrid-refinement", "single-cluster-each"), 9);
        Assert.Equal(0.85, Score("sinkhorn", "single-cluster-each"), 9);

        // Characterisation: complete set overlap reads as a perfect match even
        // though the clusters are only 0.7 alike.
        Assert.Equal(1.0, Score("weighted-jaccard", "single-cluster-each"), 9);
    }

    [Fact]
    public void InsufficientData_EmptyAndZeroCountClustersAreHandled()
    {
        var empty = new NarrativeSet("empty", Array.Empty<NarrativeCluster>());
        var zeroCount = new NarrativeSet("zero", new[] { new NarrativeCluster(Sets.Axis(8, 0), 0) });
        var one = new NarrativeSet("one", new[] { new NarrativeCluster(Sets.Axis(8, 0), 1) });

        foreach (var mechanism in MechanismCatalog.All.Append(MechanismCatalog.MaxPair))
        {
            Assert.Equal(0.0, mechanism.Compare(empty, one, WeightScheme.Articles).Overall, 9);
            Assert.Equal(0.0, mechanism.Compare(one, empty, WeightScheme.Articles).Overall, 9);
            Assert.Equal(0.0, mechanism.Compare(empty, empty, WeightScheme.Articles).Overall, 9);
            var zero = mechanism.Compare(zeroCount, one, WeightScheme.Articles);
            Assert.True(double.IsFinite(zero.Overall));
            Assert.InRange(zero.Overall, 0.0, 1.0);
        }
    }
}
