using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// A context per operation, never one held for the lifetime of the caller:
// the SSE stream keeps this store alive for up to an hour while it polls.
public class InvestigationJobStore : IInvestigationJobStore
{
    private readonly IDbContextFactory<StockTimeMachineDbContext> _contexts;
    private readonly ILogger<InvestigationJobStore> _logger;

    public InvestigationJobStore(
        IDbContextFactory<StockTimeMachineDbContext> contexts,
        ILogger<InvestigationJobStore> logger)
    {
        _contexts = contexts;
        _logger = logger;
    }

    public async Task<InvestigationJob> CreateAsync(InvestigationJob job, CancellationToken ct = default)
    {
        if (job.CreatedAtUtc == default)
            job.CreatedAtUtc = DateTime.UtcNow;
        job.StartedAtUtc ??= DateTime.UtcNow;
        job.UpdatedAtUtc = DateTime.UtcNow;
        await using var db = await _contexts.CreateDbContextAsync(ct);
        db.InvestigationJobs.Add(job);
        await db.SaveChangesAsync(ct);
        return job;
    }

    // Read-only lookup: no tracking. Each poll gets a fresh context, so it
    // always observes the runner's latest committed state (a context cached
    // for the whole stream would serve stale tracked values).
    public async Task<InvestigationJob?> GetAsync(string id, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        return await db.InvestigationJobs
            .AsNoTracking()
            .Include(j => j.Stages)
            .FirstOrDefaultAsync(j => j.Id == id, ct);
    }

    public async Task AppendStageAsync(string id, JobStage stage, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var job = await db.InvestigationJobs
            .Include(j => j.Stages)
            .FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || JobStatuses.IsTerminal(job.Status))
            return;
        stage.AtUtc = DateTime.UtcNow;
        job.Stages.Add(stage);
        job.UpdatedAtUtc = stage.AtUtc;
        await TrySaveAsync(db, id, ct);
    }

    // Concurrency token guard: a transition that lost the race (reaper vs
    // runner, two replicas) must report failure instead of overwriting.
    private async Task<bool> TrySaveAsync(StockTimeMachineDbContext db, string id, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogWarning("Investigation job {Job} changed concurrently; this write lost the race", id);
            return false;
        }
    }

    public async Task<bool> CompleteAsync(string id, string movesJson, string narrativesJson, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var job = await db.InvestigationJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || JobStatuses.IsTerminal(job.Status))
            return false;
        job.Status = JobStatuses.Complete;
        job.MovesJson = movesJson;
        job.NarrativesJson = narrativesJson;
        job.UpdatedAtUtc = DateTime.UtcNow;
        return await TrySaveAsync(db, id, ct);
    }

    // Backfill writer (reason: regulatory methodology migration must rewrite
    // frozen payloads). Guarded like the CAS transitions: never touch a
    // running job; unknown ids fail closed.
    public async Task<bool> UpdateMovesJsonAsync(string id, string movesJson, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var job = await db.InvestigationJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || job.Status == JobStatuses.Running)
            return false;
        job.MovesJson = movesJson;
        job.UpdatedAtUtc = DateTime.UtcNow;
        return await TrySaveAsync(db, id, ct);
    }

    public async Task<bool> FailAsync(string id, string status, string? error, CancellationToken ct = default)
    {
        if (!JobStatuses.IsTerminal(status) || status == JobStatuses.Complete)
            throw new ArgumentException("Fail status must be failed, timeout, or cancelled.", nameof(status));
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var job = await db.InvestigationJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || JobStatuses.IsTerminal(job.Status))
            return false;
        job.Status = status;
        job.Error = error;
        job.UpdatedAtUtc = DateTime.UtcNow;
        if (!await TrySaveAsync(db, id, ct))
            return false;
        _logger.LogWarning("Investigation job {Job} marked {Status}: {Error}", id, status, error);
        return true;
    }

    public async Task ReapStaleAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var deadline = DateTime.UtcNow - timeout;
        var stale = await db.InvestigationJobs
            // Legacy rows have no start time; CreatedAtUtc is the old
            // (approximate) deadline for them.
            .Where(j => j.Status == JobStatuses.Running &&
                        (j.StartedAtUtc ?? j.CreatedAtUtc) < deadline)
            .ToListAsync(ct);
        foreach (var job in stale)
        {
            job.Status = JobStatuses.Timeout;
            job.Error = $"Exceeded the {timeout.TotalMinutes:0.###}-minute execution limit.";
            job.UpdatedAtUtc = DateTime.UtcNow;
        }
        if (stale.Count > 0)
        {
            try
            {
                await db.SaveChangesAsync(ct);
                _logger.LogWarning("Reaped {Count} stale investigation jobs as timed out", stale.Count);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another replica or the runner reached the rows first; the
                // next maintenance pass sees the settled state.
                db.ChangeTracker.Clear();
                _logger.LogInformation("Stale-job reap lost a concurrency race; retrying next pass");
            }
        }
    }

    public async Task<IReadOnlyList<InvestigationJob>> ListForBackfillAsync(
        int skip, int take, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        return await db.InvestigationJobs
            .AsNoTracking()
            .OrderBy(j => j.Id)
            .Skip(Math.Max(0, skip))
            .Take(Math.Clamp(take, 1, 500))
            // Projection only: the backfill reads the payload, never stages.
            .Select(j => new InvestigationJob
            {
                Id = j.Id,
                Status = j.Status,
                MovesJson = j.MovesJson,
            })
            .ToListAsync(ct);
    }

    public async Task PruneAsync(TimeSpan retention, CancellationToken ct = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var cutoff = DateTime.UtcNow - retention;
        var old = await db.InvestigationJobs
            .Where(j => j.Status != JobStatuses.Running && j.UpdatedAtUtc < cutoff)
            .ToListAsync(ct);
        if (old.Count == 0)
            return;
        db.InvestigationJobs.RemoveRange(old);
        await db.SaveChangesAsync(ct);
    }
}
