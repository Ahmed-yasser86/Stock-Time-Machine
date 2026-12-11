using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

// The real-corpus diagnostics take no labels: these tests pin that they are
// deterministic, bounded, and that the reference partition is recovered when
// the toy corpus has two obviously separated groups per symbol.
public class RealClusteringTests
{
    private static IReadOnlyList<CorpusArticle> TwoSymbols()
    {
        var articles = new List<CorpusArticle>();
        foreach (var symbol in new[] { "AAA", "BBB" })
        {
            for (int i = 0; i < 6; i++)
            {
                var a = new float[8];
                a[0] = 1;
                a[2] = 0.01f * i;
                articles.Add(new CorpusArticle($"{symbol}-A{i}", symbol, a));
                var b = new float[8];
                b[1] = 1;
                b[2] = 0.01f * i;
                articles.Add(new CorpusArticle($"{symbol}-B{i}", symbol, b));
            }
        }
        return articles;
    }

    [Fact]
    public void RunReal_RecoversSeparatedGroups_AndIsDeterministic()
    {
        var first = ClusteringEvaluation.RunReal(TwoSymbols(), seed: 7, subSamples: 3);
        var second = ClusteringEvaluation.RunReal(TwoSymbols(), seed: 7, subSamples: 3);

        Assert.Equal(2, first.Stability.Count);
        for (int i = 0; i < first.Stability.Count; i++)
        {
            var row = first.Stability[i];
            Assert.Equal(first.Stability[i], second.Stability[i]);
            Assert.Equal(12, row.Articles);
            Assert.Equal(2, row.Clusters);
            Assert.Equal(1.0, row.MedianSubsampleAri, 9);
            Assert.Equal(0.0, row.MedianSubsampleSplit, 9);
            Assert.Equal(0.0, row.MedianSubsampleMerge, 9);
            Assert.InRange(row.CenteredAri, 0, 1);
            Assert.InRange(row.DensityAri, 0, 1);
            Assert.InRange(row.TwoStageAri, 0, 1);
        }

        Assert.Equal(new[] { "raw", "centered" }, first.Sweeps.Select(s => s.Representation));
        foreach (var sweep in first.Sweeps)
        {
            Assert.Equal(41, sweep.Points.Count);
            // Both groups are tight, so every threshold keeps exactly two.
            Assert.All(sweep.Points, p => Assert.Equal(2, p.Clusters));
            Assert.True(sweep.Points[0].Silhouette > 0.9);
            Assert.All(sweep.Points, p =>
            {
                Assert.InRange(p.LargestShare, 0, 1);
                Assert.InRange(p.SingletonRate, 0, 1);
                Assert.InRange(p.Silhouette, -1, 1);
            });
        }
    }
}
