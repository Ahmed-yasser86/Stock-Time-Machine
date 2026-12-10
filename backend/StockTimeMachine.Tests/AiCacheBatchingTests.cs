using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// N+1 guard for the AI-cache port: the investigation hot path must read the
// relevance/sentiment cache for a whole article set in one call and persist
// results in one call, not one round-trip per article.
public class AiCacheBatchingTests
{
    private static StockTimeMachineDbContext NewDb() => new(
        new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static HistoricalDataRepository NewRepo(StockTimeMachineDbContext db) =>
        new(db, NullLogger<HistoricalDataRepository>.Instance);

    private static NewsArticle Doc(string id, string title) => new()
    {
        Id = id, Title = title, Description = "desc " + id, Source = "GDELT",
        PublishedAt = new DateTime(2026, 6, 10), Url = "https://example.com/" + id,
        CompanySymbol = "NFLX",
    };

    [Fact]
    public async Task ClassifyAsync_ReadsRelevanceCacheOnceForAllArticles()
    {
        var db = NewDb();
        var repo = NewRepo(db);
        var cache = new CountingCache(repo);
        var sut = new RelevanceService(repo, cache, new DisabledGeminiStub(),
            new GdeltNewsProvider(new HttpClient(new StubHttpMessageHandler("{\"articles\": []}")),
                NullLogger<GdeltNewsProvider>.Instance, new ConfigurationBuilder().Build()),
            NullLogger<RelevanceService>.Instance);
        var docs = Enumerable.Range(0, 5).Select(i => Doc($"a{i}", $"Netflix earnings news {i}")).ToList();

        var map = await sut.ClassifyAsync("NFLX", new DateOnly(2026, 6, 15),
            "Netflix, Inc.", null, docs);

        Assert.Equal(5, map.Count);
        Assert.Equal(0, cache.SingleRelevanceReads);
        Assert.Equal(1, cache.BatchRelevanceReads);
    }

    [Fact]
    public async Task EnsureScoredAsync_BatchesSentimentCacheReadsAndWrites()
    {
        var db = NewDb();
        var cache = new CountingCache(NewRepo(db));
        const string body = "{\"revision\":\"r1\",\"results\":[" +
            "{\"pos\":0.6,\"neu\":0.2,\"neg\":0.2,\"score\":0.4,\"confidence\":0.9}," +
            "{\"pos\":0.5,\"neu\":0.3,\"neg\":0.2,\"score\":0.3,\"confidence\":0.8}," +
            "{\"pos\":0.4,\"neu\":0.2,\"neg\":0.4,\"score\":0.0,\"confidence\":0.7}]}";
        var sut = new FinBertSentimentAnalyzer(
            new HttpClient(new StubHttpMessageHandler(body)), cache,
            NullLogger<FinBertSentimentAnalyzer>.Instance, new ConfigurationBuilder().Build());
        var docs = new[] { Doc("s1", "one"), Doc("s2", "two"), Doc("s3", "three") };

        var scored = await sut.EnsureScoredAsync(docs, new DateOnly(2026, 6, 15));

        Assert.Equal(3, scored.Count);
        Assert.Equal(0, cache.SingleSentimentReads);
        Assert.Equal(1, cache.BatchSentimentReads);
        Assert.Equal(0, cache.SingleSentimentWrites);
        Assert.Equal(1, cache.BatchSentimentWrites);
    }

    [Fact]
    public async Task Repository_BatchReads_FilterBySymbolAndModel()
    {
        var db = NewDb();
        var repo = NewRepo(db);
        await repo.StoreRelevances(new[]
        {
            Rel("a1", "NFLX"), Rel("a2", "NFLX"), Rel("a3", "TSLA"),
        });
        await repo.StoreEmbeddings(new[]
        {
            Emb("a1", "m1"), Emb("a2", "m1"), Emb("a3", "m2"),
        });

        var relevances = await repo.GetRelevances(new[] { "a1", "a2", "a3", "missing" }, "NFLX");
        var embeddings = await repo.GetEmbeddings(new[] { "a1", "a2", "a3", "missing" }, "m1");

        Assert.Equal(2, relevances.Count);
        Assert.True(relevances.ContainsKey("a1"));
        Assert.True(relevances.ContainsKey("a2"));
        Assert.Equal(2, embeddings.Count);
        Assert.True(embeddings.ContainsKey("a1"));
        Assert.True(embeddings.ContainsKey("a2"));
    }

    [Fact]
    public async Task StoreRelevances_Batch_PreservesUserVerdictAndUpdatesOthers()
    {
        var db = NewDb();
        var repo = NewRepo(db);
        await repo.StoreRelevances(new[]
        {
            new ArticleRelevance
            {
                ArticleId = "u1", Symbol = "NFLX", Model = "user", Relevant = true,
                Category = "FINANCIAL", Confidence = 1.0, Reason = "Approved by reviewer.",
                Decision = RelevanceDecisions.UserApproved, DecisionSource = RelevanceSources.User,
            },
            new ArticleRelevance
            {
                ArticleId = "u2", Symbol = "NFLX", Model = "old", Relevant = null,
                Category = "UNRELATED", Confidence = 0.4, Reason = "Old.",
                Decision = RelevanceDecisions.Uncertain, DecisionSource = RelevanceSources.Rule,
            },
        });

        await repo.StoreRelevances(new[]
        {
            new ArticleRelevance
            {
                ArticleId = "u1", Symbol = "NFLX", Model = "ai", Relevant = false,
                Category = "UNRELATED", Confidence = 0.9, Reason = "AI disagrees.",
                Decision = RelevanceDecisions.Irrelevant, DecisionSource = RelevanceSources.Ai,
            },
            new ArticleRelevance
            {
                ArticleId = "u2", Symbol = "NFLX", Model = "ai", Relevant = true,
                Category = "FINANCIAL", Confidence = 0.8, Reason = "AI upgrade.",
                Decision = RelevanceDecisions.Relevant, DecisionSource = RelevanceSources.Ai,
            },
            new ArticleRelevance
            {
                ArticleId = "u3", Symbol = "NFLX", Model = "ai", Relevant = true,
                Category = "PRODUCT", Confidence = 0.7, Reason = "New.",
                Decision = RelevanceDecisions.Relevant, DecisionSource = RelevanceSources.Ai,
            },
        });

        var user = await repo.GetRelevance("u1", "NFLX");
        var upgraded = await repo.GetRelevance("u2", "NFLX");
        var inserted = await repo.GetRelevance("u3", "NFLX");
        Assert.Equal(RelevanceDecisions.UserApproved, user!.Decision);
        Assert.Equal(RelevanceSources.User, user.DecisionSource);
        Assert.Equal(RelevanceDecisions.Relevant, upgraded!.Decision);
        Assert.Equal("AI upgrade.", upgraded.Reason);
        Assert.Equal(RelevanceDecisions.Relevant, inserted!.Decision);
    }

    [Fact]
    public async Task StoreSentiments_Batch_UpsertsByArticleAndModel()
    {
        var db = NewDb();
        var repo = NewRepo(db);
        await repo.StoreSentiments(new[] { Sent("s1", "m1", 0.1), Sent("s2", "m1", 0.2) });
        await repo.StoreSentiments(new[] { Sent("s1", "m1", 0.9), Sent("s3", "m1", 0.3) });

        var rows = await repo.GetSentiments(new[] { "s1", "s2", "s3" }, "m1");

        Assert.Equal(3, rows.Count);
        Assert.Equal(0.9, rows["s1"].Score);
        Assert.Equal(0.2, rows["s2"].Score);
        Assert.Equal(0.3, rows["s3"].Score);
    }

    private static ArticleRelevance Rel(string id, string symbol) => new()
    {
        ArticleId = id, Symbol = symbol, Model = "rule", Relevant = null,
        Category = "UNRELATED", Confidence = 0.4, Reason = "seed",
        Decision = RelevanceDecisions.Uncertain, DecisionSource = RelevanceSources.Rule,
    };

    private static ArticleEmbedding Emb(string id, string model) => new()
    {
        ArticleId = id, Model = model, VectorJson = "[0.1]", CachedAt = DateTime.UtcNow,
    };

    private static ArticleSentiment Sent(string id, string model, double score) => new()
    {
        ArticleId = id, Model = model, TextHash = "h", Score = score, Confidence = 0.5,
    };

    // Counts per-row vs batch calls without changing behavior.
    private sealed class CountingCache : IAiCacheRepository
    {
        private readonly IAiCacheRepository _inner;
        public CountingCache(IAiCacheRepository inner) => _inner = inner;

        public int SingleRelevanceReads { get; private set; }
        public int BatchRelevanceReads { get; private set; }
        public int SingleSentimentReads { get; private set; }
        public int BatchSentimentReads { get; private set; }
        public int SingleSentimentWrites { get; private set; }
        public int BatchSentimentWrites { get; private set; }

        public Task<ArticleEmbedding?> GetEmbedding(string articleId, string model, CancellationToken ct = default) =>
            _inner.GetEmbedding(articleId, model, ct);
        public Task StoreEmbedding(ArticleEmbedding embedding, CancellationToken ct = default) =>
            _inner.StoreEmbedding(embedding, ct);
        public Task<IReadOnlyDictionary<string, ArticleEmbedding>> GetEmbeddings(
            IEnumerable<string> articleIds, string model, CancellationToken ct = default) =>
            _inner.GetEmbeddings(articleIds, model, ct);
        public Task StoreEmbeddings(IEnumerable<ArticleEmbedding> rows, CancellationToken ct = default) =>
            _inner.StoreEmbeddings(rows, ct);
        public Task<ArticleRelevance?> GetRelevance(string articleId, string symbol, CancellationToken ct = default)
        {
            SingleRelevanceReads++;
            return _inner.GetRelevance(articleId, symbol, ct);
        }
        public Task<IReadOnlyDictionary<string, ArticleRelevance>> GetRelevances(
            IEnumerable<string> articleIds, string symbol, CancellationToken ct = default)
        {
            BatchRelevanceReads++;
            return _inner.GetRelevances(articleIds, symbol, ct);
        }
        public Task StoreRelevances(IEnumerable<ArticleRelevance> rows, CancellationToken ct = default) =>
            _inner.StoreRelevances(rows, ct);
        public Task<IReadOnlyList<ArticleRelevance>> GetUncertain(string symbol, DateOnly asOfDate, CancellationToken ct = default) =>
            _inner.GetUncertain(symbol, asOfDate, ct);
        public Task<bool> SetRelevanceDecision(string articleId, string symbol, string decision, string source, CancellationToken ct = default) =>
            _inner.SetRelevanceDecision(articleId, symbol, decision, source, ct);
        public Task<ArticleSentiment?> GetSentiment(string articleId, string model, CancellationToken ct = default)
        {
            SingleSentimentReads++;
            return _inner.GetSentiment(articleId, model, ct);
        }
        public Task StoreSentiment(ArticleSentiment row, CancellationToken ct = default)
        {
            SingleSentimentWrites++;
            return _inner.StoreSentiment(row, ct);
        }
        public Task<IReadOnlyDictionary<string, ArticleSentiment>> GetSentiments(
            IEnumerable<string> articleIds, string model, CancellationToken ct = default)
        {
            BatchSentimentReads++;
            return _inner.GetSentiments(articleIds, model, ct);
        }
        public Task StoreSentiments(IEnumerable<ArticleSentiment> rows, CancellationToken ct = default)
        {
            BatchSentimentWrites++;
            return _inner.StoreSentiments(rows, ct);
        }
    }
}
