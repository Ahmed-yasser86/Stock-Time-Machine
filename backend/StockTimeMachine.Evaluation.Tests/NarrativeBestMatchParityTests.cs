using StockTimeMachine;
using StockTimeMachine.Evaluation;
using Xunit;

namespace StockTimeMachine.Evaluation.Tests;

// Production BBM must reproduce the reviewed evaluation mechanism exactly.
// The two live in different projects on purpose (production never references
// Evaluation), so this parity test is the bridge that keeps them honest.
public class NarrativeBestMatchParityTests
{
    private const int Dim = 16;

    private static double[] Axis(int index)
    {
        var v = new double[Dim];
        v[index % Dim] = 1;
        return v;
    }

    private static double[] AtCosine(int axis, int other, double cosine)
    {
        var v = new double[Dim];
        v[axis % Dim] = cosine;
        v[other % Dim] = Math.Sqrt(Math.Max(0, 1 - cosine * cosine));
        return v;
    }

    private static NarrativeSet Set(string label, params (double[] Vector, double Count)[] clusters) =>
        new(label, clusters.Select(c => new NarrativeCluster(c.Vector, c.Count)).ToList());

    private static IReadOnlyList<NarrativeUnit> Units(NarrativeSet set) =>
        set.Clusters.Select(c => new NarrativeUnit(c.Vector, c.Count)).ToList();

    public static IEnumerable<object[]> Fixtures()
    {
        var sharedNine = Enumerable.Range(0, 9).Select(i => (Axis(i), 1.0)).ToArray();

        yield return new object[]
        {
            "identical",
            Set("a", (Axis(0), 3.0), (AtCosine(1, 2, 0.6), 1.0)),
            Set("b", (Axis(0), 3.0), (AtCosine(1, 2, 0.6), 1.0)),
        };
        yield return new object[]
        {
            "one-matching-narrative",
            Set("a", (Axis(0), 10.0)),
            Set("b", Enumerable.Range(0, 10).Select(i => (Axis(i), 1.0)).ToArray()),
        };
        yield return new object[]
        {
            "broad-vs-distinct",
            Set("a", (new double[] { 1, 1, 1 }, 3.0)),
            Set("b", (Axis(0), 1.0), (Axis(1), 1.0), (Axis(2), 1.0)),
        };
        yield return new object[]
        {
            "outlier-dominance",
            Set("a", sharedNine.Append((Axis(10), 100.0)).ToArray()),
            Set("b", sharedNine),
        };
        yield return new object[]
        {
            "duplicate-clusters",
            Set("a", (Axis(0), 5.0), (Axis(0), 5.0)),
            Set("b", (Axis(0), 10.0)),
        };
        yield return new object[]
        {
            "asymmetric",
            Set("a", (Axis(0), 1.0)),
            Set("b", Enumerable.Range(0, 10).Select(i => (Axis(i), 1.0)).ToArray()),
        };
        yield return new object[]
        {
            "empty",
            Set("a"),
            Set("b", (Axis(0), 3.0), (Axis(1), 1.0)),
        };
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void ProductionBbm_MatchesEvaluationMechanism(
        string name, NarrativeSet a, NarrativeSet b)
    {
        var expected = new BidirectionalBestMatchMechanism()
            .Compare(a, b, WeightScheme.Articles);
        var actual = NarrativeBestMatch.Compare(Units(a), Units(b));

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(expected.Overall, actual.Overall, 9);
        Assert.Equal(expected.Shared, actual.Shared, 9);
        Assert.Equal(expected.Specific, actual.Specific, 9);
        Assert.True(expected.Decomposed);
    }
}
