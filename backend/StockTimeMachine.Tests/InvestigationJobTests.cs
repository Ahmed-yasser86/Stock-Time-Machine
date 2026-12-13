using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using StockTimeMachine;
using StockTimeMachine.Web.Hosting;

namespace StockTimeMachine.Tests;

public class InvestigationJobTests
{
    private sealed class MapScopeFactory : IServiceScopeFactory
    {
        private readonly Func<IServiceProvider> _provider;
        public MapScopeFactory(Func<IServiceProvider> provider) => _provider = provider;
        public IServiceScope CreateScope() => new MapScope(_provider());
        private sealed class MapScope : IServiceScope
        {
            public MapScope(IServiceProvider provider) => ServiceProvider = provider;
            public IServiceProvider ServiceProvider { get; }
            public void Dispose() { }
        }
    }

    private sealed class MapProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _services;
        public MapProvider(Dictionary<Type, object> services) => _services = services;
        public object? GetService(Type serviceType) =>
            _services.TryGetValue(serviceType, out var s) ? s : null;
    }

    private sealed class FastMoves : IMoveDetectionService
    {
        public Task<MovesWindow> GetMoves(string symbol, DateOnly asOfDate, string? newsSource = null, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null, int? topMoves = null)
        {
            progress?.Report(new SnapshotProgress("detecting", "complete", "1 move", 1));
            return Task.FromResult(new MovesWindow
            {
                CompanySymbol = symbol,
                DecisionDate = asOfDate,
                NewsSource = newsSource ?? NewsSources.Gdelt,
                Summary = new WindowSummary { TradingDays = 100, SufficientHistory = true },
                KeyMoves = new List<KeyMove>
                {
                    new() { Date = asOfDate.AddDays(-1), Close = 100m, DailyReturnPct = 1m },
                },
            });
        }
    }

    private sealed class FastNarratives : INarrativeService
    {
        public Task<NarrativeTopicsResult> GetTopics(string symbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null)
        {
            progress?.Report(new SnapshotProgress("clustering", "complete", "1 thread", 1));
            return Task.FromResult(new NarrativeTopicsResult
            {
                CompanySymbol = symbol,
                AsOfDate = asOfDate,
                NewsSource = newsSource ?? NewsSources.Gdelt,
                ArticlesConsidered = 1,
                ClusteringMethod = "tf-idf-fallback",
                Topics = new List<TopicCluster>
                {
                    new() { LabelTerms = new List<string> { "alpha" }, ArticleIds = new List<string> { "a1" }, RepresentativeTitle = "T" },
                },
            });
        }

        public Task<ClusterBrief?> BriefSharedThread(IReadOnlyList<string> symbols, DateOnly asOfDate, string? newsSource, IReadOnlyList<string> terms, CancellationToken ct = default) =>
            Task.FromResult<ClusterBrief?>(null);

        public Task<CrossThreadResult> CrossThreadSimilarity(IReadOnlyList<string> symbols, DateOnly asOfDate, string? newsSource, CancellationToken ct = default) =>
            Task.FromResult(new CrossThreadResult());

        public Task<IReadOnlyList<NewsCandidate>> GetCandidates(string symbol, DateOnly asOfDate, string? newsSource, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<NewsCandidate>>(Array.Empty<NewsCandidate>());

        public Task<IReadOnlyList<NewsCandidate>> GetThreadArticles(
            string symbol, DateOnly asOfDate, string? newsSource,
            IReadOnlyList<string> articleIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<NewsCandidate>>(Array.Empty<NewsCandidate>());
    }

    private sealed class Harness
    {
        // One shared InMemory store per harness, but a FRESH context per
        // store — mirroring production, where each DI scope gets its own
        // DbContext. The previous shape shared a single context between the
        // polling loop below and the background runner, tripping EF's
        // concurrency detector whenever the two overlapped (CI flake:
        // "A second operation was started on this context instance...").
        private readonly string _dbName = Guid.NewGuid().ToString();
        private StockTimeMachineDbContext NewScopedDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(_dbName).Options);
        public InvestigationJobRunner Runner { get; }
        public InvestigationJobStore Store =>
            new(new DelegateDbContextFactory<StockTimeMachineDbContext>(NewScopedDb),
                NullLogger<InvestigationJobStore>.Instance);

        public Harness(IMoveDetectionService moves, INarrativeService narratives, double timeoutMinutes = 60, int maxConcurrent = 2)
        {
            var options = Microsoft.Extensions.Options.Options.Create(
                new JobsOptions { TimeoutMinutes = timeoutMinutes, MaxConcurrent = maxConcurrent });
            var factory = new MapScopeFactory(() => new MapProvider(new Dictionary<Type, object>
            {
                [typeof(IInvestigationJobStore)] = new InvestigationJobStore(
                    new DelegateDbContextFactory<StockTimeMachineDbContext>(NewScopedDb),
                    NullLogger<InvestigationJobStore>.Instance),
                [typeof(IMoveDetectionService)] = moves,
                [typeof(INarrativeService)] = narratives,
            }));
            Runner = new InvestigationJobRunner(factory, options, NullLogger<InvestigationJobRunner>.Instance);
        }

        public async Task<InvestigationJob?> WaitForTerminal(string id, int tries = 100)
        {
            InvestigationJob? job = null;
            for (int i = 0; i < tries && (job is null || !JobStatuses.IsTerminal(job.Status)); i++)
            {
                await Task.Delay(100);
                job = await Store.GetAsync(id);
            }
            return job;
        }

        // The running slot is released by the task continuation, which may run
        // after the terminal status is persisted: wait for it, never race it.
        public async Task WaitForRunningCountAsync(int expected, int tries = 200)
        {
            for (var i = 0; i < tries && Runner.RunningCount != expected; i++)
                await Task.Delay(25);
        }
    }

    // A job created long ago but started recently must not be reaped: the
    // deadline is execution time, not row age.
    [Fact]
    public async Task ReapStale_UsesStartTimeNotCreationTime()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var db = new StockTimeMachineDbContext(options);
        db.InvestigationJobs.Add(new InvestigationJob
        {
            Id = "job-1",
            CompanySymbol = "TSLA",
            Status = JobStatuses.Running,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-2),
            StartedAtUtc = DateTime.UtcNow.AddMinutes(-1),
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var store = new InvestigationJobStore(
            new DelegateDbContextFactory<StockTimeMachineDbContext>(
                () => new StockTimeMachineDbContext(options)),
            NullLogger<InvestigationJobStore>.Instance);

        await store.ReapStaleAsync(TimeSpan.FromMinutes(30));

        var job = await store.GetAsync("job-1");
        Assert.Equal(JobStatuses.Running, job!.Status);
    }

    // Production shape: the SSE request keeps ONE DbContext for its whole
    // polling loop, while the runner completes the job in another scope. A
    // tracked entity is not refreshed by later queries, so the loop must not
    // observe a stale status.
    [Fact]
    public async Task GetAsync_SeesCompletionWrittenByAnotherScope()
    {
        var dbName = Guid.NewGuid().ToString();
        StockTimeMachineDbContext NewDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(dbName).Options);
        var pollingStore = new InvestigationJobStore(
            new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
            NullLogger<InvestigationJobStore>.Instance);
        using var runnerDb = NewDb();
        var runnerStore = new InvestigationJobStore(
            new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
            NullLogger<InvestigationJobStore>.Instance);

        runnerDb.InvestigationJobs.Add(new InvestigationJob
        {
            Id = "job-1",
            CompanySymbol = "TSLA",
            Status = JobStatuses.Running,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await runnerDb.SaveChangesAsync();

        var first = await pollingStore.GetAsync("job-1");
        Assert.Equal(JobStatuses.Running, first!.Status);

        Assert.True(await runnerStore.CompleteAsync("job-1", "{}", "{}"));

        var second = await pollingStore.GetAsync("job-1");
        Assert.Equal(JobStatuses.Complete, second!.Status);
    }

    // The backfill enumerates jobs in bounded pages without the
    // stage graph, in a stable order the caller can advance through.
    [Fact]
    public async Task ListForBackfillAsync_PagesInKeyOrderWithoutStages()
    {
        var dbName = Guid.NewGuid().ToString();
        StockTimeMachineDbContext NewDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(dbName).Options);
        using (var seed = NewDb())
        {
            for (int i = 0; i < 5; i++)
                seed.InvestigationJobs.Add(new InvestigationJob
                {
                    Id = $"job-{i}",
                    CompanySymbol = "TSLA",
                    Status = JobStatuses.Complete,
                    MovesJson = $"{{\"i\":{i}}}",
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow,
                    Stages = { new JobStage { Stage = "detecting", State = "complete" } },
                });
            await seed.SaveChangesAsync();
        }
        var store = new InvestigationJobStore(
            new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
            NullLogger<InvestigationJobStore>.Instance);

        var first = await store.ListForBackfillAsync(0, 2);
        var second = await store.ListForBackfillAsync(2, 2);
        var last = await store.ListForBackfillAsync(4, 2);

        Assert.Equal(new[] { "job-0", "job-1" }, first.Select(j => j.Id));
        Assert.Equal(new[] { "job-2", "job-3" }, second.Select(j => j.Id));
        Assert.Equal(new[] { "job-4" }, last.Select(j => j.Id));
        Assert.All(first.Concat(second).Concat(last), j => Assert.Empty(j.Stages));
    }

    [Fact]
    public async Task Runner_CompletesAndPersistsPayloads()
    {
        var h = new Harness(new FastMoves(), new FastNarratives());

        var id = await h.Runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt);
        var job = await h.WaitForTerminal(id);

        Assert.NotNull(job);
        Assert.Equal(JobStatuses.Complete, job!.Status);
        Assert.Contains("TSLA", job.MovesJson);
        Assert.NotEmpty(job.Stages);
        await h.WaitForRunningCountAsync(0);
        Assert.Equal(0, h.Runner.RunningCount);
    }

    private sealed class HangingMoves : IMoveDetectionService
    {
        public bool ObservedCancellation { get; private set; }
        public async Task<MovesWindow> GetMoves(string symbol, DateOnly asOfDate, string? newsSource = null, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null, int? topMoves = null)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException("should have been cancelled");
            }
            catch (OperationCanceledException)
            {
                ObservedCancellation = true;
                throw;
            }
        }
    }

    private sealed class ThrowingMoves : IMoveDetectionService
    {
    public Task<MovesWindow> GetMoves(string symbol, DateOnly asOfDate, string? newsSource = null, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null, int? topMoves = null) =>
        throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task Runner_Timeout_TerminatesPipeline()
    {
        var moves = new HangingMoves();
        var h = new Harness(moves, new FastNarratives(), timeoutMinutes: 0.005); // ~0.3s

        var id = await h.Runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt);
        Assert.Equal(1, h.Runner.RunningCount);
        var job = await h.WaitForTerminal(id);

        Assert.NotNull(job);
        Assert.Equal(JobStatuses.Timeout, job!.Status);
        Assert.True(moves.ObservedCancellation, "pipeline task must actually observe cancellation");
        // The slot is released by the task continuation, which may run after the
        // terminal status row is persisted: wait for the post-condition instead of
        // racing it (the assertion itself is unchanged).
        await h.WaitForRunningCountAsync(0);
        Assert.Equal(0, h.Runner.RunningCount);
    }

    [Fact]
    public async Task Runner_Failure_PersistsError()
    {
        var h = new Harness(new ThrowingMoves(), new FastNarratives());

        var id = await h.Runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt);
        var job = await h.WaitForTerminal(id);

        Assert.NotNull(job);
        Assert.Equal(JobStatuses.Failed, job!.Status);
        Assert.Contains("boom", job.Error);
        await h.WaitForRunningCountAsync(0);
        Assert.Equal(0, h.Runner.RunningCount);
    }

    [Fact]
    public async Task Store_TerminalTransitions_AreCompareAndSwap()
    {
        var h = new Harness(new FastMoves(), new FastNarratives());
        var created = await h.Store.CreateAsync(new InvestigationJob
        {
            CompanySymbol = "TSLA",
            DecisionDate = new DateOnly(2020, 2, 20),
            NewsSource = NewsSources.Gdelt,
            Status = JobStatuses.Running,
        });

        Assert.True(await h.Store.CompleteAsync(created.Id, "{}", "{}"));
        Assert.False(await h.Store.CompleteAsync(created.Id, "{}", "{}"));
        Assert.False(await h.Store.FailAsync(created.Id, JobStatuses.Failed, "late"));
        var job = await h.Store.GetAsync(created.Id);
        Assert.Equal(JobStatuses.Complete, job!.Status);
    }

    [Fact]
    public async Task Store_ReapsStaleRunningJobs()
    {
        var h = new Harness(new FastMoves(), new FastNarratives());
        var created = await h.Store.CreateAsync(new InvestigationJob
        {
            CompanySymbol = "TSLA",
            DecisionDate = new DateOnly(2020, 2, 20),
            NewsSource = NewsSources.Gdelt,
            Status = JobStatuses.Running,
            CreatedAtUtc = DateTime.UtcNow - TimeSpan.FromHours(2),
            // The deadline is measured from execution start.
            StartedAtUtc = DateTime.UtcNow - TimeSpan.FromHours(2),
        });

        await h.Store.ReapStaleAsync(TimeSpan.FromMinutes(60));

        var job = await h.Store.GetAsync(created.Id);
        Assert.Equal(JobStatuses.Timeout, job!.Status);
    }

    private sealed class CountingJobStore : IInvestigationJobStore
    {
        private readonly IInvestigationJobStore _inner;
        public CountingJobStore(IInvestigationJobStore inner) => _inner = inner;

        public int Prunes { get; private set; }
        public int Reaps { get; private set; }
        public int StageAppends { get; private set; }
        public int Completes { get; private set; }

        public Task<InvestigationJob> CreateAsync(InvestigationJob job, CancellationToken ct = default) => _inner.CreateAsync(job, ct);
        public Task<InvestigationJob?> GetAsync(string id, CancellationToken ct = default) => _inner.GetAsync(id, ct);
        public Task AppendStageAsync(string id, JobStage stage, CancellationToken ct = default)
        {
            StageAppends++;
            return _inner.AppendStageAsync(id, stage, ct);
        }
        public Task<bool> CompleteAsync(string id, string movesJson, string narrativesJson, CancellationToken ct = default)
        {
            Completes++;
            return _inner.CompleteAsync(id, movesJson, narrativesJson, ct);
        }
        public Task<bool> UpdateMovesJsonAsync(string id, string movesJson, CancellationToken ct = default) => _inner.UpdateMovesJsonAsync(id, movesJson, ct);
        public Task<bool> FailAsync(string id, string status, string? error, CancellationToken ct = default) => _inner.FailAsync(id, status, error, ct);
        public Task ReapStaleAsync(TimeSpan timeout, CancellationToken ct = default)
        {
            Reaps++;
            return _inner.ReapStaleAsync(timeout, ct);
        }
        public Task PruneAsync(TimeSpan retention, CancellationToken ct = default)
        {
            Prunes++;
            return _inner.PruneAsync(retention, ct);
        }
        public Task<IReadOnlyList<InvestigationJob>> ListForBackfillAsync(int skip, int take, CancellationToken ct = default) =>
            _inner.ListForBackfillAsync(skip, take, ct);
    }

    [Fact]
    public async Task Start_DoesNotPruneOnTheRequestPath()
    {
        var dbName = Guid.NewGuid().ToString();
        StockTimeMachineDbContext NewDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(dbName).Options);
        var store = new CountingJobStore(
            new InvestigationJobStore(
                new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
                NullLogger<InvestigationJobStore>.Instance));
        var factory = new MapScopeFactory(() => new MapProvider(new Dictionary<Type, object>
        {
            [typeof(IInvestigationJobStore)] = store,
            [typeof(IMoveDetectionService)] = new FastMoves(),
            [typeof(INarrativeService)] = new FastNarratives(),
        }));
        var options = Microsoft.Extensions.Options.Options.Create(new JobsOptions { TimeoutMinutes = 60 });
        var runner = new InvestigationJobRunner(factory, options, NullLogger<InvestigationJobRunner>.Instance);

        await runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt);

        Assert.Equal(0, store.Prunes);
    }

    // The progress writer drains on a thread-pool thread, so it must never
    // share the pipeline's scoped DbContext: its store comes from its own scope.
    [Fact]
    public async Task Runner_StageWriter_UsesItsOwnScope()
    {
        var dbName = Guid.NewGuid().ToString();
        StockTimeMachineDbContext NewDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(dbName).Options);
        var stores = new List<CountingJobStore>();
        var factory = new MapScopeFactory(() =>
        {
            var store = new CountingJobStore(
                new InvestigationJobStore(
                    new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
                    NullLogger<InvestigationJobStore>.Instance));
            stores.Add(store);
            return new MapProvider(new Dictionary<Type, object>
            {
                [typeof(IInvestigationJobStore)] = store,
                [typeof(IMoveDetectionService)] = new FastMoves(),
                [typeof(INarrativeService)] = new FastNarratives(),
            });
        });
        var options = Microsoft.Extensions.Options.Options.Create(new JobsOptions { TimeoutMinutes = 60 });
        var runner = new InvestigationJobRunner(factory, options, NullLogger<InvestigationJobRunner>.Instance);

        var id = await runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt);

        InvestigationJob? job = null;
        for (var i = 0; i < 100 && (job is null || !JobStatuses.IsTerminal(job.Status)); i++)
        {
            await Task.Delay(50);
            job = await new InvestigationJobStore(
                new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
                NullLogger<InvestigationJobStore>.Instance).GetAsync(id);
        }
        Assert.NotNull(job);
        Assert.Equal(JobStatuses.Complete, job!.Status);

        var writer = Assert.Single(stores, s => s.StageAppends > 0);
        var pipeline = Assert.Single(stores, s => s.Completes > 0);
        Assert.NotSame(writer, pipeline);
        Assert.Equal(0, writer.Completes);
    }

    [Fact]
    public async Task Maintenance_RunOnce_ReapsAndPrunes()
    {
        var store = new Mock<IInvestigationJobStore>();
        var factory = new MapScopeFactory(() => new MapProvider(new Dictionary<Type, object>
        {
            [typeof(IInvestigationJobStore)] = store.Object,
        }));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:TimeoutMinutes"] = "30",
            ["Jobs:RetentionDays"] = "3",
        }).Build();
        var sut = new InvestigationJobMaintenanceService(factory, config,
            NullLogger<InvestigationJobMaintenanceService>.Instance);

        await sut.RunOnceAsync(CancellationToken.None);

        store.Verify(s => s.ReapStaleAsync(TimeSpan.FromMinutes(30), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.PruneAsync(TimeSpan.FromDays(3), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Runner_ConcurrentJobs_AllComplete()
    {
        // Five truly concurrent jobs need a gate wide enough to admit them;
        // saturation and rejection are covered by the capacity-gate tests. A
        // smaller cap made the outcome depend on how fast earlier jobs
        // released their slot.
        var h = new Harness(new FastMoves(), new FastNarratives(), maxConcurrent: 5);

        var ids = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            h.Runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt)));
        Assert.Equal(5, ids.Distinct().Count());
        foreach (var id in ids)
        {
            var job = await h.WaitForTerminal(id);
            Assert.Equal(JobStatuses.Complete, job!.Status);
        }

        // The slot is released by the task continuation, which runs after the
        // job is already terminal; wait for the drain instead of assuming it.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (h.Runner.RunningCount != 0 && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        Assert.Equal(0, h.Runner.RunningCount);
    }
}
