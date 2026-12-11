using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Source filtering is an equality predicate on the persisted key, not a
// LIKE scan over the provider label. Unknown labels stay "other" instead of
// being silently treated as GDELT, and Cloud still outranks plain GDELT.
public class NewsSourceKeyTests
{
    [Theory]
    [InlineData("GDELT Cloud via washingtonexaminer.com", "gdelt-cloud")]
    [InlineData("GDELT", "gdelt")]
    [InlineData("Alpha Vantage", "alphavantage")]
    [InlineData("MarketAux", "marketaux")]
    [InlineData("Some Other Wire", "other")]
    [InlineData("", "other")]
    public void KeyFor_NormalizesTheProviderLabel(string source, string expected)
    {
        Assert.Equal(expected, NewsSources.KeyFor(source));
    }

    [Fact]
    public async Task StoreNews_PersistsTheNormalizedKey()
    {
        using var db = NewDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StoreNews("MSFT", new[] { Article("a1", "GDELT Cloud via example.com", new DateTime(2026, 6, 11)) });

        var stored = await db.NewsArticles.SingleAsync();
        Assert.Equal(NewsSources.GdeltCloud, stored.SourceKey);
    }

    [Fact]
    public async Task GetNewsAsOf_SourceFilter_UsesTheNormalizedKey()
    {
        using var db = NewDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);
        await repo.StoreNews("MSFT", new[]
        {
            Article("a-gdelt", "GDELT", new DateTime(2026, 6, 10)),
            Article("a-cloud", "GDELT Cloud via example.com", new DateTime(2026, 6, 11)),
            Article("a-av", "Alpha Vantage", new DateTime(2026, 6, 12)),
        });
        var date = new DateOnly(2026, 6, 15);

        var gdelt = await repo.GetNewsAsOf("MSFT", date, NewsSources.Gdelt);
        var av = await repo.GetNewsAsOf("MSFT", date, NewsSources.AlphaVantage);
        var all = await repo.GetNewsAsOf("MSFT", date);

        // The user-facing GDELT selection covers both the keyless API and Cloud.
        Assert.Equal(new[] { "a-cloud", "a-gdelt" }, gdelt.Select(n => n.Id).OrderBy(x => x));
        Assert.Equal(new[] { "a-av" }, av.Select(n => n.Id));
        Assert.Equal(3, all.Count);
    }

    private static StockTimeMachineDbContext NewDb() => new(
        new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static NewsArticle Article(string id, string source, DateTime published) => new()
    {
        Id = id, Title = "t " + id, Description = "d", Source = source,
        PublishedAt = published, Url = "https://example.com/" + id, CompanySymbol = "MSFT",
    };
}
