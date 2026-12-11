using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

public class InvestigationJobStore : IInvestigationJobStore
{
    private readonly StockTimeMachineDbContext _db;
    private readonly ILogger<InvestigationJobStore> _logger;

    public InvestigationJobStore(StockTimeMachineDbContext db, ILogger<InvestigationJobStore> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<InvestigationJob> CreateAsync(InvestigationJob job, CancellationToken ct = default)
    {
        if (job.CreatedAtUtc == default)
            job.CreatedAtUtc = DateTime.UtcNow;
        job.StartedAtUtc ??= DateTime.UtcNow;
        job.UpdatedAtUtc = DateTime.UtcNow;
        _db.InvestigationJobs.Add(job);
        await _db.SaveChangesAsync(ct);
        return job;
    }

    // Read-only lookup: no tracking. The SSE polling loop keeps one DbContext
    // for the whole request, so a tracked entity would never observe the
    // runner's completion from another scope (EF does not refresh tracked
    // values) and the stream would never deliver its final events.
    public async Task<InvestigationJob?> GetAsync(string id, CancellationToken ct = default) =>
        await _db.InvestigationJobs
            .AsNoTracking()
            .Include(j => j.Stages)
            .FirstOrDefaultAsync(j => j.Id == id, ct);

    public async Task AppendStageAsync(string id, JobStage stage, CancellationToken ct = default)
    {
        var job = await _db.InvestigationJobs
            .Include(j => j.Stages)
            .FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || JobStatuses.IsTerminal(job.Status))
            return;
        stage.AtUtc = DateTime.UtcNow;
        job.Stages.Add(stage);
        job.UpdatedAtUtc = stage.AtUtc;
        await TrySaveAsync(id, ct);
    }

    // Concurrency token guard: a transition that lost the race (reaper vs
    // runner, two replicas) must report failure instead of overwriting.
    private async Task<bool> TrySaveAsync(string id, CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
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
        var job = await _db.InvestigationJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || JobStatuses.IsTerminal(job.Status))
            return false;
        job.Status = JobStatuses.Complete;
        job.MovesJson = movesJson;
        job.NarrativesJson = narrativesJson;
        job.UpdatedAtUtc = DateTime.UtcNow;
        return await TrySaveAsync(id, ct);
    }

    // Backfill writer (reason: regulatory methodology migration must rewrite
    // frozen payloads). Guarded like the CAS transitions: never touch a
    // running job; unknown ids fail closed.
    public async Task<bool> UpdateMovesJsonAsync(string id, string movesJson, CancellationToken ct = default)
    {
        var job = await _db.InvestigationJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || job.Status == JobStatuses.Running)
            return false;
        job.MovesJson = movesJson;
        job.UpdatedAtUtc = DateTime.UtcNow;
        return await TrySaveAsync(id, ct);
    }

    public async Task<bool> FailAsync(string id, string status, string? error, CancellationToken ct = default)
    {
        if (!JobStatuses.IsTerminal(status) || status == JobStatuses.Complete)
            throw new ArgumentException("Fail status must be failed, timeout, or cancelled.", nameof(status));
        var job = await _db.InvestigationJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || JobStatuses.IsTerminal(job.Status))
            return false;
        job.Status = status;
        job.Error = error;
        job.UpdatedAtUtc = DateTime.UtcNow;
        if (!await TrySaveAsync(id, ct))
            return false;
        _logger.LogWarning("Investigation job {Job} marked {Status}: {Error}", id, status, error);
        return true;
    }

    public async Task ReapStaleAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow - timeout;
        var stale = await _db.InvestigationJobs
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
                await _db.SaveChangesAsync(ct);
                _logger.LogWarning("Reaped {Count} stale investigation jobs as timed out", stale.Count);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another replica or the runner reached the rows first; the
                // next maintenance pass sees the settled state.
                _db.ChangeTracker.Clear();
                _logger.LogInformation("Stale-job reap lost a concurrency race; retrying next pass");
            }
        }
    }

    public async Task<IReadOnlyList<InvestigationJob>> ListForBackfillAsync(
        int skip, int take, CancellationToken ct = default) =>
        await _db.InvestigationJobs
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

    public async Task PruneAsync(TimeSpan retention, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow - retention;
        var old = await _db.InvestigationJobs
            .Where(j => j.Status != JobStatuses.Running && j.UpdatedAtUtc < cutoff)
            .ToListAsync(ct);
        if (old.Count == 0)
            return;
        _db.InvestigationJobs.RemoveRange(old);
        await _db.SaveChangesAsync(ct);
    }
}
