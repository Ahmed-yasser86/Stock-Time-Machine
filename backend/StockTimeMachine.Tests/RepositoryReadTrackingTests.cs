using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Counts compiled queries so a test can prove a read path no longer issues
// one round-trip per row (or two reads where one join suffices).
public sealed class QueryCounter : IQueryExpressionInterceptor
{
    private readonly List<string> _queries = new();

    public int Count => _queries.Count;
    public IReadOnlyList<string> Queries
    {
        get
        {
            lock (_queries)
                return _queries.ToList();
        }
    }

    public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
    {
        lock (_queries)
            _queries.Add(queryExpression.ToString());
        return queryExpression;
    }
}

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

    // Every read-only query on the persistence ports: a read endpoint must
    // leave the change tracker empty. One tracked row per read leaks into the
    // long-lived SSE scope and grows memory with the payload.
    [Fact]
    public async Task AllReadOnlyQueries_LeaveTheChangeTrackerEmpty()
    {
        using var db = CreateDb();
        var day = new DateOnly(2020, 1, 15);
        db.Companies.Add(new Company { Symbol = "TSLA", Name = "Tesla, Inc.", Cik = "0000000001" });
        db.NewsArticles.Add(new NewsArticle
        {
            Id = "n1", Title = "Title", Url = "https://example.com/1", Source = "GDELT",
            PublishedAt = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc), CompanySymbol = "TSLA",
        });
        db.PricePoints.Add(new PricePoint
        {
            CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 2), Close = 100m,
        });
        db.SecFilings.Add(new SecFiling
        {
            AccessionNumber = "001", FormType = "10-K", CompanySymbol = "TSLA",
            FiledAt = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc),
        });
        db.ArticleEmbeddings.Add(new ArticleEmbedding { ArticleId = "n1", Model = "m1", VectorJson = "[1]" });
        db.ArticleRelevances.Add(new ArticleRelevance { ArticleId = "n1", Symbol = "TSLA", Decision = RelevanceDecisions.Uncertain });
        db.ArticleSentiments.Add(new ArticleSentiment { ArticleId = "n1", Model = "m1", TextHash = "h" });
        db.FilingSummaries.Add(new FilingSummaryRecord { AccessionNumber = "001", StructuredJson = "{}" });
        db.HypeCases.Add(new HypeCase
        {
            Id = "TSLA:2020-01-10", CompanySymbol = "TSLA", PeakDate = new DateOnly(2020, 1, 10),
            DecisionDate = new DateOnly(2020, 1, 10), CaseJson = "{}",
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);
        var hype = new HypeCaseStore(db, NullLogger<HypeCaseStore>.Instance);
        var companies = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);
        var ids = new[] { "n1" };
        var cases = new (string Name, Func<Task> Run)[]
        {
            ("INewsRepository.GetNewsAsOf", () => repo.GetNewsAsOf("TSLA", day)),
            ("INewsRepository.GetNewsAsOf(source)", () => repo.GetNewsAsOf("TSLA", day, NewsSources.Gdelt)),
            ("IPriceRepository.GetPricesAsOf", () => repo.GetPricesAsOf("TSLA", day)),
            ("IPriceRepository.GetPriceRange", () => repo.GetPriceRange("TSLA", new DateOnly(2020, 1, 1), day)),
            ("IPriceRepository.GetPricesAfter", () => repo.GetPricesAfter("TSLA", new DateOnly(2020, 1, 1))),
            ("IFilingRepository.GetFilingsAsOf", () => repo.GetFilingsAsOf("TSLA", day)),
            ("IFilingRepository.GetFilingsAfter", () => repo.GetFilingsAfter("TSLA", new DateOnly(2020, 1, 1))),
            ("IFilingRepository.GetFilingSummary", () => repo.GetFilingSummary("001")),
            ("IAiCacheRepository.GetEmbedding", () => repo.GetEmbedding("n1", "m1")),
            ("IAiCacheRepository.GetEmbeddings", () => repo.GetEmbeddings(ids, "m1")),
            ("IAiCacheRepository.GetRelevance", () => repo.GetRelevance("n1", "TSLA")),
            ("IAiCacheRepository.GetRelevances", () => repo.GetRelevances(ids, "TSLA")),
            ("IAiCacheRepository.GetSentiment", () => repo.GetSentiment("n1", "m1")),
            ("IAiCacheRepository.GetSentiments", () => repo.GetSentiments(ids, "m1")),
            ("IAiCacheRepository.GetUncertain", () => repo.GetUncertain("TSLA", day)),
            ("IHypeCaseStore.GetAsync", () => hype.GetAsync("TSLA", new DateOnly(2020, 1, 10))),
            ("IHypeCaseStore.ListBySymbolAsync", () => hype.ListBySymbolAsync("TSLA")),
            ("IHypeCaseStore.ListRecentAsync", () => hype.ListRecentAsync()),
            ("IHypeCaseStore.ListAllAsync", () => hype.ListAllAsync()),
            ("ICompanyRepository.GetBySymbol", () => companies.GetBySymbol("TSLA")),
            ("ICompanyRepository.GetByCik", () => companies.GetByCik("0000000001")),
            ("ICompanyRepository.Search", () => companies.Search("TSLA")),
        };

        foreach (var (name, run) in cases)
        {
            db.ChangeTracker.Clear();
            await run();
            var tracked = db.ChangeTracker.Entries().Select(e => e.Entity.GetType().Name).ToList();
            Assert.True(tracked.Count == 0, $"{name} tracked {string.Join(", ", tracked)}");
        }
    }

    // The uncertain-review queue used to read the news ids, read the
    // relevances, then filter them in memory (two queries + a set). One join.
    [Fact]
    public async Task GetUncertain_ExecutesOneQuery()
    {
        var counter = new QueryCounter();
        // Own internal service provider: the compiled-query cache lives there,
        // so a shared provider would hide the interceptor behind an earlier
        // test's compiled query.
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddEntityFrameworkInMemoryDatabase();
        services.AddSingleton<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor>(counter);
        using var db = new StockTimeMachineDbContext(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .UseInternalServiceProvider(
                    Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions
                        .BuildServiceProvider(services))
                .Options);
        var day = new DateOnly(2020, 1, 15);
        db.NewsArticles.Add(new NewsArticle
        {
            Id = "n1", Title = "T", Url = "https://example.com/1", Source = "GDELT",
            PublishedAt = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc), CompanySymbol = "TSLA",
        });
        db.ArticleRelevances.Add(new ArticleRelevance
        {
            ArticleId = "n1", Symbol = "TSLA", Decision = RelevanceDecisions.Uncertain,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        var rows = await repo.GetUncertain("TSLA", day);

        Assert.Single(rows);
        Assert.True(counter.Count == 1, $"compiled queries: {counter.Count}");
    }

    // Store paths must ask the database only about the keys they received,
    // not load every existing key for the symbol on each call.
    [Fact]
    public async Task StorePrices_FiltersExistingKeysInTheQuery()
    {
        var counter = new QueryCounter();
        var services = new ServiceCollection();
        services.AddEntityFrameworkInMemoryDatabase();
        services.AddSingleton<IInterceptor>(counter);
        using var db = new StockTimeMachineDbContext(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .UseInternalServiceProvider(ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services))
                .Options);
        db.PricePoints.Add(new PricePoint { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 2), Close = 100m });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StorePrices("TSLA", new[]
        {
            new PricePoint { Date = new DateOnly(2020, 1, 3), Close = 101m },
        });

        Assert.Contains(counter.Queries, q => q.Contains(".Contains("));
    }
}
