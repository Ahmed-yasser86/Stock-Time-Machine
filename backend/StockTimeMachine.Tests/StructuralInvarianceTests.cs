using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Deterministic structural-invariance battery: adjusted Rand index,
// bootstrap clustering stability, split/merge invariance, threshold and
// representation sensitivity, near-duplicate impact, cross-company
// separation with a permutation null, and byte-identical reruns. Every case
// is a hand-computable fixture or a known-structure synthetic corpus.
public class StructuralInvarianceTests
{
    private static float[] Axis(int dimensions, int axis, double noise, SeededRandom rng)
    {
        var v = new float[dimensions];
        for (int i = 0; i < dimensions; i++) v[i] = (float)(noise * (rng.NextDouble() - 0.5));
        v[axis] += 1;
        var norm = Math.Sqrt(v.Sum(x => (double)x * x));
        return v.Select(x => (float)(x / norm)).ToArray();
    }

    private static bool SamePartition(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            for (int j = 0; j < a.Count; j++)
                if ((a[i] == a[j]) != (b[i] == b[j])) return false;
        return true;
    }

    [Fact]
    public void AdjustedRandIndex_MatchesHandComputedCases()
    {
        int[] Id(int[] x) => (int[])x.Clone();

        // Identical partitions agree perfectly.
        Assert.Equal(1.0, StructuralInvariance.AdjustedRandIndex(Id(new[] { 0, 0, 1, 1 }), Id(new[] { 0, 0, 1, 1 })), 12);
        // Perfectly crossed 2x2 split: -0.5.
        Assert.Equal(-0.5, StructuralInvariance.AdjustedRandIndex(Id(new[] { 0, 0, 1, 1 }), Id(new[] { 0, 1, 0, 1 })), 12);
        // 3+2 vs 2+3: 1/6 by the contingency formula.
        Assert.Equal(1.0 / 6.0, StructuralInvariance.AdjustedRandIndex(Id(new[] { 0, 0, 0, 1, 1 }), Id(new[] { 0, 0, 1, 1, 1 })), 12);
        // All singletons on both sides: vacuous agreement.
        Assert.Equal(1.0, StructuralInvariance.AdjustedRandIndex(Id(new[] { 0, 1, 2 }), Id(new[] { 0, 1, 2 })), 12);
        // One block vs all singletons: no agreement above chance.
        Assert.Equal(0.0, StructuralInvariance.AdjustedRandIndex(Id(new[] { 0, 0, 0 }), Id(new[] { 0, 1, 2 })), 12);
    }

    [Fact]
    public void ClusterLabels_MatchesProductionClusteringAtItsThreshold()
    {
        var rng = new SeededRandom(17);
        var vectors = new List<float[]>();
        for (int i = 0; i < 4; i++) vectors.Add(Axis(8, 0, 0.2, rng));
        for (int i = 0; i < 4; i++) vectors.Add(Axis(8, 1, 0.2, rng));
        for (int i = 0; i < 3; i++) vectors.Add(Axis(8, 2, 0.2, rng));

        var production = EmbeddingClustering.Cluster(vectors);
        var mine = StructuralInvariance.ClusterLabels(vectors, EmbeddingClustering.SimilarityThreshold);

        Assert.Equal(production.Count, mine.Distinct().Count());
        var productionLabels = new int[vectors.Count];
        for (int c = 0; c < production.Count; c++)
            foreach (var index in production[c]) productionLabels[index] = c;
        Assert.True(SamePartition(productionLabels, mine));
    }

    [Fact]
    public void BootstrapStability_IsDeterministic_AndHigherForTightClusters()
    {
        var tight = StructuralInvariance.SyntheticCorpus(perCompany: 10, noise: 0.05, seed: 7)
            .Select(a => a.Vector).ToList();
        var loose = StructuralInvariance.SyntheticCorpus(perCompany: 10, noise: 0.2, seed: 7)
            .Select(a => a.Vector).ToList();

        var tightOne = StructuralInvariance.BootstrapStability(tight, samples: 25, fraction: 0.8, seed: 11);
        var tightTwo = StructuralInvariance.BootstrapStability(tight, samples: 25, fraction: 0.8, seed: 11);
        var looseRun = StructuralInvariance.BootstrapStability(loose, samples: 25, fraction: 0.8, seed: 11);

        Assert.Equal(25, tightOne.Samples);
        Assert.Equal(tightOne, tightTwo);
        // Tight, well-separated groups reproduce membership under subsampling.
        Assert.True(tightOne.Mean > 0.8);
        // More overlap can only weaken (never strengthen) the guarantee.
        Assert.True(tightOne.Mean >= looseRun.Mean);
        Assert.True(tightOne.P5 <= tightOne.Mean && tightOne.Mean <= tightOne.P95);
    }

    [Fact]
    public void SplitMerge_IsInvariantToSplitting_AndWithinToleranceForDuplicateMerge()
    {
        float[] a = { 1f, 0f, 0f };
        float[] b = { 0.9f, 0.1f, 0f };
        float[] other = { 0f, 1f, 0f };
        // Two identical members: any split/merge of copies leaves the pool exact.
        var result = StructuralInvariance.SplitMergeInvariance(
            new[] { a, a }, new[] { other }, mergeTolerance: 0.01);

        Assert.True(result.WithinTolerance);
        Assert.Equal(0.0, result.SplitDelta, 12);
        Assert.Equal(result.BaselineSimilarity, result.SplitSimilarity, 12);
        Assert.Equal(result.BaselineSimilarity, result.MergedSimilarity, 12);

        // A near-duplicate (cosine ~0.999) shifts the pool only slightly, and
        // the stated tolerance decides whether that counts as invariant.
        var near = StructuralInvariance.SplitMergeInvariance(
            new[] { a, b }, new[] { other }, mergeTolerance: 0.05);
        Assert.True(Math.Abs(near.SplitDelta) < 1e-9);
        Assert.True(Math.Abs(near.MergeDelta) < 0.05);
    }

    [Fact]
    public void ThresholdSweep_ThreadCountIsMonotone_AndRankIsReported()
    {
        var articles = StructuralInvariance.SyntheticCorpus(perCompany: 8, noise: 0.3, seed: 3);
        double[] thresholds = { 0.60, 0.70, 0.75, 0.80, 0.90 };
        var sweep = StructuralInvariance.ThresholdSweep(articles, thresholds, "A", "B");

        Assert.Equal(thresholds.Length, sweep.Points.Count);
        for (int i = 1; i < sweep.Points.Count; i++)
            Assert.True(sweep.Points[i].Threads >= sweep.Points[i - 1].Threads);
        Assert.All(sweep.Points, p => Assert.InRange(p.TargetRank, 1, 3));
        Assert.True(sweep.ThreadRange >= 0);

        var again = StructuralInvariance.ThresholdSweep(articles, thresholds, "A", "B");
        Assert.Equal(sweep.ThreadRange, again.ThreadRange);
        Assert.Equal(sweep.RankChanges, again.RankChanges);
        Assert.Equal(sweep.Points, again.Points);
    }

    [Fact]
    public void DuplicateImpact_ShowsRawInflation_AndDedupRecoversUniqueStructure()
    {
        var unique = StructuralInvariance.SyntheticCorpus(perCompany: 6, noise: 0.2, seed: 5);
        var withDuplicates = unique.ToList();
        // Near-exact copies of one article per company.
        var firstA = unique.First(a => a.Company == "A").Vector;
        var firstB = unique.First(a => a.Company == "B").Vector;
        for (int i = 0; i < 3; i++) withDuplicates.Add(("A", firstA));
        for (int i = 0; i < 2; i++) withDuplicates.Add(("B", firstB));

        var impact = StructuralInvariance.DuplicateImpact(withDuplicates, companyA: "A", companyB: "B");

        Assert.Equal(withDuplicates.Count, impact.Articles);
        Assert.Equal(unique.Count, impact.Unique);
        Assert.Equal(5, impact.Duplicates);
        // Duplicates merge into existing threads, so they do not create threads...
        Assert.Equal(impact.ThreadsDedup, impact.ThreadsRaw);
        // ...but they do inflate the raw within-cluster pair mass, which dedup removes.
        Assert.True(impact.RawMass > impact.DedupMass);
        Assert.Equal(impact.DedupMass, impact.UniqueMass, 12);
        Assert.True(impact.MassInflation > 0);
        Assert.Equal(impact.TargetSimilarityUnique, impact.TargetSimilarityDedup, 12);
    }

    [Fact]
    public void CrossCompanySeparation_SeparatesTightGroups_AndIsNullCalibrated()
    {
        var tight = StructuralInvariance.SyntheticCorpus(perCompany: 8, noise: 0.1, seed: 9)
            .Select(a => (a.Company, AnalysisMath.Unit(a.Vector))).ToList();
        var overlapping = StructuralInvariance.SyntheticCorpus(perCompany: 8, noise: 2.0, seed: 9)
            .Select(a => (a.Company, AnalysisMath.Unit(a.Vector))).ToList();

        var separated = StructuralInvariance.CrossCompanySeparation(tight, permutations: 200, seed: 21);
        var chance = StructuralInvariance.CrossCompanySeparation(overlapping, permutations: 200, seed: 21);

        Assert.Equal(24, separated.Units);
        Assert.Equal(3, separated.Groups);
        Assert.True(separated.MeanSilhouette > chance.MeanSilhouette);
        Assert.True(separated.PValue <= chance.PValue);
        Assert.InRange(separated.PValue, 0, 1);
        Assert.True(separated.NullP95 >= separated.NullMean);
        Assert.Equal(separated, StructuralInvariance.CrossCompanySeparation(tight, permutations: 200, seed: 21));
    }

    [Fact]
    public void Run_IsByteIdenticalAcrossReruns()
    {
        var articles = StructuralInvariance.SyntheticCorpus(perCompany: 7, noise: 0.25, seed: 13);
        var one = StructuralInvariance.Run(articles, stabilitySamples: 20, separationPermutations: 100, seed: 31);
        var two = StructuralInvariance.Run(articles, stabilitySamples: 20, separationPermutations: 100, seed: 31);

        var fingerprint = StructuralInvariance.Fingerprint(one);
        Assert.Equal(fingerprint, StructuralInvariance.Fingerprint(two));
        Assert.NotEmpty(fingerprint);
        Assert.Equal(20, one.Stability.Samples);
        Assert.NotEmpty(one.Representations);
        Assert.NotEmpty(one.ThresholdSensitivity.Points);
    }
}
