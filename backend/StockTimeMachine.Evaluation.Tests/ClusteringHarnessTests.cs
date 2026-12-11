using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

// Correctness of the evaluation harness itself: the merge hierarchy must
// reproduce the production greedy clustering at its threshold, fixtures must
// be reproducible and carry the declared structure, and each alternative must
// behave as its definition says on hand-computable geometry.
public class ClusteringHarnessTests
{
    private static bool SamePartition(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            for (int j = 0; j < a.Count; j++)
                if ((a[i] == a[j]) != (b[i] == b[j])) return false;
        return true;
    }

    private static int[] ProductionLabels(IReadOnlyList<float[]> vectors)
    {
        var clusters = EmbeddingClustering.Cluster(vectors);
        var labels = new int[vectors.Count];
        for (int c = 0; c < clusters.Count; c++)
            foreach (var index in clusters[c]) labels[index] = c;
        return labels;
    }

    [Fact]
    public void AverageHierarchy_AtProductionThreshold_MatchesProduction()
    {
        var cases = new List<IReadOnlyList<float[]>>
        {
            ClusteringEvaluation.OneNarrative(1).Vectors,
            ClusteringEvaluation.ThreeNarratives(0.75, 10, 2).Vectors,
            ClusteringEvaluation.ThreeNarratives(0.85, 6, 3, addBridge: true).Vectors,
            ClusteringEvaluation.MixedStress(4).Fixture.Vectors,
        };
        foreach (var vectors in cases)
        {
            var production = ProductionLabels(vectors);
            var mirrored = ClusteringEvaluation.AverageHierarchy(vectors)
                .LabelsAt(EmbeddingClustering.SimilarityThreshold);
            Assert.True(SamePartition(production, mirrored), "hierarchy replay diverged from production at 0.75");
        }
    }

    [Fact]
    public void Fixtures_AreReproducible_AndDeclareExpectedStructure()
    {
        var first = ClusteringEvaluation.MixedStress(7).Fixture;
        var second = ClusteringEvaluation.MixedStress(7).Fixture;
        Assert.Equal(first.ThreadLabels, second.ThreadLabels);
        Assert.Equal(first.Vectors.Count, second.Vectors.Count);
        for (int i = 0; i < first.Vectors.Count; i++)
            Assert.Equal(first.Vectors[i], second.Vectors[i]);

        // Different seed draws different vectors.
        var other = ClusteringEvaluation.MixedStress(8).Fixture;
        Assert.NotEqual(first.Vectors[0], other.Vectors[0]);

        // Declared structure is present: a broad family with two threads, a
        // related distinct narrative, exact duplicates and ambiguous bridges.
        Assert.Equal(2, first.ThreadLabels.Where((_, i) => first.FamilyLabels[i] == 0).Distinct().Count());
        Assert.Equal(6, first.ThreadLabels.Count(l => l == 3));
        var maxCopies = first.Vectors.Max(v => first.Vectors.Count(w => w.SequenceEqual(v)));
        Assert.True(maxCopies >= 5, $"expected at least five exact wire copies, largest group was {maxCopies}");
        Assert.Equal(2, first.Ambiguous.Count);

        // A is one narrative; B is three.
        Assert.Single(ClusteringEvaluation.OneNarrative(1).ThreadLabels.Distinct());
        Assert.Equal(3, ClusteringEvaluation.ThreeNarratives(0.7, 5, 1).ThreadLabels.Distinct().Count());
    }

    [Fact]
    public void SingleLinkage_ChainsThroughABridge_WhereAverageDoesNot()
    {
        // Same geometry as the production chaining regression: p1@0, p2@20,
        // q1@55, q2@75. p2-q1 = cos 35 = 0.819 chains under single linkage.
        static float[] At(double degrees) =>
            new[] { (float)Math.Cos(degrees * Math.PI / 180), (float)Math.Sin(degrees * Math.PI / 180) };
        var vectors = new[] { At(0), At(20), At(55), At(75) };

        var single = ClusteringEvaluation.BuildHierarchy(vectors, ClusteringEvaluation.Linkage.Single, 0.30)
            .LabelsAt(0.75);
        var average = ClusteringEvaluation.AverageHierarchy(vectors).LabelsAt(0.75);

        Assert.Single(single.Distinct());
        Assert.Equal(2, average.Distinct().Count());
    }

    [Fact]
    public void OtsuThreshold_FallsBetweenTwoModes()
    {
        // Two tight groups of 6 around opposite axes: within ~1.0, cross ~0.
        var rng = new SeededRandom(11);
        var vectors = new List<float[]>();
        for (int g = 0; g < 2; g++)
            for (int i = 0; i < 6; i++)
            {
                var v = new float[8];
                v[g] = 1;
                for (int k = 0; k < 8; k++) v[k] += (float)(0.05 * (rng.NextDouble() - 0.5));
                vectors.Add(v);
            }
        var threshold = ClusteringEvaluation.OtsuThreshold(vectors);
        Assert.InRange(threshold, 0.2, 0.8);
    }

    [Fact]
    public void DensityMst_FindsDenseGroups_AndMarksOutlierAsNoise()
    {
        var rng = new SeededRandom(5);
        var vectors = new List<float[]>();
        for (int g = 0; g < 2; g++)
            for (int i = 0; i < 6; i++)
            {
                var v = new float[16];
                v[g] = 1;
                for (int k = 0; k < 16; k++) v[k] += (float)(0.08 * (rng.NextDouble() - 0.5));
                vectors.Add(v);
            }
        var outlier = new float[16];
        for (int k = 0; k < 16; k++) outlier[k] = (float)(rng.NextDouble() - 0.5);
        vectors.Add(outlier);

        var labels = ClusteringEvaluation.DensityMst(vectors, minSize: 3, neighbors: 3);
        Assert.Equal(2, labels.Where(l => l >= 0).Distinct().Count());
        Assert.Equal(-1, labels[^1]);
        Assert.DoesNotContain(-1, labels.Take(12));
    }

    [Fact]
    public void TwoStage_SplitsASharedFamilyIntoThreads()
    {
        // Three tight groups whose centers are 0.72 apart: the family pass at
        // 0.55 merges them, the thread pass at 0.80 must recover three.
        var fixture = ClusteringEvaluation.ThreeNarratives(0.72, 8, 21);
        var family = ClusteringEvaluation.AverageHierarchy(fixture.Vectors).LabelsAt(0.55);
        var threads = ClusteringEvaluation.TwoStage(fixture.Vectors, 0.55, 0.80);
        Assert.Single(family.Distinct());
        Assert.Equal(3, threads.Distinct().Count());
    }

    [Fact]
    public void DuplicateArticles_TargetsTheSyndicatedWire_NotTheBroadFamily()
    {
        var scenario = ClusteringEvaluation.MixedStress(7);
        var truth = scenario.Fixture.ThreadLabels;

        // The wire narrative is thread 3: six articles at indices 18-23.
        // The broad family main thread (0) is indices 0-9 and must not be the
        // duplicate source (the reviewed defect duplicated labels[3]).
        Assert.Equal(6, scenario.WireIndices.Count);
        Assert.All(scenario.WireIndices, i => Assert.Equal(3, truth[i]));
        Assert.DoesNotContain(scenario.WireIndices, i => truth[i] == 0);

        var (vectors, labels) = ClusteringEvaluation.DuplicateArticles(
            scenario.Fixture.Vectors, truth, scenario.WireIndices, copies: 3);

        Assert.Equal(scenario.Fixture.Vectors.Count + 3 * scenario.WireIndices.Count, vectors.Count);
        Assert.Equal(vectors.Count, labels.Length);
        for (int copy = 0; copy < 3; copy++)
            for (int k = 0; k < scenario.WireIndices.Count; k++)
            {
                var appended = scenario.Fixture.Vectors.Count + copy * scenario.WireIndices.Count + k;
                var source = scenario.WireIndices[k];
                Assert.Equal(scenario.Fixture.Vectors[source], vectors[appended]);
                Assert.Equal(truth[source], labels[appended]);
            }
    }

    [Fact]
    public void Run_IsDeterministic_AndReportsEveryScenario()
    {
        var one = ClusteringEvaluation.Run(seed: 123, dimensions: 16, seeds: 2);
        var two = ClusteringEvaluation.Run(seed: 123, dimensions: 16, seeds: 2);
        Assert.Equal(one.Fixtures.Count, two.Fixtures.Count);
        Assert.Equal(one.Methods.Select(m => (m.Method, m.Fixture, m.Metrics)), two.Methods.Select(m => (m.Method, m.Fixture, m.Metrics)));
        Assert.Equal(one.Curves.Select(c => c.BestByF1Threshold), two.Curves.Select(c => c.BestByF1Threshold));
        Assert.All(one.Methods, m => Assert.InRange(m.Metrics.Ari, -1, 1));
        Assert.All(one.Methods, m => Assert.InRange(m.Metrics.PairF1, 0, 1));
        Assert.Contains(one.Fixtures, f => f.Name == "C-mixed-stress");
        Assert.Contains(one.Methods, m => m.Method == "average@0.75 (production)");
    }
}
