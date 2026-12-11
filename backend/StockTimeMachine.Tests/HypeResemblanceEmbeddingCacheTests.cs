using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// One case fires several signals, and their trigger article sets overlap
// heavily. The scoped resemblance service must read each article's cached
// vector once per request, not once per signal.
public class HypeResemblanceEmbeddingCacheTests
{
    private static readonly DateOnly Peak = new(2026, 5, 20);

    private static HypeCaseDetail Detail() => new()
    {
        CompanySymbol = "TSLA",
        PeakDate = Peak,
        PrePeakThreads = new List<HypeCaseThread>
        {
            new() { ArticleIds = new List<string> { "a1", "a2" } },
        },
    };

    [Fact]
    public async Task FindResemblingAsync_RepeatedOverlappingSignals_LoadsEachArticleOnce()
    {
        var aiCache = new Mock<IAiCacheRepository>();
        aiCache
            .Setup(c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), "m", It.IsAny<CancellationToken>()))
            .ReturnsAsync((IEnumerable<string> ids, string model, CancellationToken _) =>
                (IReadOnlyDictionary<string, ArticleEmbedding>)ids.Distinct().ToDictionary(
                    id => id,
                    id => new ArticleEmbedding { ArticleId = id, Model = model, VectorJson = "[1,0]" }));
        var gemini = new Mock<IGeminiClient>();
        gemini.SetupGet(g => g.IsEnabled).Returns(true);
        gemini.SetupGet(g => g.EmbeddingModel).Returns("m");
        var vectors = new Mock<IVectorStore>();
        vectors.Setup(v => v.IsAvailableAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var sut = new HypeResemblanceService(
            aiCache.Object, Mock.Of<IFilingRepository>(), gemini.Object, vectors.Object,
            NullLogger<HypeResemblanceService>.Instance);
        var detail = Detail();
        var trigger = new[] { "a1", "a2" };

        await sut.FindResemblingAsync(detail, trigger, Array.Empty<HypeCase>());
        await sut.FindResemblingAsync(detail, trigger, Array.Empty<HypeCase>());

        aiCache.Verify(
            c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), "m", It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
