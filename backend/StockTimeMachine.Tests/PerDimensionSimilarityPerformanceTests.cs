using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Resource measurement, not a speed claim: the numbers are printed from an
// observed run and the assertions are deliberately loose regression guards.
// The event layer is local compute only - no provider call, no embedding.
public class PerDimensionSimilarityPerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerDimensionSimilarityPerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static IReadOnlyList<ThreadSimilarityInput> Corpus(int pairs, int membersPerSide)
    {
        var titles = new[]
        {
            "Company raises guidance after record revenue",
            "SEC opens investigation into accounting",
            "Board announces dividend and buyback",
            "Analyst upgrades shares on product launch",
            "Layoffs hit the factory network",
            "Unrelated zzz headline",
        };
        var result = new List<ThreadSimilarityInput>(pairs);
        for (var p = 0; p < pairs; p++)
        {
            var a = Enumerable.Range(0, membersPerSide)
                .Select(i => new ThreadMember($"a{p}-{i}", titles[(p + i) % titles.Length], "cached description"))
                .ToList();
            var b = Enumerable.Range(0, membersPerSide)
                .Select(i => new ThreadMember($"b{p}-{i}", titles[(p + i + 1) % titles.Length], "cached description"))
                .ToList();
            var cross = Enumerable.Range(0, membersPerSide * membersPerSide)
                .Select(i => 0.5 + (i % 40) / 100.0)
                .ToList();
            result.Add(new ThreadSimilarityInput("AAPL", "MSFT", a, b, cross, 0.6));
        }
        return result;
    }

    private (double Ms, long Bytes) Measure(
        IPerDimensionSimilarity sut, IReadOnlyList<ThreadSimilarityInput> corpus, bool includeEventLayer)
    {
        // Warm up so JIT and regex compilation are not charged to the sample.
        sut.Build(corpus.Take(1).ToList(), includeEventLayer);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        sut.Build(corpus, includeEventLayer);
        watch.Stop();
        var after = GC.GetAllocatedBytesForCurrentThread();
        return (watch.Elapsed.TotalMilliseconds, after - before);
    }

    [Fact]
    public void Build_MeasuresFlagOffVersusFlagOn()
    {
        const int pairs = 200;
        const int members = 30;
        var sut = new PerDimensionSimilarity(new LexicalEventFamilyExtractor());
        var corpus = Corpus(pairs, members);

        var off = Measure(sut, corpus, includeEventLayer: false);
        var on = Measure(sut, corpus, includeEventLayer: true);

        _output.WriteLine($"corpus: {pairs} thread pairs x {members} members/side");
        _output.WriteLine($"flag off: {off.Ms:F1} ms, {off.Bytes / 1024.0 / 1024.0:F1} MB allocated");
        _output.WriteLine($"flag on : {on.Ms:F1} ms, {on.Bytes / 1024.0 / 1024.0:F1} MB allocated");
        _output.WriteLine($"event layer marginal: {on.Ms - off.Ms:F1} ms, " +
                          $"{(on.Bytes - off.Bytes) / 1024.0 / 1024.0:F1} MB");

        // Loose guards: a pathological regression, not a performance target.
        Assert.True(on.Ms < 10_000, $"event layer took {on.Ms:F0} ms");
        Assert.True(on.Bytes < 512L * 1024 * 1024, $"event layer allocated {on.Bytes} bytes");
        // The event layer can only add work.
        Assert.True(on.Bytes >= off.Bytes);
    }
}
