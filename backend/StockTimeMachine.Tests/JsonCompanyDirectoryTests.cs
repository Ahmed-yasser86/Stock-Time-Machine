using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class JsonCompanyDirectoryTests
{
    [Fact]
    public void TryGet_KnownSymbol_ReturnsCompanyInfo()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var ok = dir.TryGet("TSLA", out var c);

        Assert.True(ok);
        Assert.NotNull(c);
        Assert.Equal("Tesla, Inc.", c!.Name);
        Assert.Equal("0001318605", c.Cik);
        Assert.Equal("NASDAQ", c.Exchange);
        Assert.Equal("Consumer Discretionary", c.Sector);
    }

    [Fact]
    public void TryGetCik_TSLA_ReturnsCik()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var ok = dir.TryGetCik("TSLA", out var cik);

        Assert.True(ok);
        Assert.Equal("0001318605", cik);
    }

    [Fact]
    public void TryGetCik_CaseInsensitive()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var ok = dir.TryGetCik("tsla", out var cik);

        Assert.True(ok);
        Assert.Equal("0001318605", cik);
    }

    [Fact]
    public void TryGet_UnknownSymbol_ReturnsFalse()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var ok = dir.TryGet("ZZZZ", out var c);

        Assert.False(ok);
        Assert.Null(c);
    }

    [Fact]
    public void Search_ByNamePrefix_ReturnsMatches()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var results = dir.Search("Apple");

        Assert.Contains(results, c => c.Symbol == "AAPL");
    }

    [Fact]
    public void Search_EmptyQuery_ReturnsEmpty()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var results = dir.Search("");

        Assert.Empty(results);
    }

    [Fact]
    public void All_HasAtLeast20Companies()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var all = dir.All();

        Assert.True(all.Count >= 20);
    }

    [Fact]
    public void TryGetCik_NonCuratedSecFiler_ResolvesCik()
    {
        // Production coverage: any SEC filer resolves, not just the
        // curated mega-caps (AMD was previously unresolvable).
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var ok = dir.TryGetCik("AMD", out var cik);

        Assert.True(ok);
        Assert.Equal("0000002488", cik);
    }

    [Fact]
    public void All_HasBroadSecCoverage()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        Assert.True(dir.All().Count >= 9000);
    }

    [Fact]
    public void All_CuratedRegistry_CoversEveryGicsSector()
    {
        // One company per GICS sector at minimum: a cross-sector claim is
        // meaningless while whole sectors are absent from the registry.
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var present = dir.All()
            .Select(c => c.Sector)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var sector in new[]
                 {
                     "Technology", "Communication Services", "Consumer Discretionary",
                     "Consumer Staples", "Health Care", "Financials", "Energy",
                     "Materials", "Industrials", "Utilities", "Real Estate",
                 })
        {
            Assert.Contains(sector, present);
        }
    }

    [Fact]
    public void Search_CommonTerm_ReturnsCappedResults()
    {
        var dir = new JsonCompanyDirectory(NullLogger<JsonCompanyDirectory>.Instance);

        var results = dir.Search("A");

        Assert.Equal(10, results.Count);
    }
}