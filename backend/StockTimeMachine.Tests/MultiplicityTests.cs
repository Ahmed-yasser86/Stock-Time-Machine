using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class MultiplicityTests
{
    [Fact]
    public void BenjaminiHochberg_KnownExample_MatchesHandComputation()
    {
        // m = 5, sorted p = .01 .02 .03 .04 .05 -> 5p/i = .05 everywhere.
        var adjusted = Multiplicity.BenjaminiHochberg(new[] { 0.01, 0.02, 0.03, 0.04, 0.05 });

        Assert.All(adjusted, a => Assert.Equal(0.05, a, 10));
    }

    [Fact]
    public void BenjaminiHochberg_StepUpIsMonotone_AndKeepsInputOrder()
    {
        // Input order differs from sorted order: the step-up must move the
        // monotone envelope back onto the original positions.
        var p = new[] { 0.04, 0.01, 0.03, 0.02 };
        var adjusted = Multiplicity.BenjaminiHochberg(p);

        Assert.Equal(new[] { 0.04, 0.04, 0.04, 0.04 }, adjusted.Select(a => Math.Round(a, 10)).ToArray());
    }

    [Fact]
    public void BenjaminiHochberg_EnvelopeCarriesDownward()
    {
        // Sorted p = .001 .02 .5 -> raw = .003 .03 .5; the envelope makes the
        // second value at most .03 and the first at most .003.
        var adjusted = Multiplicity.BenjaminiHochberg(new[] { 0.5, 0.02, 0.001 });

        Assert.Equal(0.003, adjusted[2], 10);
        Assert.Equal(0.03, adjusted[1], 10);
        Assert.Equal(0.5, adjusted[0], 10);
    }

    [Fact]
    public void BenjaminiHochberg_NeverExceedsOne_AndNeverBelowRaw()
    {
        var p = new[] { 0.9, 0.5, 0.001 };

        var adjusted = Multiplicity.BenjaminiHochberg(p);

        for (var i = 0; i < p.Length; i++)
        {
            Assert.True(adjusted[i] >= p[i] - 1e-12);
            Assert.True(adjusted[i] <= 1.0);
        }
    }

    [Fact]
    public void BenjaminiHochberg_Empty_ReturnsEmpty()
    {
        Assert.Empty(Multiplicity.BenjaminiHochberg(Array.Empty<double>()));
    }

    [Fact]
    public void Reject_AtQ_FlagsOnlyAdjustedSignificant()
    {
        var rejected = Multiplicity.Reject(new[] { 0.001, 0.8, 0.9 }, 0.05);

        Assert.True(rejected[0]);
        Assert.False(rejected[1]);
        Assert.False(rejected[2]);
    }

    [Fact]
    public void FitNullTail_ConstantSample_DegradesWithoutDividingByZero()
    {
        var tail = Multiplicity.FitNullTail(new[] { 0.5, 0.5, 0.5 });

        Assert.Equal(0.5, tail.Location, 10);
        Assert.Equal(1.0, Multiplicity.MaxPValue(0.9, 10, tail), 10);
    }

    [Fact]
    public void MaxPValue_IsMonotoneInTheObservedMax()
    {
        var tail = Multiplicity.FitNullTail(Enumerable.Range(0, 500).Select(i => i / 500.0));

        var low = Multiplicity.MaxPValue(0.6, 4, tail);
        var high = Multiplicity.MaxPValue(0.9, 4, tail);

        Assert.True(low > high);
        Assert.InRange(low, 0, 1);
        Assert.InRange(high, 0, 1);
    }

    [Fact]
    public void MaxPValue_MorePairs_RaisesTheTailProbability()
    {
        // The observed value is a MAX over the pairs: the more pairs there
        // were, the less surprising a given maximum, so its p-value grows.
        var tail = Multiplicity.FitNullTail(Enumerable.Range(0, 500).Select(i => i / 500.0));

        var one = Multiplicity.MaxPValue(0.8, 1, tail);
        var many = Multiplicity.MaxPValue(0.8, 20, tail);

        Assert.True(many > one);
    }

    [Fact]
    public void MaxPValue_FittedNullTail_AgreesWithPermutationTail()
    {
        // Deterministic validation against a permutation-style null: draw
        // isotropic unit vectors, fit the tail on single-pair cosines, then
        // compare the analytic max-of-8 tail with the empirical one.
        const int dim = 256;
        var rng = new Random(20261211);
        var cosines = new double[4000];
        for (var i = 0; i < cosines.Length; i++)
            cosines[i] = RandomCosine(rng, dim);
        var tail = Multiplicity.FitNullTail(cosines);

        var maxes = new double[4000];
        for (var g = 0; g < maxes.Length; g++)
        {
            var max = double.MinValue;
            for (var k = 0; k < 8; k++)
                max = Math.Max(max, RandomCosine(rng, dim));
            maxes[g] = max;
        }
        var sorted = maxes.OrderBy(v => v).ToArray();
        var x = sorted[(int)(sorted.Length * 0.95)];

        var analytic = Multiplicity.MaxPValue(x, 8, tail);
        var empirical = maxes.Count(v => v >= x) / (double)maxes.Length;

        Assert.InRange(analytic, empirical - 0.03, empirical + 0.03);
    }

    private static double RandomCosine(Random rng, int dim)
    {
        double dot = 0, na = 0, nb = 0;
        for (var d = 0; d < dim; d++)
        {
            var a = NextNormal(rng);
            var b = NextNormal(rng);
            dot += a * b;
            na += a * a;
            nb += b * b;
        }
        return dot / Math.Sqrt(na * nb);
    }

    private static double NextNormal(Random rng)
    {
        var u1 = 1.0 - rng.NextDouble();
        var u2 = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
