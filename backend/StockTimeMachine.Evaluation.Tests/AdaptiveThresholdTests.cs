using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

// Hand-computed cases for the adaptive-threshold layer. Every expected number
// is derived from the definitions on paper, not from a run:
//   silhouette      s(i) = (b - a) / max(a, b), cosine distance, singleton = 0
//   stability       mean ARI over subsamples between the full partition and
//                   the partition of the shared units re-clustered
//   selection rules fixed in the AdaptiveRule documentation
public class AdaptiveThresholdTests
{
    private static float[] V(params float[] values) => values;

    private static AdaptivePoint P(double t, int k, double silhouette, double stability) =>
        new(t, k, silhouette, stability);

    [Fact]
    public void Grid_Covers050To090Step005()
    {
        Assert.Equal(new[] { 0.50, 0.55, 0.60, 0.65, 0.70, 0.75, 0.80, 0.85, 0.90 }, AdaptiveThreshold.Grid);
    }

    [Fact]
    public void Silhouette_TwoOrthogonalGroups_IsPerfect()
    {
        // Within-group distance 0, cross-group distance 1: (b-a)/max = 1.
        var vectors = new[] { V(1, 0), V(1, 0), V(0, 1), V(0, 1) };
        Assert.Equal(1.0, AdaptiveThreshold.Silhouette(vectors, new[] { 0, 0, 1, 1 }), 12);
    }

    [Fact]
    public void Silhouette_SingleCluster_IsZero()
    {
        // No other cluster exists, so b is undefined and each point adds 0.
        var vectors = new[] { V(1, 0), V(0, 1), V(1, 1) };
        Assert.Equal(0.0, AdaptiveThreshold.Silhouette(vectors, new[] { 0, 0, 0 }), 12);
    }

    [Fact]
    public void Silhouette_Singletons_AreZero()
    {
        var vectors = new[] { V(1, 0), V(0, 1), V(1, 1) };
        Assert.Equal(0.0, AdaptiveThreshold.Silhouette(vectors, new[] { 0, 1, 2 }), 12);
    }

    [Fact]
    public void Silhouette_TwoClustersWithASingleton_IsTwoThirds()
    {
        // Points 0,1 (same): a = 0, b = 1 -> s = 1. Point 2 (singleton): s = 0.
        // Mean = (1 + 1 + 0) / 3.
        var vectors = new[] { V(1, 0), V(1, 0), V(0, 1) };
        Assert.Equal(2.0 / 3.0, AdaptiveThreshold.Silhouette(vectors, new[] { 0, 0, 1 }), 12);
    }

    [Fact]
    public void Choose_SilhouetteOnly_TakesTheHighestSilhouette()
    {
        var points = new[] { P(0.55, 3, 0.2, 0.9), P(0.65, 2, 0.6, 0.4), P(0.75, 1, 0.4, 0.1) };
        Assert.Equal(1, AdaptiveThreshold.Choose(points, AdaptiveRule.SilhouetteOnly, 0.8));
    }

    [Fact]
    public void Choose_StabilityFirst_TakesTheMostStable()
    {
        var points = new[] { P(0.55, 3, 0.2, 0.9), P(0.65, 2, 0.6, 0.4), P(0.75, 1, 0.4, 0.1) };
        Assert.Equal(0, AdaptiveThreshold.Choose(points, AdaptiveRule.StabilityFirst, 0.8));
    }

    [Fact]
    public void Choose_StabilityConstrained_RejectsTheUnstableHigherSilhouette()
    {
        // Only 0.65 passes stability 0.8, so the brighter 0.55 is excluded.
        var points = new[] { P(0.55, 2, 0.9, 0.3), P(0.65, 3, 0.7, 0.9) };
        Assert.Equal(1, AdaptiveThreshold.Choose(points, AdaptiveRule.StabilityConstrained, 0.8));
    }

    [Fact]
    public void Choose_StabilityConstrained_FallsBackToStabilityWhenNothingPasses()
    {
        var points = new[] { P(0.55, 2, 0.9, 0.3), P(0.65, 3, 0.2, 0.5) };
        Assert.Equal(1, AdaptiveThreshold.Choose(points, AdaptiveRule.StabilityConstrained, 0.8));
    }

    [Fact]
    public void Choose_Utility_BalancesSilhouetteAndStability()
    {
        // normalized silhouette 1, 1/3, 0; normalized stability 0, 1, 0.5
        // utility 0.5, 0.6667, 0.25 -> middle wins.
        var points = new[] { P(0.55, 3, 0.8, 0.2), P(0.65, 2, 0.4, 1.0), P(0.75, 1, 0.2, 0.6) };
        Assert.Equal(1, AdaptiveThreshold.Choose(points, AdaptiveRule.Utility, 0.8));
    }

    [Fact]
    public void Choose_LargestStableK_TakesTheMostGranularStableCut()
    {
        // k = 3 at 0.75 is unstable, so the largest stable non-degenerate k is 2.
        var points = new[] { P(0.55, 1, 0.0, 0.95), P(0.65, 2, 0.3, 0.90), P(0.75, 3, 0.5, 0.60) };
        Assert.Equal(1, AdaptiveThreshold.Choose(points, AdaptiveRule.LargestStableK, 0.8));
    }

    [Fact]
    public void Choose_LargestStableK_FallsBackWhenOnlyTheDegenerateCutIsStable()
    {
        var points = new[] { P(0.55, 1, 0.0, 0.95), P(0.65, 2, 0.3, 0.40) };
        Assert.Equal(0, AdaptiveThreshold.Choose(points, AdaptiveRule.LargestStableK, 0.8));
    }

    [Fact]
    public void Choose_TiesBreakTowardTheHigherThreshold()
    {
        var points = new[] { P(0.55, 2, 0.5, 0.5), P(0.75, 2, 0.5, 0.5) };
        Assert.Equal(1, AdaptiveThreshold.Choose(points, AdaptiveRule.SilhouetteOnly, 0.8));
    }

    [Fact]
    public void Stability_TwoSeparatedGroups_IsOne()
    {
        // Any 80% subsample still contains both groups, and the groups never
        // merge below the cut, so the restricted partition is always identical.
        var vectors = new[] { V(1, 0), V(1, 0), V(1, 0), V(1, 0), V(0, 1), V(0, 1), V(0, 1), V(0, 1) };
        var profile = AdaptiveThreshold.StabilityProfile(vectors, new[] { 0.75 }, 10, 0.8, 7);
        Assert.Equal(1.0, profile[0.75], 12);
    }

    [Fact]
    public void Stability_TrivialSingletonPartition_IsOne()
    {
        // Threshold above every cosine: full and subsample are both all
        // singletons, whose ARI is 1 (same partition, different ids).
        var vectors = new[] { V(1, 0, 0, 0), V(0, 1, 0, 0), V(0, 0, 1, 0), V(0, 0, 0, 1) };
        var profile = AdaptiveThreshold.StabilityProfile(vectors, new[] { 0.999 }, 6, 0.75, 3);
        Assert.Equal(1.0, profile[0.999], 12);
    }

    [Fact]
    public void Stability_AllInOnePartition_IsOne()
    {
        // Four nearly identical articles (every cosine > the 0.30 hierarchy
        // floor) at a threshold below all of them: full and subsample are each
        // one cluster, so the ARI is 1 even though the partition is trivial.
        var vectors = new[] { V(1, 0), V(0.95f, 0.05f), V(0.9f, 0.1f), V(0.85f, 0.15f) };
        var profile = AdaptiveThreshold.StabilityProfile(vectors, new[] { -1.0 }, 6, 0.75, 4);
        Assert.Equal(1.0, profile[-1.0], 12);
    }

    [Fact]
    public void Stability_IsDeterministic_ForTheSameSeed()
    {
        var vectors = new[] { V(1, 0), V(0.9f, 0.1f), V(0.7f, 0.3f), V(0, 1), V(0.1f, 0.9f), V(0.5f, 0.5f) };
        var first = AdaptiveThreshold.StabilityProfile(vectors, new[] { 0.6, 0.75 }, 8, 0.8, 11);
        var second = AdaptiveThreshold.StabilityProfile(vectors, new[] { 0.6, 0.75 }, 8, 0.8, 11);
        Assert.Equal(first[0.6], second[0.6], 12);
        Assert.Equal(first[0.75], second[0.75], 12);
        Assert.InRange(first[0.75], 0, 1);
    }

    [Fact]
    public void SilhouetteArgmax_MatchesExistingSilhouetteThreshold()
    {
        // The adaptive layer must use the same silhouette as the prior harness:
        // re-deriving the argmax over the prior grid must land on the same cut.
        var fixtures = new[]
        {
            ClusteringEvaluation.OneNarrative(3),
            ClusteringEvaluation.ThreeNarratives(0.85, 8, 4),
            ClusteringEvaluation.MixedStress(5).Fixture,
        };
        foreach (var fixture in fixtures)
        {
            var hierarchy = ClusteringEvaluation.AverageHierarchy(fixture.Vectors);
            double bestScore = double.NegativeInfinity, best = 0.75;
            for (var t = ClusteringEvaluation.ThresholdGridStart;
                 t <= ClusteringEvaluation.ThresholdGridEnd + 1e-9;
                 t += ClusteringEvaluation.ThresholdGridStep)
            {
                var score = AdaptiveThreshold.Silhouette(fixture.Vectors, hierarchy.LabelsAt(t));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = t;
                }
            }
            Assert.Equal(ClusteringEvaluation.SilhouetteThreshold(fixture.Vectors), best, 9);
        }
    }

    [Fact]
    public void Select_TwoSeparatedGroups_ChoosesTwoClusters_AndIsDeterministic()
    {
        var vectors = new[] { V(1, 0), V(1, 0), V(1, 0), V(0, 1), V(0, 1), V(0, 1) };
        var first = AdaptiveThreshold.Select(vectors, AdaptiveRule.SilhouetteOnly, 5, 0.8, 9, 0.8);
        var second = AdaptiveThreshold.Select(vectors, AdaptiveRule.SilhouetteOnly, 5, 0.8, 9, 0.8);
        Assert.Equal(2, first.Clusters);
        Assert.Equal(first.Threshold, second.Threshold);
        Assert.Equal(9, first.Grid.Count);
        Assert.Single(first.Grid, p => p.Selected);
    }
}
