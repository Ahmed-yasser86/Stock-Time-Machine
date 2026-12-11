using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Background investigation runs, decoupled from any client connection.
// - Persisted BEFORE the pipeline starts: disconnects never stop the job.
// - Hard timeout from Start (60 minutes default): OCE becomes `timeout`,
//   terminal and persisted; resources disposed via the continuation.
// - Ordered, non-blocking progress: stage reports queue and one writer drains
//   them in order on its OWN scope and DbContext. Progress<T> would scramble
//   order across threads, and a DbContext is not thread-safe, so the writer
//   must never share the pipeline's context.
// - Terminal jobs leave the live map; rows stay queryable until pruned.
public class InvestigationJobRunner : IInvestigationJobRunner
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeSpan _timeout;
    private readonly ILogger<InvestigationJobRunner> _logger;
    private readonly JobCapacityGate _capacity;
    private readonly ConcurrentDictionary<string, (Task Task, CancellationTokenSource Cts)> _running = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public int RunningCount => _running.Count;
    public TimeSpan Timeout => _timeout;

    public InvestigationJobRunner(IServiceScopeFactory scopes, IConfiguration config, ILogger<InvestigationJobRunner> logger)
    {
        _scopes = scopes;
        var minutes = double.TryParse(config["Jobs:TimeoutMinutes"],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var m) && m > 0 ? m : 60;
        _timeout = TimeSpan.FromMinutes(minutes);
        var maxConcurrent = int.TryParse(config["Jobs:MaxConcurrent"], out var mc) && mc > 0 ? mc : 2;
        _capacity = new JobCapacityGate(maxConcurrent);
        _logger = logger;
    }

    public async Task<string> StartAsync(string symbol, DateOnly asOfDate, string newsSource, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            throw new InvalidHistoricalDateException("Symbol is required.");
        HistoricalDate.Create(asOfDate);
        var normalized = symbol.Trim().ToUpperInvariant();
        var selected = NewsSources.Normalize(newsSource);

        if (!_capacity.TryEnter())
            throw new JobCapacityExceededException(
                $"All {_capacity.Capacity} investigation slots are busy. Wait for one to finish and retry.");

        var handedOff = false;
        try
        {
            using var scope = _scopes.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IInvestigationJobStore>();
            var job = await store.CreateAsync(new InvestigationJob
            {
                CompanySymbol = normalized,
                DecisionDate = asOfDate,
                NewsSource = selected,
                Status = JobStatuses.Running,
            }, ct);

            var cts = new CancellationTokenSource(_timeout);
            var task = RunPipelineAsync(job.Id, normalized, asOfDate, selected, cts.Token);
            _running[job.Id] = (task, cts);
            // From here the job owns the slot; the continuation is its only
            // release path (including a task that finished before registration).
            handedOff = true;
            _ = task.ContinueWith(finished =>
            {
                // Observe the fault: a detached task's exception is otherwise
                // swallowed, leaving no log line and no clue why the job died.
                if (finished.Exception is not null)
                    _logger.LogError(finished.Exception, "Investigation job {Job} pipeline task faulted", job.Id);
                if (_running.TryRemove(job.Id, out var entry))
                    entry.Cts.Dispose();
                _capacity.Exit();
            }, TaskScheduler.Default);
            _logger.LogInformation("Investigation job {Job} started for {Symbol} (timeout {Timeout})",
                job.Id, normalized, _timeout);
            return job.Id;
        }
        finally
        {
            if (!handedOff)
                _capacity.Exit();
        }
    }

    private async Task RunPipelineAsync(string id, string symbol, DateOnly asOfDate, string newsSource, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IInvestigationJobStore>();
        var moves = scope.ServiceProvider.GetRequiredService<IMoveDetectionService>();
        var narratives = scope.ServiceProvider.GetRequiredService<INarrativeService>();
        // One writer drains stage reports in order; the pipeline never blocks
        // on the database write inside a progress callback. The writer runs on
        // a thread-pool thread, so it resolves the job store from its own
        // scope: sharing the pipeline's DbContext would be a data race.
        using var writerScope = _scopes.CreateScope();
        var stageStore = writerScope.ServiceProvider.GetRequiredService<IInvestigationJobStore>();
        await using var progress = new OrderedProgress<SnapshotProgress>(
            stage => stageStore.AppendStageAsync(id, new JobStage
            {
                Stage = stage.Stage,
                State = stage.State,
                Detail = stage.Detail,
                Count = stage.Count,
            }, CancellationToken.None),
            ex => _logger.LogWarning(ex, "Stage progress write failed for job {Job}", id));
        try
        {
            var window = await moves.GetMoves(symbol, asOfDate, newsSource, ct, progress);
            var topics = await narratives.GetTopics(symbol, asOfDate, newsSource, ct, progress);
            await progress.FlushAsync();
            var done = await store.CompleteAsync(id,
                JsonSerializer.Serialize(window, Json),
                JsonSerializer.Serialize(topics, Json),
                CancellationToken.None);
            _logger.LogInformation("Investigation job {Job} completed (stored: {Stored})", id, done);
            // Hype registry: freeze each key move as a HypeCase so signal
            // mining survives job pruning (reason: Step 1 of
            // hype-intelligence-plan). Best-effort: a registry failure must
            // never fail the investigation itself. Indexing mirrors the same
            // rule: vector-store writes must never fail the job either.
            try
            {
                var hype = scope.ServiceProvider.GetRequiredService<IHypeCaseStore>();
                var indexer = scope.ServiceProvider.GetRequiredService<IHypeCaseIndexer>();
                foreach (var move in window.KeyMoves)
                {
                    var hypeCase = HypeCaseProjection.Build(window, move, topics);
                    await hype.SaveAsync(hypeCase, CancellationToken.None);
                    var detail = HypeCaseLibrary.TryReadDetail(hypeCase);
                    if (detail is not null)
                        await indexer.IndexCaseAsync(detail, CancellationToken.None);
                }
                // Structured filing summaries, auto-generated at completion
                // (reason: Phase 3 — briefs and vector dims read these instead
                // of re-fetching). Bounded inside the service (5 max); stored
                // rows are never regenerated (accessions are immutable).
                var filings = scope.ServiceProvider.GetRequiredService<IHypeFilingService>();
                var generated = await filings.EnsureSummariesAsync(
                    window.CompanySymbol,
                    window.EvidenceByDate.Values.SelectMany(e => e.Filings),
                    asOfDate,
                    CancellationToken.None);
                _logger.LogInformation("Filing summaries generated: {Generated} new rows", generated);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Hype case registry failed for job {Job}; investigation unaffected", id);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Drain before the terminal write so no stage write is left in
            // flight; the writer's own scope is disposed at method exit.
            await progress.DisposeAsync();
            await store.FailAsync(id, JobStatuses.Timeout,
                $"Exceeded the {_timeout.TotalMinutes:0.###}-minute execution limit.", CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Investigation job {Job} failed", id);
            await progress.DisposeAsync();
            await store.FailAsync(id, JobStatuses.Failed, ex.Message, CancellationToken.None);
        }
    }

}
