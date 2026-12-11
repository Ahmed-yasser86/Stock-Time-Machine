using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

public class CalibrationTests
{
    private static NarrativeSet Company(string label, ulong seed) =>
        SyntheticCorpusGenerator.Generate(new SyntheticSpec("cal", Companies: 1, Seed: seed)).Companies[0].Set.WithLabel(label);

    [Fact]
    public void Rotation_PreservesInternalGeometry()
    {
        var set = Company("a", 7);
        var rng = new Random64(11);
        var rotated = NullCalibration.Rotate(set, rng);
        for (int i = 0; i < set.Clusters.Count; i++)
            for (int j = 0; j < set.Clusters.Count; j++)
                Assert.Equal(
                    Vectors.Dot(set.Clusters[i].Vector, set.Clusters[j].Vector),
                    Vectors.Dot(rotated.Clusters[i].Vector, rotated.Clusters[j].Vector), 9);
    }

    [Fact]
    public void Rotations_AreDeterministicForASeed()
    {
        var set = Company("a", 7);
        var first = NullCalibration.Rotations(set, 5, 123);
        var second = NullCalibration.Rotations(set, 5, 123);
        for (int r = 0; r < 5; r++)
            Assert.Equal(first[r].Clusters[0].Vector, second[r].Clusters[0].Vector);
    }

    [Fact]
    public void FromScores_ExtremeObservation_GetsSmallPValue()
    {
        var nulls = Enumerable.Range(0, 99).Select(i => i / 100.0).ToList();
        var strong = NullCalibration.FromScores(1.5, nulls);
        var weak = NullCalibration.FromScores(0.5, nulls);
        Assert.Equal(0.01, strong.PValue, 9);
        Assert.Equal(0.5, weak.PValue, 9);
        Assert.True(strong.ZScore > weak.ZScore);
        Assert.True(strong.AnalyticPValue < weak.AnalyticPValue);
    }
}

internal static class NarrativeSetExtensions
{
    public static NarrativeSet WithLabel(this NarrativeSet set, string label) => new(label, set.Clusters);
}
