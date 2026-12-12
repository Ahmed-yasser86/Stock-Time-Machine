namespace StockTimeMachine.RealBenchmark.Tests;

public class ArtifactLocationTests
{
    [Fact]
    public void Explicit_flag_wins_over_environment()
    {
        var root = Path.Combine(Path.GetTempPath(), "stm-root");
        var shared = Path.Combine(Path.GetTempPath(), "stm-shared");
        var environment = Path.Combine(Path.GetTempPath(), "stm-env");
        Assert.Equal(Path.GetFullPath(shared), Program.ResolveArtifacts(root, shared, environment));
    }

    [Fact]
    public void Environment_variable_is_used_when_no_flag()
    {
        var root = Path.Combine(Path.GetTempPath(), "stm-root");
        var shared = Path.Combine(Path.GetTempPath(), "stm-shared");
        Assert.Equal(Path.GetFullPath(shared), Program.ResolveArtifacts(root, null, shared));
    }

    [Fact]
    public void Default_stays_repository_local()
    {
        var root = Path.Combine(Path.GetTempPath(), "stm-root");
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "artifacts", "benchmark")),
            Program.ResolveArtifacts(root, null, null));
    }
}

public class WeightingBootstrapTests
{
    [Fact]
    public void Paired_cluster_bootstrap_detects_a_consistent_auc_gain()
    {
        var labels = new List<bool>();
        var scoresA = new List<double>();
        var scoresB = new List<double>();
        var clusterA = new List<string>();
        var clusterB = new List<string>();
        for (int i = 0; i < 80; i++)
        {
            var positive = i % 2 == 0;
            labels.Add(positive);
            scoresA.Add(positive ? 0.9 + (i % 3) * 0.01 : 0.1 + (i % 3) * 0.01);
            scoresB.Add(0.5 + ((i % 5) - 2) * 0.01);
            clusterA.Add("c" + (i % 8));
            clusterB.Add("d" + (i % 8));
        }

        var (low, high, mean) = BenchmarkRunner.ClusterBootstrapDeltaCi(
            clusterA, clusterB, scoresA, scoresB, labels, 400, 0.95, 12345);

        Assert.True(mean > 0.2, $"mean {mean}");
        Assert.True(low > 0, $"low {low}");
        Assert.True(high >= low);
    }

    [Fact]
    public void Paired_cluster_bootstrap_is_centered_when_schemes_are_identical()
    {
        var labels = Enumerable.Range(0, 40).Select(i => i % 2 == 0).ToList();
        var scores = Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? 0.8 : 0.2).ToList();
        var clusters = Enumerable.Range(0, 40).Select(i => "c" + (i % 6)).ToList();

        var (low, high, mean) = BenchmarkRunner.ClusterBootstrapDeltaCi(
            clusters, clusters, scores, scores, labels, 200, 0.95, 7);

        Assert.Equal(0, mean, 12);
        Assert.True(low <= 0 && high >= 0);
    }
}
