using Microsoft.EntityFrameworkCore;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Hot query predicates must be backed by indexes; SQL Server does not add them
// on its own and the schema is created from this model.
public class ModelIndexTests
{
    private static StockTimeMachineDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static bool HasIndex<TEntity>(StockTimeMachineDbContext db, params string[] properties)
    {
        var entity = db.Model.FindEntityType(typeof(TEntity));
        return entity is not null && entity.GetIndexes().Any(i =>
            i.Properties.Select(p => p.Name).SequenceEqual(properties));
    }

    [Fact]
    public void ArticleRelevance_SymbolAndDecision_AreIndexed()
    {
        using var db = CreateDb();
        Assert.True(HasIndex<ArticleRelevance>(db, nameof(ArticleRelevance.Symbol), nameof(ArticleRelevance.Decision)),
            "GetUncertain filters ArticleRelevances by Symbol + Decision");
    }

    [Fact]
    public void InvestigationJob_StatusAndTimestamps_AreIndexed()
    {
        using var db = CreateDb();
        Assert.True(HasIndex<InvestigationJob>(db, nameof(InvestigationJob.Status), nameof(InvestigationJob.CreatedAtUtc)),
            "reaping filters by Status + CreatedAtUtc");
        Assert.True(HasIndex<InvestigationJob>(db, nameof(InvestigationJob.Status), nameof(InvestigationJob.UpdatedAtUtc)),
            "pruning filters by Status + UpdatedAtUtc");
    }
}
