using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// ARCH-002: the read-through embedding cache is its own unit. These tests pin
// cache-hit reuse, miss embed+store, corrupt rows and cache read failures.
public class EmbeddingCacheTests
{
    private static NewsArticle Article(string id) =>
        new() { Id = id, Title = $"title {id}", Description = $"desc {id}" };

    private static Mock<IGeminiClient> Gemini(string model, params float[][] fresh)
    {
        var gemini = new Mock<IGeminiClient>();
        gemini.SetupGet(g => g.EmbeddingModel).Returns(model);
        gemini.Setup(g => g.EmbedAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<float[]>)fresh);
        return gemini;
    }

    private static ArticleEmbedding Row(string id, string model, float[] vector) => new()
    {
        ArticleId = id,
        Model = model,
        VectorJson = JsonSerializer.Serialize(vector),
    };

    [Fact]
    public async Task CachedVector_IsReused_WithoutEmbeddingOrStoring()
    {
        var cache = new Mock<IAiCacheRepository>();
        cache.Setup(c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), "m", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, ArticleEmbedding>(StringComparer.Ordinal)
            {
                ["a1"] = Row("a1", "m", new[] { 1f, 2f }),
            });
        var gemini = Gemini("m");
        var sut = new EmbeddingCache(cache.Object, gemini.Object, NullLogger<EmbeddingCache>.Instance);

        var vectors = await sut.GetOrEmbedAsync(new[] { Article("a1") }, null, default);

        Assert.Equal(new[] { 1f, 2f }, vectors[0]);
        gemini.Verify(g => g.EmbedAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        cache.Verify(c => c.StoreEmbeddings(It.IsAny<IEnumerable<ArticleEmbedding>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MissingVector_IsEmbeddedAndStored()
    {
        var cache = new Mock<IAiCacheRepository>();
        cache.Setup(c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), "m", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, ArticleEmbedding>(StringComparer.Ordinal));
        var gemini = Gemini("m", new[] { 3f, 4f });
        var sut = new EmbeddingCache(cache.Object, gemini.Object, NullLogger<EmbeddingCache>.Instance);

        var vectors = await sut.GetOrEmbedAsync(new[] { Article("a1") }, null, default);

        Assert.Equal(new[] { 3f, 4f }, vectors[0]);
        cache.Verify(c => c.StoreEmbeddings(
            It.Is<IEnumerable<ArticleEmbedding>>(rows => rows.Single().ArticleId == "a1" && rows.Single().Model == "m"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CorruptCachedJson_IsTreatedAsMiss()
    {
        var cache = new Mock<IAiCacheRepository>();
        cache.Setup(c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), "m", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, ArticleEmbedding>(StringComparer.Ordinal)
            {
                ["a1"] = new() { ArticleId = "a1", Model = "m", VectorJson = "{not json" },
            });
        var gemini = Gemini("m", new[] { 5f, 6f });
        var sut = new EmbeddingCache(cache.Object, gemini.Object, NullLogger<EmbeddingCache>.Instance);

        var vectors = await sut.GetOrEmbedAsync(new[] { Article("a1") }, null, default);

        Assert.Equal(new[] { 5f, 6f }, vectors[0]);
        gemini.Verify(g => g.EmbedAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CacheReadFailure_FallsBackToEmbedding()
    {
        var cache = new Mock<IAiCacheRepository>();
        cache.Setup(c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), "m", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        var gemini = Gemini("m", new[] { 7f, 8f });
        var sut = new EmbeddingCache(cache.Object, gemini.Object, NullLogger<EmbeddingCache>.Instance);

        var vectors = await sut.GetOrEmbedAsync(new[] { Article("a1") }, null, default);

        Assert.Equal(new[] { 7f, 8f }, vectors[0]);
        gemini.Verify(g => g.EmbedAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
