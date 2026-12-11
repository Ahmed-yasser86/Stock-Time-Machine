using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

public class MechanismTests
{
    private const int Dim = 16;

    private static IEnumerable<ISimilarityMechanism> Mechanisms() => MechanismCatalog.All;

    [Theory]
    [MemberData(nameof(MechanismData))]
    public void IdenticalSets_ScoreOne(string name)
    {
        var mechanism = Find(name);
        var set = Sets.Set("a",
            Sets.Cluster(Sets.Axis(Dim, 0), 3),
            Sets.Cluster(Sets.AtCosine(Dim, 1, 2, 0.6), 1));
        var result = mechanism.Compare(set, set, WeightScheme.Articles);
        // Entropic OT carries a regularization bias, so "one" is asserted to
        // 1e-3 there; the exact mechanisms are held to 1e-9 in their own tests.
        Assert.InRange(result.Overall, 1.0 - 1e-3, 1.0);
        if (result.Decomposed)
            Assert.InRange(result.Shared, 1.0 - 1e-3, 1.0);
    }

    [Theory]
    [MemberData(nameof(MechanismData))]
    public void EmptySet_ReturnsZero(string name)
    {
        var mechanism = Find(name);
        var empty = Sets.Set("empty");
        var set = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 1));
        Assert.Equal(0.0, mechanism.Compare(empty, set, WeightScheme.Articles).Overall, 9);
        Assert.Equal(0.0, mechanism.Compare(set, empty, WeightScheme.Articles).Overall, 9);
        Assert.Equal(0.0, mechanism.Compare(empty, empty, WeightScheme.Articles).Overall, 9);
    }

    [Theory]
    [MemberData(nameof(MechanismData))]
    public void PermutingClusters_DoesNotChangeScore(string name)
    {
        var mechanism = Find(name);
        var a = Sets.Set("a",
            Sets.Cluster(Sets.Axis(Dim, 0), 5),
            Sets.Cluster(Sets.AtCosine(Dim, 1, 2, 0.7), 2),
            Sets.Cluster(Sets.AtCosine(Dim, 3, 4, 0.4), 1));
        var b = Sets.Set("b",
            Sets.Cluster(Sets.AtCosine(Dim, 0, 3, 0.8), 2),
            Sets.Cluster(Sets.AtCosine(Dim, 1, 5, 0.5), 4),
            Sets.Cluster(Sets.AtCosine(Dim, 6, 7, 0.2), 1),
            Sets.Cluster(Sets.AtCosine(Dim, 2, 4, 0.9), 3));
        var baseline = mechanism.Compare(a, b, WeightScheme.Articles).Overall;
        var shuffledA = a.WithClusters(a.Clusters.Reverse().ToList());
        var shuffledB = b.WithClusters(new[] { b.Clusters[2], b.Clusters[0], b.Clusters[3], b.Clusters[1] });
        Assert.Equal(baseline, mechanism.Compare(shuffledA, shuffledB, WeightScheme.Articles).Overall, 9);
    }

    [Theory]
    [MemberData(nameof(MechanismData))]
    public void ScoresStayInUnitInterval(string name)
    {
        var mechanism = Find(name);
        var a = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 2), Sets.Cluster(Sets.Axis(Dim, 1), 1));
        var b = Sets.Set("b", Sets.Cluster(Sets.AtCosine(Dim, 0, 1, -0.9), 1), Sets.Cluster(Sets.Axis(Dim, 2), 3));
        var result = mechanism.Compare(a, b, WeightScheme.Articles);
        Assert.InRange(result.Overall, name == "mean-pool" ? -1.0 : 0.0, 1.0);
        Assert.True(result.Overall <= 1.0);
        if (result.Decomposed)
        {
            Assert.InRange(result.Shared, 0.0, 1.0);
            Assert.InRange(result.Specific, 0.0, 1.0);
        }
    }

    // The core inflation guarantee: one shared narrative out of ten must not
    // read as a near-perfect company match. Max-pair is the foil that does.
    [Fact]
    public void OneMatchingNarrative_CannotInflateBidirectionalMatch()
    {
        var a = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 10));
        var bClusters = new List<NarrativeCluster> { Sets.Cluster(Sets.Axis(Dim, 0), 1) };
        for (int i = 1; i < 10; i++) bClusters.Add(Sets.Cluster(Sets.Axis(Dim, i), 1));
        var b = Sets.Set("b", bClusters.ToArray());

        var maxPair = MechanismCatalog.MaxPair.Compare(a, b, WeightScheme.Articles).Overall;
        var bbm = Find("bidirectional-best-match").Compare(a, b, WeightScheme.Articles).Overall;
        var hybrid = Find("hybrid-refinement").Compare(a, b, WeightScheme.Articles).Overall;
        var jaccard = Find("weighted-jaccard").Compare(a, b, WeightScheme.Articles).Overall;

        Assert.Equal(1.0, maxPair, 9);
        Assert.True(bbm < 0.25, $"bidirectional best match inflated to {bbm}");
        Assert.True(hybrid < 0.25, $"hybrid inflated to {hybrid}");
        Assert.True(jaccard < 0.25, $"jaccard inflated to {jaccard}");
    }

    [Fact]
    public void AsymmetricMatch_IsPenalized()
    {
        // A is one narrative; B is that narrative plus nine others. A one-sided
        // score would say ~1 from A's side; both sides must agree for high.
        var a = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 1));
        var bClusters = new List<NarrativeCluster> { Sets.Cluster(Sets.Axis(Dim, 0), 1) };
        for (int i = 1; i < 10; i++) bClusters.Add(Sets.Cluster(Sets.Axis(Dim, i), 1));
        var b = Sets.Set("b", bClusters.ToArray());

        var symmetric = Find("bidirectional-best-match").Compare(a, b, WeightScheme.Articles).Overall;
        var chamfer = Find("chamfer").Compare(a, b, WeightScheme.Articles).Overall;
        Assert.True(symmetric < chamfer, $"symmetric {symmetric} should be below one-sided {chamfer}");
    }

    [Fact]
    public void SplittingAClusterIntoEqualDuplicates_DoesNotChangeExactMechanisms()
    {
        var a = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 4), Sets.Cluster(Sets.Axis(Dim, 1), 2));
        var split = Sets.Set("a-split",
            Sets.Cluster(Sets.Axis(Dim, 0), 2), Sets.Cluster(Sets.Axis(Dim, 0), 2),
            Sets.Cluster(Sets.Axis(Dim, 1), 2));
        var b = Sets.Set("b", Sets.Cluster(Sets.AtCosine(Dim, 0, 2, 0.8), 3), Sets.Cluster(Sets.AtCosine(Dim, 1, 3, 0.6), 3));

        foreach (var name in new[] { "mean-pool", "bidirectional-best-match", "chamfer" })
        {
            var mechanism = Find(name);
            var whole = mechanism.Compare(a, b, WeightScheme.Articles).Overall;
            var duplicated = mechanism.Compare(split, b, WeightScheme.Articles).Overall;
            Assert.Equal(whole, duplicated, 6);
        }
    }

    // Entropic OT is NOT exactly invariant to splitting a point into two equal
    // duplicates: the entropy term counts nodes, so the plan shifts. Exact OT
    // would be invariant. The bound is the regularization scale, and the
    // measurement is recorded in POOLING_EVALUATION.md rather than hidden.
    [Fact]
    public void SplittingACluster_ChangesEntropicOtWithinRegularizationScale()
    {
        var a = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 4), Sets.Cluster(Sets.Axis(Dim, 1), 2));
        var split = Sets.Set("a-split",
            Sets.Cluster(Sets.Axis(Dim, 0), 2), Sets.Cluster(Sets.Axis(Dim, 0), 2),
            Sets.Cluster(Sets.Axis(Dim, 1), 2));
        var b = Sets.Set("b", Sets.Cluster(Sets.AtCosine(Dim, 0, 2, 0.8), 3), Sets.Cluster(Sets.AtCosine(Dim, 1, 3, 0.6), 3));
        foreach (var name in new[] { "sinkhorn", "unbalanced-ot" })
        {
            var mechanism = Find(name);
            var whole = mechanism.Compare(a, b, WeightScheme.Articles).Overall;
            var duplicated = mechanism.Compare(split, b, WeightScheme.Articles).Overall;
            Assert.InRange(Math.Abs(whole - duplicated), 0, 0.1);
        }
    }

    [Fact]
    public void DisjointNarratives_HaveNoSharedMass()
    {
        var a = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 5), Sets.Cluster(Sets.Axis(Dim, 1), 5));
        var b = Sets.Set("b", Sets.Cluster(Sets.Axis(Dim, 2), 5), Sets.Cluster(Sets.Axis(Dim, 3), 5));
        foreach (var name in new[] { "bidirectional-best-match", "hybrid-refinement", "weighted-jaccard", "chamfer", "mmd-cosine", "unbalanced-ot", "partial-ot" })
        {
            var result = Find(name).Compare(a, b, WeightScheme.Articles);
            Assert.True(result.Overall < 0.05, $"{name} gave {result.Overall} for disjoint narratives");
            if (result.Decomposed)
                Assert.True(result.Specific > 0.95, $"{name} specific mass {result.Specific} for disjoint narratives");
        }
    }

    [Fact]
    public void WeightScheme_KeepsIdentityAtOne()
    {
        var set = Sets.Set("a", Sets.Cluster(Sets.Axis(Dim, 0), 7), Sets.Cluster(Sets.AtCosine(Dim, 1, 2, 0.5), 2));
        foreach (var mechanism in Mechanisms())
            foreach (var scheme in new[] { WeightScheme.Articles, WeightScheme.SqrtArticles, WeightScheme.Equal })
                Assert.InRange(mechanism.Compare(set, set, scheme).Overall, 1.0 - 1e-3, 1.0);
    }

    public static IEnumerable<object[]> MechanismData() =>
        MechanismCatalog.Names.Select(n => new object[] { n });

    private static ISimilarityMechanism Find(string name) =>
        MechanismCatalog.All.Single(m => m.Name == name);
}
