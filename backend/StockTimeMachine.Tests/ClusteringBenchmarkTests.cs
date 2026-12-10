using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Measures the clustering cost on a realistic shape: groups of near-duplicate
// vectors (as embedding models produce for same-story articles), which forces
// many merges rather than stopping after the first scan.
public class ClusteringBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public ClusteringBenchmarkTests(ITestOutputHelper output) => _output = output;

    private static List<float[]> Corpus(int groups, int perGroup, int dims)
    {
        uint seed = 12345;
        double Next() { seed = seed * 1664525 + 1013904223; return seed / (double)uint.MaxValue * 2 - 1; }
        var vectors = new List<float[]>();
        for (int g = 0; g < groups; g++)
        {
            var baseVec = Enumerable.Range(0, dims).Select(_ => (float)Next()).ToArray();
            for (int k = 0; k < perGroup; k++)
                vectors.Add(baseVec.Select(x => (float)(x + Next() * 0.1)).ToArray());
        }
        return vectors;
    }

    [Fact]
    public void Cluster_NearDuplicateCorpus_CompletesWithinBudget()
    {
        var vectors = Corpus(groups: 40, perGroup: 6, dims: 64);

        var sw = Stopwatch.StartNew();
        var clusters = EmbeddingClustering.Cluster(vectors);
        sw.Stop();

        _output.WriteLine($"vectors={vectors.Count} clusters={clusters.Count} elapsedMs={sw.ElapsedMilliseconds}");
        Assert.NotEmpty(clusters);
        // Generous bound; the pre-matrix implementation is far slower at this size.
        Assert.True(sw.ElapsedMilliseconds < 3000, $"clustering took {sw.ElapsedMilliseconds} ms");
    }
}
