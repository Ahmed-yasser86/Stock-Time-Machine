using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Read-only repository queries must not populate the change tracker.
public class RepositoryReadTrackingTests
{
    private static StockTimeMachineDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new StockTimeMachineDbContext(options);
    }

    [Fact]
    public async Task GetNewsAsOf_Read_DoesNotTrackEntities()
    {
        using var db = CreateDb();
        db.NewsArticles.Add(new NewsArticle
        {
            Id = "n1",
            Title = "Title",
            Url = "https://example.com/1",
            Source = "GDELT",
            PublishedAt = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            CompanySymbol = "TSLA",
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);
        var rows = await repo.GetNewsAsOf("TSLA", new DateOnly(2020, 1, 15));

        Assert.NotEmpty(rows);
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
