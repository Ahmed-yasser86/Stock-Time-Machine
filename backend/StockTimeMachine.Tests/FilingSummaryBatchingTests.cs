using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// N+1 guard for stored filing summaries: the indexer must read a whole filing
// list in one key-set call, not one lookup per filing.
public class FilingSummaryBatchingTests
{
    private sealed class CountingFilingRepository : IFilingRepository
    {
        private readonly Dictionary<string, FilingSummaryRecord> _rows;

        public CountingFilingRepository(Dictionary<string, FilingSummaryRecord> rows) => _rows = rows;

        public int SingleReads { get; private set; }
        public int BatchReads { get; private set; }

        public Task StoreFilings(string companySymbol, IEnumerable<SecFiling> filings, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<SecFiling>> GetFilingsAsOf(string companySymbol, DateOnly asOfDate, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SecFiling>>(Array.Empty<SecFiling>());

        public Task<IReadOnlyList<SecFiling>> GetFilingsAfter(string companySymbol, DateOnly fromDate, int days = 30, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SecFiling>>(Array.Empty<SecFiling>());

        public Task<FilingSummaryRecord?> GetFilingSummary(string accessionNumber, CancellationToken ct = default)
        {
            SingleReads++;
            return Task.FromResult(_rows.TryGetValue(accessionNumber, out var row) ? row : null);
        }

        public Task<IReadOnlyDictionary<string, FilingSummaryRecord>> GetFilingSummaries(
            IEnumerable<string> accessionNumbers, CancellationToken ct = default)
        {
            BatchReads++;
            IReadOnlyDictionary<string, FilingSummaryRecord> map = accessionNumbers
                .Where(_rows.ContainsKey)
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(a => a, a => _rows[a], StringComparer.Ordinal);
            return Task.FromResult(map);
        }

        public Task StoreFilingSummary(FilingSummaryRecord row, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    [Fact]
    public async Task Indexer_ReadsStoredSummariesInOneBatch()
    {
        var filings = new CountingFilingRepository(new Dictionary<string, FilingSummaryRecord>
        {
            ["acc-1"] = new() { AccessionNumber = "acc-1", StructuredJson = "{}" },
            ["acc-2"] = new() { AccessionNumber = "acc-2", StructuredJson = "{}" },
            ["acc-3"] = new() { AccessionNumber = "acc-3", StructuredJson = "{}" },
        });
        var aiCache = new Mock<IAiCacheRepository>();
        aiCache.Setup(c => c.GetEmbeddings(It.IsAny<IEnumerable<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, ArticleEmbedding>(StringComparer.Ordinal));
        var vectors = new Mock<IVectorStore>();
        vectors.Setup(v => v.IsAvailableAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var gemini = new Mock<IGeminiClient>();
        gemini.SetupGet(g => g.IsEnabled).Returns(true);
        gemini.SetupGet(g => g.EmbeddingModel).Returns("model-1");
        var hypeFilings = new Mock<IHypeFilingService>();
        var indexer = new HypeCaseIndexer(aiCache.Object, filings, vectors.Object,
            gemini.Object, hypeFilings.Object, NullLogger<HypeCaseIndexer>.Instance);
        var detail = new HypeCaseDetail
        {
            CompanySymbol = "TSLA",
            PeakDate = new DateOnly(2026, 6, 15),
            Evidence = new HypeCaseEvidence
            {
                Filings = new List<HypeCaseFiling>
                {
                    new() { AccessionNumber = "acc-1", FormType = "8-K" },
                    new() { AccessionNumber = "acc-2", FormType = "10-Q" },
                    new() { AccessionNumber = "acc-3", FormType = "10-K" },
                },
            },
        };

        await indexer.IndexCaseAsync(detail);

        Assert.Equal(0, filings.SingleReads);
        Assert.Equal(1, filings.BatchReads);
    }
}
