using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class CompanyRepositoryTests
{
    private StockTimeMachineDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new StockTimeMachineDbContext(options);
    }

    [Fact]
    public async Task Add_ShouldPersistCompany()
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        var company = new Company { Symbol = "TSLA", Name = "Tesla, Inc.", Cik = "0001318605" };
        await repo.Add(company);

        var found = await db.Companies.FindAsync("TSLA");
        Assert.NotNull(found);
        Assert.Equal("Tesla, Inc.", found.Name);
    }

    [Fact]
    public async Task Add_NormalizesAndClampsProviderStringsToColumns()
    {
        // Regression (XOM 2026-06-17): SEC EDGAR returns full exchange names
        // ("NEW YORK STOCK EXCHANGE", 22 chars) against nvarchar(20). One
        // long field voided the save and poisoned every later save sharing
        // the tracked context. InMemory ignores column widths, so this pins
        // the code-level contract: mapped codes + hard clamps, always.
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        var saved = await repo.Add(new Company
        {
            Symbol = "XOM",
            Name = "Exxon Mobil Corp.",
            Cik = "34088",
            Exchange = "NEW YORK STOCK EXCHANGE",
            Sector = new string('s', 150),
            Industry = new string('i', 250),
        });

        Assert.Equal("NYSE", saved.Exchange);
        Assert.Equal("0000034088", saved.Cik);
        Assert.Equal(100, saved.Sector.Length);
        Assert.Equal(200, saved.Industry.Length);
        Assert.NotNull(await db.Companies.FindAsync("XOM"));
    }

    [Theory]
    [InlineData("NEW YORK STOCK EXCHANGE", "NYSE")]
    [InlineData("New York Stock Exchange Arca", "NYSE ARCA")]
    [InlineData("NASDAQ STOCK MARKET", "NASDAQ")]
    [InlineData("Nasdaq", "NASDAQ")]
    [InlineData("NYSE ARCA", "NYSE ARCA")]
    [InlineData("OTC Markets", "OTC")]
    public async Task Add_MapsExchangeVariantsToCodes(string raw, string expected)
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        var saved = await repo.Add(new Company
        {
            Symbol = $"T{expected.Length}",
            Name = "Test",
            Cik = "0000000001",
            Exchange = raw,
        });

        Assert.Equal(expected, saved.Exchange);
    }

    [Fact]
    public async Task GetBySymbol_ShouldReturnCompany()
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        await repo.Add(new Company { Symbol = "AAPL", Name = "Apple Inc.", Cik = "0000320193" });
        var result = await repo.GetBySymbol("aapl");

        Assert.NotNull(result);
        Assert.Equal("AAPL", result.Symbol);
    }

    [Fact]
    public async Task Search_ShouldMatchByName()
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        await repo.Add(new Company { Symbol = "MSFT", Name = "Microsoft Corporation", Cik = "0000789019" });
        await repo.Add(new Company { Symbol = "TSLA", Name = "Tesla, Inc.", Cik = "0001318605" });

        var results = await repo.Search("Tesla");
        Assert.Single(results);
        Assert.Equal("TSLA", results[0].Symbol);
    }

    [Fact]
    public async Task Search_ShouldMatchBySymbol()
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        await repo.Add(new Company { Symbol = "MSFT", Name = "Microsoft Corporation", Cik = "0000789019" });
        var results = await repo.Search("MSFT");
        Assert.Single(results);
        Assert.Equal("MSFT", results[0].Symbol);
    }

    [Fact]
    public async Task GetBySymbol_ShouldReturnNullForUnknown()
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        var result = await repo.GetBySymbol("UNKNOWN");
        Assert.Null(result);
    }

    [Fact]
    public async Task Add_DuplicateSymbol_ShouldThrow()
    {
        using var db = CreateDb();
        var repo = new CompanyRepository(db, NullLogger<CompanyRepository>.Instance);

        await repo.Add(new Company { Symbol = "TSLA", Name = "Tesla Old", Cik = "001" });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repo.Add(new Company { Symbol = "TSLA", Name = "Tesla New", Cik = "002" }));
    }
}

public class HistoricalDataRepositoryTests
{
    private StockTimeMachineDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new StockTimeMachineDbContext(options);
    }

    [Fact]
    public async Task StoreFilings_ShouldNotCreateDuplicates()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        var filings = new List<SecFiling>
        {
            new() { AccessionNumber = "001", FormType = "10-K", FiledAt = new DateTime(2020, 1, 10, 0, 0, 0, DateTimeKind.Utc) }
        };

        await repo.StoreFilings("TSLA", filings);
        await repo.StoreFilings("TSLA", filings);

        Assert.Equal(1, await db.SecFilings.CountAsync());
    }

    [Fact]
    public async Task StorePrices_ShouldNotCreateDuplicates()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        var prices = new List<PricePoint>
        {
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 15), Close = 100m }
        };

        await repo.StorePrices("TSLA", prices);
        await repo.StorePrices("TSLA", prices);

        Assert.Equal(1, await db.PricePoints.CountAsync());
    }

    [Fact]
    public async Task GetFilingsAsOf_ShouldFilterByDate()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StoreFilings("TSLA", new List<SecFiling>
        {
            new() { AccessionNumber = "001", FormType = "10-K", FiledAt = new DateTime(2020, 1, 10, 0, 0, 0, DateTimeKind.Utc) },
            new() { AccessionNumber = "002", FormType = "10-Q", FiledAt = new DateTime(2020, 1, 20, 0, 0, 0, DateTimeKind.Utc) }
        });

        var result = await repo.GetFilingsAsOf("TSLA", new DateOnly(2020, 1, 15));
        Assert.Single(result);
        Assert.Equal("10-K", result[0].FormType);
    }

    [Fact]
    public async Task GetNewsAsOf_ExcludesNextDayCloudRows()
    {
        // Regression (NVDA 2026-06-01 move showed 2026-06-02 articles):
        // GDELT Cloud stores story_date as midnight UTC, which precedes the
        // end-of-day-Eastern instant cutoff — so without a calendar-day bound
        // the next day's stories leak into the read. True-timestamp rows
        // (Alpha Vantage) keep the instant rule.
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);
        var asOf = new DateOnly(2026, 6, 1);
        db.NewsArticles.AddRange(
            new NewsArticle
            {
                Id = "cloud-ok", Title = "June 1 story", Source = "GDELT Cloud via example.com",
                PublishedAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                Url = "https://example.com/1", CompanySymbol = "NVDA",
            },
            new NewsArticle
            {
                Id = "cloud-next", Title = "June 2 story", Source = "GDELT Cloud via example.com",
                PublishedAt = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc),
                Url = "https://example.com/2", CompanySymbol = "NVDA",
            },
            new NewsArticle
            {
                Id = "av-late", Title = "June 1 evening story", Source = "Alpha Vantage",
                PublishedAt = new DateTime(2026, 6, 2, 2, 0, 0, DateTimeKind.Utc),
                Url = "https://example.com/3", CompanySymbol = "NVDA",
            });
        await db.SaveChangesAsync();

        var result = await repo.GetNewsAsOf("NVDA", asOf, NewsSources.Gdelt);

        Assert.DoesNotContain(result, n => n.Id == "cloud-next");
        Assert.Contains(result, n => n.Id == "cloud-ok");

        // True-timestamp rows keep the instant rule: June 2 02:00 UTC is
        // June 1 22:00 Eastern — knowable on June 1, correctly admitted.
        var av = await repo.GetNewsAsOf("NVDA", asOf, NewsSources.AlphaVantage);
        Assert.Contains(av, n => n.Id == "av-late");
    }

    [Fact]
    public async Task GetNewsAsOf_UnfilteredOverload_ExcludesNextDayCloudRows()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);
        db.NewsArticles.AddRange(
            new NewsArticle
            {
                Id = "cloud-next", Title = "June 2 story", Source = "GDELT Cloud",
                PublishedAt = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc),
                Url = "https://example.com/2", CompanySymbol = "NVDA",
            });
        await db.SaveChangesAsync();

        var result = await repo.GetNewsAsOf("NVDA", new DateOnly(2026, 6, 1));

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetPricesAsOf_ShouldFilterByDate()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StorePrices("TSLA", new List<PricePoint>
        {
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 14), Close = 99m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 15), Close = 100m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 16), Close = 101m }
        });

        var result = await repo.GetPricesAsOf("TSLA", new DateOnly(2020, 1, 15));
        Assert.Equal(2, result.Count);
        Assert.All(result, p => Assert.True(p.Date <= new DateOnly(2020, 1, 15)));
    }

    [Fact]
    public async Task GetNewsAsOf_SourceFiltered_BypassesOtherSourceBurst()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        // 55 newest Alpha Vantage rows push 3 older GDELT rows out of the
        // legacy top-50 read; the source-filtered read must still find them.
        var articles = new List<NewsArticle>();
        for (int i = 0; i < 3; i++)
            articles.Add(new NewsArticle
            {
                Id = $"g{i}", Title = $"G {i}", Source = "GDELT Cloud",
                PublishedAt = new DateTime(2020, 1, 5 + i, 0, 0, 0, DateTimeKind.Utc),
                Url = $"https://example.com/g{i}", CompanySymbol = "TSLA",
            });
        for (int i = 0; i < 55; i++)
            articles.Add(new NewsArticle
            {
                Id = $"a{i}", Title = $"A {i}", Source = "Alpha Vantage",
                PublishedAt = new DateTime(2020, 2, 1 + (i % 27), 0, 0, 0, DateTimeKind.Utc),
                Url = $"https://example.com/a{i}", CompanySymbol = "TSLA",
            });
        await repo.StoreNews("TSLA", articles);

        var legacy = await repo.GetNewsAsOf("TSLA", new DateOnly(2020, 3, 1));
        Assert.Equal(58, legacy.Count);

        var filtered = await repo.GetNewsAsOf("TSLA", new DateOnly(2020, 3, 1), NewsSources.Gdelt);
        Assert.Equal(3, filtered.Count);
        Assert.All(filtered, n => Assert.Contains("GDELT", n.Source));
    }

    [Fact]
    public async Task StoreNews_PersistsSentimentScores()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StoreNews("TSLA", new List<NewsArticle>
        {
            new() { Id = "s1", Title = "Scored", Source = "MarketAux", PublishedAt = new DateTime(2020, 1, 10, 0, 0, 0, DateTimeKind.Utc), Url = "https://example.com/s1", CompanySymbol = "TSLA", SentimentScore = 0.42m },
            new() { Id = "s2", Title = "Unscored", Source = "MarketAux", PublishedAt = new DateTime(2020, 1, 11, 0, 0, 0, DateTimeKind.Utc), Url = "https://example.com/s2", CompanySymbol = "TSLA", SentimentScore = null },
        });

        var rows = await repo.GetNewsAsOf("TSLA", new DateOnly(2020, 1, 15), NewsSources.MarketAux);
        Assert.Equal(2, rows.Count);
        Assert.Equal(0.42m, rows.First(n => n.Id == "s1").SentimentScore);
        Assert.Null(rows.First(n => n.Id == "s2").SentimentScore);
    }

    [Fact]
    public async Task StoreNews_SkipsGloballyDuplicateIds()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        // Same URL fetched under two symbols: global content identity wins,
        // first fetch keeps ownership — and the batch must NOT explode.
        await repo.StoreNews("MSFT", new List<NewsArticle>
        {
            new() { Id = "shared", Title = "Shared", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 10), Url = "https://example.com/shared", CompanySymbol = "MSFT" },
        });
        await repo.StoreNews("AMZN", new List<NewsArticle>
        {
            new() { Id = "shared", Title = "Shared", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 10), Url = "https://example.com/shared", CompanySymbol = "AMZN" },
            new() { Id = "fresh", Title = "Fresh", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 11), Url = "https://example.com/fresh", CompanySymbol = "AMZN" },
        });

        Assert.Equal(2, await db.NewsArticles.CountAsync());
        var amzn = await repo.GetNewsAsOf("AMZN", new DateOnly(2020, 1, 15), NewsSources.Gdelt);
        Assert.Equal("fresh", Assert.Single(amzn).Id);
    }

    [Fact]
    public async Task GetNewsAsOf_ReadWindow_HoldsBusyWeeks()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        // 70 same-day rows: the old top-50 read amputated older days for every
        // consumer. The read window must hold them all.
        var articles = Enumerable.Range(0, 70).Select(i => new NewsArticle
        {
            Id = $"g{i}", Title = $"G {i}", Source = "GDELT Cloud",
            PublishedAt = new DateTime(2020, 1, 10).AddHours(i), Url = $"https://example.com/g{i}", CompanySymbol = "TSLA",
        }).ToList();
        await repo.StoreNews("TSLA", articles);

        var rows = await repo.GetNewsAsOf("TSLA", new DateOnly(2020, 1, 15), NewsSources.Gdelt);
        Assert.Equal(70, rows.Count);
    }

    [Fact]
    public async Task GetPricesAfter_ShouldReturnOnlyFuturePrices()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StorePrices("TSLA", new List<PricePoint>
        {
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 14), Close = 99m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 15), Close = 100m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 16), Close = 101m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 20), Close = 105m }
        });

        var result = await repo.GetPricesAfter("TSLA", new DateOnly(2020, 1, 15));
        Assert.Equal(2, result.Count);
        Assert.All(result, p => Assert.True(p.Date > new DateOnly(2020, 1, 15)));
    }

    [Fact]
    public async Task GetPricesAsOf_ShouldReturnEmptyForUnknownSymbol()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        var result = await repo.GetPricesAsOf("UNKNOWN", new DateOnly(2020, 1, 15));
        Assert.Empty(result);
    }

    [Fact]
    public async Task GetFilingsAsOf_ShouldReturnEmptyForUnknownSymbol()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        var result = await repo.GetFilingsAsOf("UNKNOWN", new DateOnly(2020, 1, 15));
        Assert.Empty(result);
    }

    [Fact]
    public async Task GetPriceRange_ShouldReturnCorrectRange()
    {
        using var db = CreateDb();
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StorePrices("TSLA", new List<PricePoint>
        {
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 10), Close = 95m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 15), Close = 100m },
            new() { CompanySymbol = "TSLA", Date = new DateOnly(2020, 1, 20), Close = 105m }
        });

        var result = await repo.GetPriceRange("TSLA", new DateOnly(2020, 1, 12), new DateOnly(2020, 1, 18));
        Assert.Single(result);
        Assert.Equal(100m, result[0].Close);
    }

    // Simulates a unique-key collision on one row (the race SaveChanges can
    // still hit after the existence check) without needing SQL Server. Like
    // EF Core on SQL Server, it reports the whole failed batch in Entries
    // (dotnet/efcore#33098), not just the offending row.
    private sealed class CollidingDbContext : StockTimeMachineDbContext
    {
        public CollidingDbContext(DbContextOptions<StockTimeMachineDbContext> options)
            : base(options) { }

        public override Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            var batch = ChangeTracker.Entries<NewsArticle>()
                .Where(e => e.State == EntityState.Added)
                .ToList();
            // The conflicting row keeps colliding until the caller detaches
            // it, exactly like a real unique-key violation.
            if (batch.Any(e => e.Entity.Id == "dup"))
                throw new DbUpdateException(
                    "duplicate key", new InvalidOperationException("duplicate key"),
                    batch.Cast<EntityEntry>().ToList());
            return base.SaveChangesAsync(ct);
        }
    }

    [Fact]
    public async Task StoreNews_BatchCollision_StillStoresValidRows()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        using var db = new CollidingDbContext(options);
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);

        await repo.StoreNews("TSLA", new[]
        {
            new NewsArticle { Id = "dup", Title = "Duplicate", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 10), Url = "https://example.com/dup" },
            new NewsArticle { Id = "valid-1", Title = "Valid one", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 11), Url = "https://example.com/valid-1" },
            new NewsArticle { Id = "valid-2", Title = "Valid two", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 12), Url = "https://example.com/valid-2" },
        });

        // A batch-wide Entries list is not proof that every listed row is the
        // duplicate: the valid rows must still be persisted.
        Assert.True(await db.NewsArticles.AsNoTracking().AnyAsync(n => n.Id == "valid-1"));
        Assert.True(await db.NewsArticles.AsNoTracking().AnyAsync(n => n.Id == "valid-2"));
        Assert.False(await db.NewsArticles.AsNoTracking().AnyAsync(n => n.Id == "dup"));
    }

    [Fact]
    public async Task StoreNews_DuplicateCollision_KeepsUnrelatedTrackedChanges()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        using var db = new CollidingDbContext(options);
        var repo = new HistoricalDataRepository(db, NullLogger<HistoricalDataRepository>.Instance);
        var pendingFiling = new SecFiling
        {
            AccessionNumber = "keep-me",
            CompanySymbol = "TSLA",
            FormType = "10-K",
            FiledAt = new DateTime(2020, 1, 9, 0, 0, 0, DateTimeKind.Utc),
            Url = "https://example.com/keep-me",
        };
        db.SecFilings.Add(pendingFiling);

        await repo.StoreNews("TSLA", new[]
        {
            new NewsArticle { Id = "dup", Title = "Duplicate", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 10), Url = "https://example.com/dup" },
            new NewsArticle { Id = "fresh", Title = "Fresh", Source = "GDELT Cloud", PublishedAt = new DateTime(2020, 1, 11), Url = "https://example.com/fresh" },
        });

        // The duplicate fallback must detach only the conflicting row: an
        // unrelated pending change in the same context may not be discarded.
        Assert.NotEqual(EntityState.Detached, db.Entry(pendingFiling).State);
        Assert.True(await db.SecFilings.AsNoTracking().AnyAsync(f => f.AccessionNumber == "keep-me"));
        Assert.True(await db.NewsArticles.AsNoTracking().AnyAsync(n => n.Id == "fresh"));
        Assert.False(await db.NewsArticles.AsNoTracking().AnyAsync(n => n.Id == "dup"));
    }
}
