using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// ARCH-003: the case-stats distribution math lives in HypeSupport, not the
// controller, so it is testable without HTTP or a vector store.
public class HypeScoreDistributionTests
{
    [Fact]
    public void Empty_YieldsZerosAndTenBuckets()
    {
        var distribution = HypeSupport.SummarizeScores(Array.Empty<double>());

        Assert.Equal(0, distribution.Scored);
        Assert.Equal(0, distribution.Median);
        Assert.Equal(10, distribution.Buckets.Count);
        Assert.All(distribution.Buckets, bucket => Assert.Equal(0, bucket));
    }

    [Fact]
    public void KnownScores_ReportsQuantilesAndOnePerDecile()
    {
        // 0.05, 0.15, ..., 0.95: exactly one score per decile.
        var scores = Enumerable.Range(0, 10).Select(i => i * 0.1 + 0.05).ToArray();

        var distribution = HypeSupport.SummarizeScores(scores);

        Assert.Equal(10, distribution.Scored);
        Assert.Equal(0.05, distribution.Min, 3);
        Assert.Equal(0.95, distribution.Max, 3);
        Assert.Equal(0.55, distribution.Median, 3); // index (int)(0.5 * 10) = 5
        Assert.Equal(0.25, distribution.Q1, 3);      // index (int)(0.25 * 10) = 2
        Assert.Equal(0.75, distribution.Q3, 3);      // index (int)(0.75 * 10) = 7
        Assert.All(distribution.Buckets, bucket => Assert.Equal(1, bucket));
    }

    [Fact]
    public void ScoresAreSortedBeforeSummarizing()
    {
        var distribution = HypeSupport.SummarizeScores(new[] { 0.9, 0.1, 0.5 });

        Assert.Equal(0.1, distribution.Min, 3);
        Assert.Equal(0.9, distribution.Max, 3);
        Assert.Equal(0.5, distribution.Median, 3);
    }
}
