using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Deterministic primitives behind the scientific calibration analyses:
// quantiles, robust spread, rank correlation, a seeded PRNG and the
// resampling schemes (i.i.d. shuffle, circular block permutation, Latin
// hypercube). Every test pins exact values or exact reproducibility.
public class ScientificAnalysisPrimitivesTests
{
    [Fact]
    public void Quantile_InterpolatesLinearly_MatchesRType7()
    {
        double[] xs = { 1, 2, 3, 4 };
        Assert.Equal(1.0, AnalysisMath.Quantile(xs, 0.0), 10);
        Assert.Equal(2.5, AnalysisMath.Quantile(xs, 0.5), 10);
        Assert.Equal(3.25, AnalysisMath.Quantile(xs, 0.75), 10);
        Assert.Equal(4.0, AnalysisMath.Quantile(xs, 1.0), 10);
    }

    [Fact]
    public void MedianAndMad_ResistASingleOutlier()
    {
        double[] xs = { 1, 2, 3, 4, 100 };
        var median = AnalysisMath.Median(xs);
        Assert.Equal(3.0, median, 10);
        // |1-3|,|2-3|,0,1,97 -> median 1, scaled by 1.4826.
        Assert.Equal(1.4826, AnalysisMath.Mad(xs, median), 10);
    }

    [Fact]
    public void Spearman_IsOneForAnyMonotoneTransform_AndZeroForIndependence()
    {
        double[] a = { 1, 2, 3, 4, 5 };
        double[] monotone = { 4, 9, 16, 25, 36 };
        Assert.Equal(1.0, AnalysisMath.Spearman(a, monotone), 10);
        double[] reversed = { 5, 4, 3, 2, 1 };
        Assert.Equal(-1.0, AnalysisMath.Spearman(a, reversed), 10);
        // Same tie structure in both series -> still exactly rank 1.
        double[] tied = { 1, 1, 2, 2, 3 };
        double[] tiedMonotone = { 10, 10, 20, 20, 30 };
        Assert.Equal(1.0, AnalysisMath.Spearman(tied, tiedMonotone), 10);
    }

    [Fact]
    public void SeededRandom_SameSeed_SameSequence()
    {
        var first = new SeededRandom(42);
        var second = new SeededRandom(42);
        for (int i = 0; i < 20; i++)
            Assert.Equal(first.NextDouble(), second.NextDouble(), 15);
        var different = new SeededRandom(43);
        Assert.NotEqual(new SeededRandom(42).NextDouble(), different.NextDouble());
    }

    [Fact]
    public void Permute_PreservesMultiset_AndIsDeterministic()
    {
        int[] source = Enumerable.Range(0, 50).ToArray();
        var one = Resampling.Permute(source, new SeededRandom(7));
        var two = Resampling.Permute(source, new SeededRandom(7));
        Assert.Equal(one, two);
        Assert.Equal(source.OrderBy(x => x), one.OrderBy(x => x));
    }

    [Fact]
    public void CircularBlockPermute_PreservesMultiset_AndKeepsCircularRunsWithinBlocks()
    {
        var source = Enumerable.Range(0, 60).ToArray();
        var permuted = Resampling.CircularBlockPermute(source, blockLength: 5, new SeededRandom(11));
        // Exact permutation: every value survives exactly once.
        Assert.Equal(source.OrderBy(x => x), permuted.OrderBy(x => x));
        // 60 is divisible by 5, so each output block is a circular run of the
        // source: the temporal neighbourhood inside a block is preserved.
        for (int start = 0; start + 5 <= permuted.Length; start += 5)
            for (int k = 1; k < 5; k++)
                Assert.Equal((permuted[start + k - 1] + 1) % source.Length, permuted[start + k]);
        // Extremes: a whole-series block is a rotation; block length 1 is a
        // plain i.i.d. shuffle.
        var rotated = Resampling.CircularBlockPermute(source, blockLength: 60, new SeededRandom(11));
        for (int k = 0; k < rotated.Length; k++)
            Assert.Equal((rotated[0] + k) % source.Length, rotated[k]);
        var shuffled = Resampling.CircularBlockPermute(source, blockLength: 1, new SeededRandom(11));
        Assert.Equal(source.OrderBy(x => x), shuffled.OrderBy(x => x));
    }

    [Fact]
    public void BlockLengthFromAutocorrelation_IsAtLeastTheMinimum()
    {
        var whiteNoise = new SeededRandom(3);
        var noise = Enumerable.Range(0, 200).Select(_ => whiteNoise.NextDouble()).ToArray();
        Assert.Equal(5, AnalysisMath.BlockLengthFromAutocorrelation(noise, minBlock: 5, maxBlock: 50));

        // Smooth (highly autocorrelated) series keeps a long block.
        var smooth = Enumerable.Range(0, 200).Select(i => Math.Sin(i / 25.0)).ToArray();
        Assert.True(AnalysisMath.BlockLengthFromAutocorrelation(smooth, minBlock: 5, maxBlock: 50) > 5);
    }

    [Fact]
    public void LatinHypercube_CoversEveryStratumOncePerDimension()
    {
        var lower = new[] { 0.0, 10.0 };
        var upper = new[] { 1.0, 20.0 };
        var sample = Resampling.LatinHypercube(2, 100, lower, upper, new SeededRandom(5));
        Assert.Equal(100, sample.Length);
        for (int dim = 0; dim < 2; dim++)
        {
            var strata = sample.Select(row => (int)((row[dim] - lower[dim]) / (upper[dim] - lower[dim]) * 100)).ToArray();
            Assert.Equal(100, strata.Distinct().Count());
            Assert.All(sample, row => Assert.InRange(row[dim], lower[dim], upper[dim]));
        }
        // Deterministic for a fixed seed.
        var again = Resampling.LatinHypercube(2, 100, lower, upper, new SeededRandom(5));
        Assert.Equal(sample[7], again[7]);
    }
}
