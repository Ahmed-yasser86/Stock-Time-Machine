using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The production BBM mechanism. These pin the properties the pooling study
// justified: a harmonic-mean bound instead of a one-sided average, symmetry,
// duplicate robustness and the two measured mean-pooling pathologies
// (broad-vs-distinct and outlier collapse).
public class NarrativeBestMatchTests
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

    private static NarrativeUnit Unit(double[] vector, double weight = 1) => new(vector, weight);

    // The plain mean pool the production case vector used: weighted average,
    // then L2-normalize, then cosine.
    private static double MeanPoolCosine(IReadOnlyList<NarrativeUnit> a, IReadOnlyList<NarrativeUnit> b)
    {
        static double[] Pool(IReadOnlyList<NarrativeUnit> set)
        {
            var total = set.Sum(u => Math.Max(u.Weight, 0));
            var mean = new double[set[0].Vector.Length];
            foreach (var u in set)
            {
                var w = total <= 0 ? 1.0 / set.Count : Math.Max(u.Weight, 0) / total;
                for (int i = 0; i < mean.Length && i < u.Vector.Length; i++)
                    mean[i] += w * u.Vector[i];
            }
            var norm = Math.Sqrt(mean.Sum(x => x * x));
            return norm <= 0 ? mean : mean.Select(x => x / norm).ToArray();
        }
        if (a.Count == 0 || b.Count == 0) return 0;
        var pa = Pool(a);
        var pb = Pool(b);
        return pa.Zip(pb, (x, y) => x * y).Sum();
    }

    [Fact]
    public void Overall_IsTheHarmonicMeanOfTheDirectedScores()
    {
        // A: one narrative. B: the same narrative plus an orthogonal one.
        // aSide = 1.0, bSide = 0.5, so overall = 2*1*0.5/1.5.
        var a = new[] { Unit(Axis(0)) };
        var b = new[] { Unit(Axis(0)), Unit(Axis(1)) };

        var match = NarrativeBestMatch.Compare(a, b);

        Assert.Equal(2 * 1.0 * 0.5 / 1.5, match.Overall, 12);
        Assert.Equal(0.5, match.Shared, 12);
        Assert.Equal(0.5, match.Specific, 12);
    }

    [Fact]
    public void OneMatchingNarrative_CannotInflateTheCompanyScore()
    {
        // A is one narrative; B shares exactly that one out of ten.
        var a = new[] { Unit(Axis(0), 10) };
        var b = Enumerable.Range(0, 10).Select(i => Unit(Axis(i))).ToArray();

        var match = NarrativeBestMatch.Compare(a, b);

        Assert.True(match.Overall < 0.25, $"BBM inflated to {match.Overall}");
        Assert.Equal(0.1, match.Shared, 12);
    }

    [Fact]
    public void Compare_IsSymmetric()
    {
        var a = new[] { Unit(Axis(0), 5), Unit(AtCosine(1, 2, 0.7), 2) };
        var b = new[] { Unit(AtCosine(0, 3, 0.8), 2), Unit(AtCosine(1, 4, 0.5), 4), Unit(Axis(5)) };

        var ab = NarrativeBestMatch.Compare(a, b);
        var ba = NarrativeBestMatch.Compare(b, a);

        Assert.Equal(ab.Overall, ba.Overall, 12);
        Assert.Equal(ab.Shared, ba.Shared, 12);
        Assert.Equal(ab.Specific, ba.Specific, 12);
        Assert.Equal(ab.MatchedMassA, ba.MatchedMassB, 12);
        Assert.Equal(ab.MatchedMassB, ba.MatchedMassA, 12);
    }

    [Fact]
    public void EmptySet_ScoresZero()
    {
        var empty = Array.Empty<NarrativeUnit>();
        var set = new[] { Unit(Axis(0)) };

        Assert.Equal(0, NarrativeBestMatch.Compare(empty, set).Overall, 12);
        Assert.Equal(0, NarrativeBestMatch.Compare(set, empty).Overall, 12);
        Assert.Equal(0, NarrativeBestMatch.Compare(empty, empty).Overall, 12);
        Assert.Equal(0, NarrativeBestMatch.Compare(empty, set).Shared, 12);
        Assert.Equal(1, NarrativeBestMatch.Compare(empty, set).Specific, 12);
    }

    [Fact]
    public void SplittingANarrativeIntoEqualDuplicates_IsInvariant()
    {
        var a = new[] { Unit(Axis(0), 4), Unit(Axis(1), 2) };
        var split = new[]
        {
            Unit(Axis(0), 2), Unit(Axis(0), 2), Unit(Axis(1), 2),
        };
        var b = new[] { Unit(AtCosine(0, 3, 0.8), 3), Unit(AtCosine(1, 4, 0.6), 3) };

        var whole = NarrativeBestMatch.Compare(a, b);
        var duplicated = NarrativeBestMatch.Compare(split, b);

        Assert.Equal(whole.Overall, duplicated.Overall, 9);
        Assert.Equal(whole.Shared, duplicated.Shared, 9);
    }

    [Fact]
    public void BroadNarrative_DoesNotMatchDistinctParts()
    {
        // One broad narrative is the centroid of B's three distinct ones. Mean
        // pooling cannot tell the mixture from the parts (cosine 1.0); BBM must.
        var broad = new[] { Unit(new double[] { 1, 1, 1 }.Select(x => x / Math.Sqrt(3)).ToArray(), 3) };
        var distinct = new[]
        {
            Unit(Axis(0)), Unit(Axis(1)), Unit(Axis(2)),
        };

        var bbm = NarrativeBestMatch.Compare(broad, distinct);
        var mean = MeanPoolCosine(broad, distinct);

        Assert.Equal(1.0, mean, 12);
        Assert.True(bbm.Overall < 0.7, $"BBM broad-vs-distinct {bbm.Overall}");
    }

    [Fact]
    public void OutlierDominance_BbmSurvivesWhereMeanPoolCollapses()
    {
        var shared = Enumerable.Range(0, 9).Select(i => Axis(i)).ToList();
        var withOutlier = shared.Select(v => Unit(v)).Append(Unit(Axis(10), 100)).ToList();
        var withoutOutlier = shared.Select(v => Unit(v)).ToList();
        var other = shared.Select(v => Unit(v)).ToList();

        var with = NarrativeBestMatch.Compare(withOutlier, other);
        var without = NarrativeBestMatch.Compare(withoutOutlier, other);
        var meanWith = MeanPoolCosine(withOutlier, other);

        Assert.Equal(1.0, without.Overall, 12);
        Assert.True(meanWith < 0.1, $"mean pool with outlier {meanWith}");
        Assert.True(with.Overall > meanWith, $"BBM {with.Overall} should beat mean {meanWith}");
        Assert.True(with.Overall > 0.1, $"BBM collapsed to {with.Overall}");
    }

    [Fact]
    public void Scores_StayInTheUnitInterval()
    {
        var a = new[] { Unit(Axis(0), 2), Unit(Axis(1)) };
        var b = new[] { Unit(AtCosine(0, 1, -0.9)), Unit(Axis(2), 3) };

        var match = NarrativeBestMatch.Compare(a, b);

        Assert.InRange(match.Overall, 0, 1);
        Assert.InRange(match.Shared, 0, 1);
        Assert.InRange(match.Specific, 0, 1);
        Assert.Equal(1, match.Shared + match.Specific, 12);
    }

    [Fact]
    public void ZeroWeights_FallBackToEqualWeighting()
    {
        var zero = new[] { Unit(Axis(0), 0), Unit(Axis(1), 0) };
        var equal = new[] { Unit(Axis(0)), Unit(Axis(1)) };
        var b = new[] { Unit(Axis(0)) };

        Assert.Equal(
            NarrativeBestMatch.Compare(equal, b).Overall,
            NarrativeBestMatch.Compare(zero, b).Overall, 12);
    }

    [Fact]
    public void SameKey_NeverMatchesItself()
    {
        // The same cached item on both sides proves nothing: it is excluded
        // from the best-match search even though its cosine is 1.
        var a = new[] { new NarrativeUnit(Axis(0), 1, "a1") };
        var b = new[]
        {
            new NarrativeUnit(Axis(0), 1, "a1"),
            new NarrativeUnit(Axis(1), 1, "b1"),
        };

        var match = NarrativeBestMatch.Compare(a, b);

        Assert.Equal(0, match.Overall, 12);
        Assert.Equal(0, match.Shared, 12);
    }

    [Fact]
    public void DifferentKeys_SameVectorStillMatch()
    {
        var a = new[] { new NarrativeUnit(Axis(0), 1, "a1") };
        var b = new[] { new NarrativeUnit(Axis(0), 1, "b1") };

        Assert.Equal(1, NarrativeBestMatch.Compare(a, b).Overall, 12);
    }

    [Fact]
    public void MatchThreshold_MarksSharedMass()
    {
        var a = new[] { Unit(Axis(0)) };
        var above = new[] { Unit(AtCosine(0, 1, 0.6)) };
        var below = new[] { Unit(AtCosine(0, 1, 0.4)) };

        Assert.Equal(1, NarrativeBestMatch.Compare(a, above).Shared, 12);
        Assert.Equal(0, NarrativeBestMatch.Compare(a, below).Shared, 12);
    }
}
