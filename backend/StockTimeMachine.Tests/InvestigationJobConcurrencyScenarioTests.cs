using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// End-to-end lifecycle scenarios for background investigations that the
// per-class unit tests do not cover together: retention pruning beside a live
// run, slot saturation with the typed rejection, and a short multi-job soak
// that proves the running set stays bounded and every slot is returned.
public class InvestigationJobConcurrencyScenarioTests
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

    private static MovesWindow Window(string symbol, DateOnly asOfDate, string? newsSource) => new()
    {
        CompanySymbol = symbol,
        DecisionDate = asOfDate,
        NewsSource = newsSource ?? NewsSources.Gdelt,
        Summary = new WindowSummary { TradingDays = 100, SufficientHistory = true },
        KeyMoves = new List<KeyMove>
        {
            new() { Date = asOfDate.AddDays(-1), Close = 100m, DailyReturnPct = 1m },
        },
    };

    private sealed class FastMoves : IMoveDetectionService
    {
        public Task<MovesWindow> GetMoves(string symbol, DateOnly asOfDate, string? newsSource = null, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null, int? topMoves = null)
        {
            progress?.Report(new SnapshotProgress("detecting", "complete", "1 move", 1));
            return Task.FromResult(Window(symbol, asOfDate, newsSource));
        }
    }

    private sealed class SlowMoves : IMoveDetectionService
    {
        public async Task<MovesWindow> GetMoves(string symbol, DateOnly asOfDate, string? newsSource = null, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null, int? topMoves = null)
        {
            await Task.Delay(15, ct);
            progress?.Report(new SnapshotProgress("detecting", "complete", "1 move", 1));
            return Window(symbol, asOfDate, newsSource);
        }
    }

    // Blocks until the test releases it, so a job genuinely occupies its slot.
    private sealed class GatedMoves : IMoveDetectionService
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public void Release() => _release.TrySetResult();
        public async Task<MovesWindow> GetMoves(string symbol, DateOnly asOfDate, string? newsSource = null, CancellationToken ct = default, IProgress<SnapshotProgress>? progress = null, int? topMoves = null)
        {
            Interlocked.Increment(ref Calls);
            await _release.Task.WaitAsync(ct);
            return Window(symbol, asOfDate, newsSource);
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
        private readonly string _dbName = Guid.NewGuid().ToString();

        public InvestigationJobRunner Runner { get; }

        public Harness(IMoveDetectionService moves, INarrativeService narratives,
            int maxConcurrent = 2, double timeoutMinutes = 60,
            Func<IInvestigationJobStore>? storeFactory = null)
        {
            storeFactory ??= () => new InvestigationJobStore(
                new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
                NullLogger<InvestigationJobStore>.Instance);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jobs:TimeoutMinutes"] = timeoutMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Jobs:MaxConcurrent"] = maxConcurrent.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }).Build();
            var factory = new MapScopeFactory(() => new MapProvider(new Dictionary<Type, object>
            {
                [typeof(IInvestigationJobStore)] = storeFactory(),
                [typeof(IMoveDetectionService)] = moves,
                [typeof(INarrativeService)] = narratives,
            }));
            Runner = new InvestigationJobRunner(factory, config, NullLogger<InvestigationJobRunner>.Instance);
        }

        public StockTimeMachineDbContext NewDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(_dbName).Options);

        public InvestigationJobStore Store =>
            new(new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
                NullLogger<InvestigationJobStore>.Instance);

        public async Task<InvestigationJob?> WaitForTerminal(string id, int tries = 200)
        {
            InvestigationJob? job = null;
            for (var i = 0; i < tries && (job is null || !JobStatuses.IsTerminal(job.Status)); i++)
            {
                await Task.Delay(50);
                job = await Store.GetAsync(id);
            }
            return job;
        }

        public async Task WaitForRunningDrain(int milliseconds = 10_000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (Runner.RunningCount != 0 && DateTime.UtcNow < deadline)
                await Task.Delay(10);
        }
    }

    // Retention pruning must never delete a job that is still running, no
    // matter how old its timestamps are; terminal rows past retention go.
    [Fact]
    public async Task Prune_KeepsRunningJobPastRetention_AndDropsAgedTerminalRows()
    {
        var h = new Harness(new FastMoves(), new FastNarratives());
        var longAgo = DateTime.UtcNow - TimeSpan.FromDays(30);
        using (var seed = h.NewDb())
        {
            seed.InvestigationJobs.AddRange(
                new InvestigationJob { Id = "still-running", CompanySymbol = "TSLA", Status = JobStatuses.Running, CreatedAtUtc = longAgo, UpdatedAtUtc = longAgo },
                new InvestigationJob { Id = "old-complete", CompanySymbol = "TSLA", Status = JobStatuses.Complete, CreatedAtUtc = longAgo, UpdatedAtUtc = longAgo },
                new InvestigationJob { Id = "old-failed", CompanySymbol = "TSLA", Status = JobStatuses.Failed, CreatedAtUtc = longAgo, UpdatedAtUtc = longAgo },
                new InvestigationJob { Id = "recent-complete", CompanySymbol = "TSLA", Status = JobStatuses.Complete, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            await seed.SaveChangesAsync();
        }

        await h.Store.PruneAsync(TimeSpan.FromDays(7));

        Assert.NotNull(await h.Store.GetAsync("still-running"));
        Assert.Null(await h.Store.GetAsync("old-complete"));
        Assert.Null(await h.Store.GetAsync("old-failed"));
        Assert.NotNull(await h.Store.GetAsync("recent-complete"));
    }

    // A saturated runner rejects with the typed exception (HTTP 429) instead
    // of queueing or over-admitting, persists no half-created job, and hands
    // the slot back when the running job finishes.
    [Fact]
    public async Task StartAsync_WhenCapacityIsFull_ThrowsTypedRejection_ThenRecoversAfterRelease()
    {
        var moves = new GatedMoves();
        var h = new Harness(moves, new FastNarratives(), maxConcurrent: 1);

        var first = await h.Runner.StartAsync("TSLA", new DateOnly(2020, 2, 20), NewsSources.Gdelt);
        Assert.Equal(1, h.Runner.RunningCount);

        var rejected = await Assert.ThrowsAsync<JobCapacityExceededException>(
            () => h.Runner.StartAsync("AAPL", new DateOnly(2020, 2, 20), NewsSources.Gdelt));
        Assert.Contains("slots are busy", rejected.Message);
        Assert.Equal(1, h.Runner.RunningCount);

        using (var db = h.NewDb())
            Assert.Equal(1, await db.InvestigationJobs.CountAsync());

        moves.Release();
        var firstJob = await h.WaitForTerminal(first);
        Assert.Equal(JobStatuses.Complete, firstJob!.Status);
        await h.WaitForRunningDrain();
        Assert.Equal(0, h.Runner.RunningCount);

        var second = await h.Runner.StartAsync("AAPL", new DateOnly(2020, 2, 20), NewsSources.Gdelt);
        var secondJob = await h.WaitForTerminal(second);
        Assert.Equal(JobStatuses.Complete, secondJob!.Status);
    }

    // Thread-safe stand-in for the job table: the soak exercises the runner's
    // slot accounting, and EF InMemory is not built for concurrent writers
    // sharing one database.
    private sealed class ConcurrentJobStore : IInvestigationJobStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, InvestigationJob> _jobs = new();

        public Task<InvestigationJob> CreateAsync(InvestigationJob job, CancellationToken ct = default)
        {
            lock (_gate)
            {
                job.CreatedAtUtc = DateTime.UtcNow;
                job.UpdatedAtUtc = DateTime.UtcNow;
                _jobs[job.Id] = job;
                return Task.FromResult(job);
            }
        }

        public Task<InvestigationJob?> GetAsync(string id, CancellationToken ct = default)
        {
            lock (_gate)
                return Task.FromResult(_jobs.TryGetValue(id, out var job) ? job : null);
        }

        public Task AppendStageAsync(string id, JobStage stage, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (_jobs.TryGetValue(id, out var job) && !JobStatuses.IsTerminal(job.Status))
                {
                    job.Stages.Add(stage);
                    job.UpdatedAtUtc = DateTime.UtcNow;
                }
                return Task.CompletedTask;
            }
        }

        public Task<bool> CompleteAsync(string id, string movesJson, string narrativesJson, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out var job) || JobStatuses.IsTerminal(job.Status))
                    return Task.FromResult(false);
                job.Status = JobStatuses.Complete;
                job.MovesJson = movesJson;
                job.NarrativesJson = narrativesJson;
                job.UpdatedAtUtc = DateTime.UtcNow;
                return Task.FromResult(true);
            }
        }

        public Task<bool> UpdateMovesJsonAsync(string id, string movesJson, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out var job) || job.Status == JobStatuses.Running)
                    return Task.FromResult(false);
                job.MovesJson = movesJson;
                job.UpdatedAtUtc = DateTime.UtcNow;
                return Task.FromResult(true);
            }
        }

        public Task<bool> FailAsync(string id, string status, string? error, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out var job) || JobStatuses.IsTerminal(job.Status))
                    return Task.FromResult(false);
                job.Status = status;
                job.Error = error;
                job.UpdatedAtUtc = DateTime.UtcNow;
                return Task.FromResult(true);
            }
        }

        public Task ReapStaleAsync(TimeSpan timeout, CancellationToken ct = default) => Task.CompletedTask;

        public Task PruneAsync(TimeSpan retention, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<InvestigationJob>> ListForBackfillAsync(int skip, int take, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<InvestigationJob>>(Array.Empty<InvestigationJob>());
    }

    // Short soak: many concurrent investigation requests against a small slot
    // pool. Every job completes, the observed running set never exceeds the
    // configured capacity, and after the drain the pool is whole again (a new
    // investigation still starts), so no slot leaked.
    [Fact]
    public async Task Soak_FiftyConcurrentInvestigations_CompleteWithBoundedRunningSetAndNoLeakedSlots()
    {
        const int capacity = 8;
        var total = int.TryParse(Environment.GetEnvironmentVariable("STM_SOAK_JOBS"), out var configured) && configured > 0
            ? configured
            : 50;
        var store = new ConcurrentJobStore();
        var h = new Harness(new SlowMoves(), new FastNarratives(), maxConcurrent: capacity, storeFactory: () => store);
        var date = new DateOnly(2020, 2, 20);
        var ids = new ConcurrentBag<string>();
        var peak = 0;

        void Sample()
        {
            var current = h.Runner.RunningCount;
            if (current > peak)
                peak = current;
        }

        var launchDeadline = DateTime.UtcNow.AddSeconds(60);
        while (ids.Count < total && DateTime.UtcNow < launchDeadline)
        {
            try
            {
                ids.Add(await h.Runner.StartAsync("TSLA", date, NewsSources.Gdelt));
            }
            catch (JobCapacityExceededException)
            {
                await Task.Delay(5);
            }
            Sample();
        }

        Assert.Equal(total, ids.Count);

        var drainDeadline = DateTime.UtcNow.AddSeconds(60);
        while (h.Runner.RunningCount != 0 && DateTime.UtcNow < drainDeadline)
        {
            Sample();
            await Task.Delay(10);
        }
        Assert.Equal(0, h.Runner.RunningCount);

        foreach (var id in ids)
        {
            var job = await store.GetAsync(id);
            Assert.NotNull(job);
            Assert.Equal(JobStatuses.Complete, job!.Status);
        }
        Assert.Equal(ids.Distinct().Count(), ids.Count);

        // Overlap really happened, and the pool never admitted more than its capacity.
        Assert.InRange(peak, 2, capacity);

        var extra = await h.Runner.StartAsync("TSLA", date, NewsSources.Gdelt);
        var extraDeadline = DateTime.UtcNow.AddSeconds(10);
        InvestigationJob? extraJob = null;
        while ((extraJob is null || !JobStatuses.IsTerminal(extraJob.Status)) && DateTime.UtcNow < extraDeadline)
        {
            await Task.Delay(10);
            extraJob = await store.GetAsync(extra);
        }
        Assert.Equal(JobStatuses.Complete, extraJob!.Status);
    }
}
