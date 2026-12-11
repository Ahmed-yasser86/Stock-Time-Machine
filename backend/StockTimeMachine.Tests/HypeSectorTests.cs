using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using StockTimeMachine;
using StockTimeMachine.Web.Controllers;
using StockTimeMachine.Web.Models.Dto;

namespace StockTimeMachine.Tests;

// Issue 10: sector sweep — shared cutoff, per-symbol independence,
// failure isolation, symbol cap. Controller-level with mocked pipeline.
public class HypeSectorTests
{
    private static readonly DateOnly Date = new(2026, 6, 15);

    private static MovesWindow Window(string symbol, DateOnly peak, string sentiment = SentimentDivergence.Unknown) => new()
    {
        CompanySymbol = symbol,
        DecisionDate = Date,
        NewsSource = NewsSources.Gdelt,
        Summary = new WindowSummary { TradingDays = 100, SufficientHistory = true },
        KeyMoves = new List<KeyMove> { new() { Date = peak, SentimentDirection = sentiment } },
        Regimes = new Dictionary<string, string>(),
        EvidenceByDate = new Dictionary<string, MoveEvidence>
        {
            [peak.ToString("yyyy-MM-dd")] = new MoveEvidence(),
        },
    };

    private static NarrativeTopicsResult Topics(string symbol) => new()
    {
        CompanySymbol = symbol,
        AsOfDate = Date,
        NewsSource = NewsSources.Gdelt,
        Topics = new List<TopicCluster>(),
    };

    private static IServiceScopeFactory Scopes(
        IMoveDetectionService moves, INarrativeService narratives, IHypeCaseStore cases,
        IHypeResemblanceService? resemblance = null,
        Func<IHypeCaseStore>? casesPerScope = null)
    {
        // The sector sweep resolves one signals pipeline per symbol from its
        // own scope; the mocks stand in for the scoped collaborators.
        var services = new ServiceCollection();
        services.AddSingleton(moves);
        services.AddSingleton(narratives);
        if (casesPerScope is null)
            services.AddSingleton(cases);
        else
            services.AddScoped(_ => casesPerScope());
        services.AddSingleton(resemblance ?? Mock.Of<IHypeResemblanceService>());
        services.AddSingleton(EmptyAftermath());
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static IAftermathService EmptyAftermath()
    {
        var mock = new Mock<IAftermathService>();
        mock.Setup(a => a.AnalyzeAsync(It.IsAny<AftermathRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AftermathAnalyzer.Analyze(Array.Empty<AftermathCaseData>()));
        return mock.Object;
    }

    private static HypeController Sut(
        Mock<IMoveDetectionService>? moves = null,
        Mock<INarrativeService>? narratives = null,
        Mock<IHypeCaseStore>? cases = null,
        IHypeResemblanceService? resemblance = null,
        Func<IHypeCaseStore>? casesPerScope = null)
    {
        moves ??= new Mock<IMoveDetectionService>();
        narratives ??= new Mock<INarrativeService>();
        cases ??= new Mock<IHypeCaseStore>();
        cases.Setup(c => c.ListAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HypeCase>());
        return new HypeController(
            moves.Object,
            narratives.Object,
            cases.Object,
            resemblance ?? Mock.Of<IHypeResemblanceService>(),
            Mock.Of<IHypeBriefService>(),
            Mock.Of<IInvestigationJobStore>(),
            Mock.Of<ICompanyDirectory>(),
            Mock.Of<INewsProviderFactory>(),
            Scopes(moves.Object, narratives.Object, cases.Object, resemblance, casesPerScope),
            EmptyAftermath(),
            NullLogger<HypeController>.Instance);
    }

    [Fact]
    public async Task Sector_ReturnsOneRowPerSymbol_UnderSharedCutoff()
    {
        var moves = new Mock<IMoveDetectionService>();
        moves.Setup(m => m.GetMoves(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>(), It.IsAny<int?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __, int? ___) =>
                Window(s, new DateOnly(2026, 6, 5)));
        var narratives = new Mock<INarrativeService>();
        narratives.Setup(n => n.GetTopics(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __) =>
                Topics(s));
        var sut = Sut(moves, narratives);

        var result = await sut.Sector("NVDA, msft", "2026-06-15", "gdelt", CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<HypeSectorResponse>(ok.Value);

        // One shared cutoff across rows; symbols normalized + deduped.
        Assert.Equal(Date, response.AsOfDate);
        Assert.Equal(NewsSources.Gdelt, response.NewsSource);
        Assert.Equal(2, response.Rows.Count);
        Assert.Equal("NVDA", response.Rows[0].Symbol);
        Assert.Equal("MSFT", response.Rows[1].Symbol);
        Assert.All(response.Rows, r =>
        {
            Assert.Null(r.Error);
            var peak = Assert.Single(r.Peaks);
            Assert.Equal(new DateOnly(2026, 6, 5), peak.PeakDate);
        });
    }

    [Fact]
    public async Task Sector_FailingSymbol_BecomesErrorRow_OthersUnaffected()
    {
        var moves = new Mock<IMoveDetectionService>();
        moves.Setup(m => m.GetMoves("BAD", It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>(), It.IsAny<int?>()))
            .ThrowsAsync(new InvalidOperationException("provider down"));
        moves.Setup(m => m.GetMoves("NVDA", It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>(), It.IsAny<int?>()))
            .ReturnsAsync(Window("NVDA", new DateOnly(2026, 6, 5)));
        var narratives = new Mock<INarrativeService>();
        narratives.Setup(n => n.GetTopics(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __) =>
                Topics(s));
        var sut = Sut(moves, narratives);

        var result = await sut.Sector("NVDA,BAD", "2026-06-15", "gdelt", CancellationToken.None);
        var response = Assert.IsType<HypeSectorResponse>(
            Assert.IsType<OkObjectResult>(result.Result).Value);

        Assert.Equal(2, response.Rows.Count);
        Assert.Null(response.Rows[0].Error);
        Assert.NotNull(response.Rows[1].Error);
        Assert.Empty(response.Rows[1].Peaks);
    }

    [Fact]
    public async Task Sector_UnknownSymbolRow_CarriesReason_NotSilentEmpty()
    {
        // MST bug: an unresolvable symbol returned a bare "0 peaks" row.
        // Empty rows must state why no investigation ran.
        var moves = new Mock<IMoveDetectionService>();
        moves.Setup(m => m.GetMoves(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>(), It.IsAny<int?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __, int? ___) =>
                new MovesWindow
                {
                    CompanySymbol = s,
                    DecisionDate = d,
                    NewsSource = NewsSources.Gdelt,
                    KeyMoves = new List<KeyMove>(),
                    Regimes = new Dictionary<string, string>(),
                    EvidenceByDate = new Dictionary<string, MoveEvidence>(),
                });
        var narratives = new Mock<INarrativeService>();
        narratives.Setup(n => n.GetTopics(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __) =>
                Topics(s));
        var sut = Sut(moves, narratives);

        var result = await sut.Sector("MST", "2026-06-15", "gdelt", CancellationToken.None);
        var response = Assert.IsType<HypeSectorResponse>(
            Assert.IsType<OkObjectResult>(result.Result).Value);

        var row = Assert.Single(response.Rows);
        Assert.Empty(row.Peaks);
        Assert.Contains("not a known symbol", row.Error);
    }

    [Fact]
    public async Task Sector_KnownSymbolEmptyWindow_ExplainsThinHistory()
    {
        var moves = new Mock<IMoveDetectionService>();
        moves.Setup(m => m.GetMoves(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>(), It.IsAny<int?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __, int? ___) =>
                new MovesWindow
                {
                    CompanySymbol = s,
                    DecisionDate = d,
                    NewsSource = NewsSources.Gdelt,
                    KeyMoves = new List<KeyMove>(),
                    Regimes = new Dictionary<string, string>(),
                    EvidenceByDate = new Dictionary<string, MoveEvidence>(),
                });
        var narratives = new Mock<INarrativeService>();
        narratives.Setup(n => n.GetTopics(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>()))
            .ReturnsAsync((string s, DateOnly d, string? n, CancellationToken _, IProgress<SnapshotProgress>? __) =>
                Topics(s));
        var directory = new Mock<ICompanyDirectory>();
        CompanyInfo? info = new CompanyInfo("NVDA", "NVIDIA Corp", "0001045810", "NASDAQ", "Technology", "Semiconductors");
        directory.Setup(d => d.TryGet(It.IsAny<string>(), out info)).Returns(true);
        var cases = new Mock<IHypeCaseStore>();
        cases.Setup(c => c.ListAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HypeCase>());
        var sut = new HypeController(
            moves.Object, narratives.Object, cases.Object,
            Mock.Of<IHypeResemblanceService>(), Mock.Of<IHypeBriefService>(),
            Mock.Of<IInvestigationJobStore>(),
            directory.Object, Mock.Of<INewsProviderFactory>(),
            Scopes(moves.Object, narratives.Object, cases.Object),
            EmptyAftermath(),
            NullLogger<HypeController>.Instance);

        var result = await sut.Sector("NVDA", "2026-06-15", "gdelt", CancellationToken.None);
        var response = Assert.IsType<HypeSectorResponse>(
            Assert.IsType<OkObjectResult>(result.Result).Value);

        var row = Assert.Single(response.Rows);
        Assert.Empty(row.Peaks);
        Assert.Contains("no key moves", row.Error);
    }

    [Fact]
    public async Task Sector_EvaluatesSymbolsConcurrently_OnIndexedPath_WithPerSymbolStores()
    {
        var started = 0;
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var moves = new Mock<IMoveDetectionService>();
        moves.Setup(m => m.GetMoves(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>(), It.IsAny<int?>()))
            .Returns((string s, DateOnly _, string? __, CancellationToken ct, IProgress<SnapshotProgress>? ___, int? ____) =>
                WaitForBothAsync(s, ct));

        async Task<MovesWindow> WaitForBothAsync(string symbol, CancellationToken ct)
        {
            if (Interlocked.Increment(ref started) == 2)
                bothStarted.TrySetResult();
            // Sequential execution leaves the first symbol waiting here; the
            // bounded wait turns that into a fast failure, not a hung test.
            await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);
            // One signal fires (sentiment-split) so the indexed supporter path runs.
            return Window(symbol, new DateOnly(2026, 6, 5), SentimentDivergence.Disagree);
        }

        var narratives = new Mock<INarrativeService>();
        narratives.Setup(n => n.GetTopics(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IProgress<SnapshotProgress>?>()))
            .ReturnsAsync((string s, DateOnly _, string? __, CancellationToken ___, IProgress<SnapshotProgress>? ____) =>
                Topics(s));

        var perScopeIndexReads = 0;
        IHypeCaseStore NewScopeStore()
        {
            var store = new Mock<IHypeCaseStore>();
            store.Setup(c => c.SignalsIndexIsCurrentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            store.Setup(c => c.ListBySignalAsync(It.IsAny<string>(), It.IsAny<DateOnly>(),
                    It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() => Interlocked.Increment(ref perScopeIndexReads))
                .ReturnsAsync(new List<HypeCase>());
            store.Setup(c => c.ListForMiningAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<HypeCase>());
            store.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((HypeCase?)null);
            return store.Object;
        }

        // The controller's own request-scoped store is off-limits on the
        // concurrent path: touching it from several symbols at once is the bug.
        var sharedCases = new Mock<IHypeCaseStore>();
        sharedCases.Setup(c => c.SignalsIndexIsCurrentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        sharedCases.Setup(c => c.ListBySignalAsync(It.IsAny<string>(), It.IsAny<DateOnly>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("request-scoped store used on the concurrent path"));
        var resemblance = new Mock<IHypeResemblanceService>();
        resemblance.Setup(r => r.FindResemblingAsync(It.IsAny<HypeCaseDetail>(), It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<IReadOnlyList<HypeCase>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<HypeCaseResemblance>());
        var sut = Sut(moves, narratives, sharedCases, resemblance.Object, NewScopeStore);

        var result = await sut.Sector("NVDA,MSFT", "2026-06-15", "gdelt", CancellationToken.None);
        var response = Assert.IsType<HypeSectorResponse>(
            Assert.IsType<OkObjectResult>(result.Result).Value);

        Assert.Equal(2, response.Rows.Count);
        Assert.All(response.Rows, r => Assert.Null(r.Error));
        // Each symbol read supporters from its own scope's store.
        Assert.Equal(2, perScopeIndexReads);
        sharedCases.Verify(c => c.ListBySignalAsync(It.IsAny<string>(), It.IsAny<DateOnly>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Sector_RequiresAtLeastOneSymbol(string? symbols)
    {
        var sut = Sut();

        await Assert.ThrowsAsync<InvalidHistoricalDateException>(() =>
            sut.Sector(symbols, "2026-06-15", "gdelt", CancellationToken.None));
    }

    [Fact]
    public async Task Sector_RejectsMoreThanEightSymbols()
    {
        var sut = Sut();

        var ex = await Assert.ThrowsAsync<InvalidHistoricalDateException>(() =>
            sut.Sector("A,B,C,D,E,F,G,H,I", "2026-06-15", "gdelt", CancellationToken.None));
        Assert.Contains("8", ex.Message);
    }

    [Fact]
    public async Task Sector_RejectsBadDate()
    {
        var sut = Sut();

        await Assert.ThrowsAsync<InvalidHistoricalDateException>(() =>
            sut.Sector("NVDA", "not-a-date", "gdelt", CancellationToken.None));
    }
}
