using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The production per-dimension contract. These pin its shape (a vector, never
// one number), its honest nulls, the flag-off path, and the properties a
// similarity must have (symmetry, bounds, mid-rank percentiles).
public class PerDimensionSimilarityTests
{
    private static readonly IPerDimensionSimilarity Sut =
        new PerDimensionSimilarity(new LexicalEventFamilyExtractor());

    private static ThreadMember M(string id, string title, string description = "") =>
        new(id, title, description);

    private static ThreadSimilarityInput Pair(
        IReadOnlyList<ThreadMember>? a = null,
        IReadOnlyList<ThreadMember>? b = null,
        IReadOnlyList<double>? cross = null,
        double bbm = 0.7,
        string aSymbol = "AAPL",
        string bSymbol = "MSFT") => new(
        aSymbol, bSymbol,
        a ?? new[] { M("a1", "Apple earnings revenue beat") },
        b ?? new[] { M("b1", "Microsoft profit margin grows") },
        cross ?? new double[] { 0.8, 0.6 },
        bbm);

    [Fact]
    public void Build_ReportsEveryDimensionAndNeverFusesThem()
    {
        var contract = Sut.Build(new[] { Pair() }, includeEventLayer: true).Single();

        Assert.Equal(7, contract.All().Count);
        Assert.Equal(SimilarityContract.CurrentVersion, contract.Version);
        Assert.NotNull(contract.Company.Score);
        Assert.NotNull(contract.Event.Score);
        Assert.NotNull(contract.Topical.Score);
        Assert.Null(contract.Stance.Score);
        Assert.Null(contract.Negation.Score);
        Assert.Null(contract.Temporal.Score);
        Assert.Null(contract.Narrative.Score);
        Assert.All(new[] { contract.Stance, contract.Negation, contract.Temporal, contract.Narrative },
            d => Assert.False(string.IsNullOrWhiteSpace(d.Reason)));
        // The embedded companion is the thread-level BBM over raw vectors,
        // labelled as such - never an event-unit score.
        Assert.Equal(0.7, contract.Event.Secondary["thread_bbm"], 12);
        Assert.DoesNotContain("event_unit_bbm", contract.Event.Secondary.Keys);
    }

    [Fact]
    public void Build_EventDimensionIsOffWhenTheLayerIsOff()
    {
        var contract = Sut.Build(new[] { Pair() }, includeEventLayer: false).Single();

        Assert.Null(contract.Event.Score);
        Assert.Contains("SymbolicEventLayer", contract.Event.Reason);
        // Everything else still stands: the contract does not depend on the
        // event layer to report company/topical.
        Assert.NotNull(contract.Company.Score);
        Assert.NotNull(contract.Topical.Score);
    }

    [Fact]
    public void Build_NullPercentileIsMidRank()
    {
        var low = Pair(cross: new double[] { 0.2 });
        var high = Pair(cross: new double[] { 0.8 });

        var contracts = Sut.Build(new[] { low, high }, includeEventLayer: false);

        Assert.Equal(0.25, contracts[0].Topical.NullPercentile!.Value, 12);
        Assert.Equal(0.75, contracts[1].Topical.NullPercentile!.Value, 12);
        Assert.Equal(2, contracts[0].Topical.NullN);
    }

    [Fact]
    public void Build_NullPercentileIsNullWithOneScoredPair()
    {
        var contract = Sut.Build(new[] { Pair() }, includeEventLayer: true).Single();

        Assert.Null(contract.Topical.NullPercentile);
        Assert.Equal(1, contract.Topical.NullN);
    }

    [Fact]
    public void Build_IsSymmetric()
    {
        var ab = Sut.Build(new[] { Pair() }, includeEventLayer: true).Single();
        var ba = Sut.Build(new[]
        {
            Pair(
                a: new[] { M("b1", "Microsoft profit margin grows") },
                b: new[] { M("a1", "Apple earnings revenue beat") },
                aSymbol: "MSFT",
                bSymbol: "AAPL"),
        }, includeEventLayer: true).Single();

        Assert.Equal(ab.Company.Score, ba.Company.Score);
        Assert.Equal(ab.Event.Score, ba.Event.Score);
        Assert.Equal(ab.Topical.Score, ba.Topical.Score);
        Assert.Equal(ab.Company.Secondary["metadata_exact"], ba.Company.Secondary["metadata_exact"]);
    }

    [Fact]
    public void Build_ScoresStayInTheUnitInterval()
    {
        var contract = Sut.Build(new[] { Pair() }, includeEventLayer: true).Single();

        foreach (var dimension in contract.All().Where(d => d.Score.HasValue))
            Assert.InRange(dimension.Score!.Value, 0, 1);
        foreach (var dimension in contract.All())
            Assert.InRange(dimension.Coverage, 0, 1);
    }

    [Fact]
    public void Build_EmptyInputReturnsEmpty()
    {
        Assert.Empty(Sut.Build(Array.Empty<ThreadSimilarityInput>(), includeEventLayer: true));
    }

    [Fact]
    public void Build_NoCrossPairs_TopicalIsNullWithReason()
    {
        var contract = Sut.Build(new[] { Pair(cross: Array.Empty<double>()) }, includeEventLayer: true).Single();

        Assert.Null(contract.Topical.Score);
        Assert.Contains("distinct-id", contract.Topical.Reason);
    }

    [Fact]
    public void Build_CoverageCountsUnmatchedArticles()
    {
        var contract = Sut.Build(new[]
        {
            Pair(
                a: new[] { M("a1", "Company earnings revenue"), M("a2", "zzz unmatched") },
                b: new[] { M("b1", "Profit margin earnings") }),
        }, includeEventLayer: true).Single();

        Assert.Equal(2.0 / 3.0, contract.Event.Coverage, 12);
        Assert.True(contract.Event.Score > 0);
    }

    [Fact]
    public void Build_CompanyMetadataIsSeparateFromTheLexicalScore()
    {
        var contract = Sut.Build(new[] { Pair() }, includeEventLayer: false).Single();

        Assert.Equal(0, contract.Company.Secondary["metadata_exact"]);
        Assert.Equal("lexical_token_jaccard", contract.Company.Primary);
        Assert.Contains("not a semantic", contract.Company.Explanation);
    }
}
