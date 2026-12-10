using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

public class HypeCaseStore : IHypeCaseStore
{
    private readonly StockTimeMachineDbContext _db;
    private readonly ILogger<HypeCaseStore> _logger;

    public HypeCaseStore(StockTimeMachineDbContext db, ILogger<HypeCaseStore> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<HypeCase> SaveAsync(HypeCase hypeCase, CancellationToken ct = default)
    {
        var existing = await _db.HypeCases.FindAsync(new object[] { hypeCase.Id }, ct);
        if (existing is null)
        {
            if (hypeCase.CreatedAtUtc == default)
                hypeCase.CreatedAtUtc = DateTime.UtcNow;
            _db.HypeCases.Add(hypeCase);
        }
        else
        {
            existing.DecisionDate = hypeCase.DecisionDate;
            existing.NewsSource = hypeCase.NewsSource;
            existing.Score = hypeCase.Score;
            existing.DailyReturnPct = hypeCase.DailyReturnPct;
            existing.FlagsCsv = hypeCase.FlagsCsv;
            existing.SentimentDirection = hypeCase.SentimentDirection;
            existing.Completeness = hypeCase.Completeness;
            existing.CaseJson = hypeCase.CaseJson;
        }
        await SyncSignalsAsync(hypeCase, ct);
        await _db.SaveChangesAsync(ct);
        _logger.LogDebug("Hype case {Id} registered ({Completeness})", hypeCase.Id, hypeCase.Completeness);
        return hypeCase;
    }

    public async Task<HypeCase?> GetAsync(string symbol, DateOnly peakDate, CancellationToken ct = default)
    {
        var id = symbol.Trim().ToUpperInvariant() + ":" + peakDate.ToString("yyyy-MM-dd");
        return await _db.HypeCases
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == id, ct);
    }

    public async Task<IReadOnlyList<HypeCase>> ListBySymbolAsync(string symbol, int take = 20, CancellationToken ct = default)
    {
        var normalized = symbol.Trim().ToUpperInvariant();
        return await _db.HypeCases
            .AsNoTracking()
            .Where(h => h.CompanySymbol == normalized)
            .OrderByDescending(h => h.PeakDate)
            .Take(Math.Max(1, take))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<HypeCase>> ListRecentAsync(int take = 50, CancellationToken ct = default) =>
        await _db.HypeCases
            .AsNoTracking()
            .OrderByDescending(h => h.CreatedAtUtc)
            .Take(Math.Max(1, take))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<HypeCase>> ListAllAsync(CancellationToken ct = default) =>
        await _db.HypeCases
            .AsNoTracking()
            .OrderBy(h => h.CompanySymbol)
            .ThenBy(h => h.PeakDate)
            .ToListAsync(ct);

    public async Task<int> CountAsync(CancellationToken ct = default) =>
        await _db.HypeCases.CountAsync(ct);

    public async Task<IReadOnlyList<HypeCase>> ListForMiningAsync(int take, CancellationToken ct = default) =>
        await _db.HypeCases
            .AsNoTracking()
            // Same order as ListAllAsync so the bounded read returns exactly
            // the rows the in-memory fallback used to take after loading all.
            .OrderBy(h => h.CompanySymbol)
            .ThenBy(h => h.PeakDate)
            .Take(Math.Max(1, take))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<HypeCase>> ListBySignalAsync(
        string signalId, DateOnly maxPeakDate, string excludeId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(signalId))
            return Array.Empty<HypeCase>();
        return await _db.HypeCaseSignals
            .Where(s => s.SignalId == signalId && s.Version == HypeSignals.Version)
            .Join(_db.HypeCases, s => s.CaseId, h => h.Id, (s, h) => h)
            .Where(h => h.PeakDate <= maxPeakDate && h.Id != excludeId)
            .OrderBy(h => h.CompanySymbol)
            .ThenBy(h => h.PeakDate)
            .AsNoTracking()
            .ToListAsync(ct);
    }

    public async Task<bool> SignalsIndexIsCurrentAsync(CancellationToken ct = default) =>
        !await _db.HypeCases.AnyAsync(h => h.SignalsVersion != HypeSignals.Version, ct);

    public async Task<int> BackfillSignalsAsync(CancellationToken ct = default)
    {
        var stale = await _db.HypeCases
            .Where(h => h.SignalsVersion != HypeSignals.Version)
            .ToListAsync(ct);
        if (stale.Count == 0)
            return 0;
        var ids = stale.Select(h => h.Id).ToList();
        var existing = (await _db.HypeCaseSignals
                .Where(s => ids.Contains(s.CaseId))
                .ToListAsync(ct))
            .GroupBy(s => s.CaseId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(s => s.SignalId, StringComparer.Ordinal));
        int changed = 0;
        foreach (var row in stale)
        {
            changed += DiffSignals(row,
                existing.TryGetValue(row.Id, out var map)
                    ? map
                    : new Dictionary<string, HypeCaseSignal>(StringComparer.Ordinal));
        }
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Hype signal index rebuilt for {Cases} cases ({Rows} rows changed)",
            stale.Count, changed);
        return changed;
    }

    // Keeps the persisted index in step with the current evaluator. Returns
    // the number of rows added, removed or re-versioned.
    private async Task<int> SyncSignalsAsync(HypeCase hypeCase, CancellationToken ct)
    {
        var existing = await _db.HypeCaseSignals
            .Where(s => s.CaseId == hypeCase.Id)
            .ToDictionaryAsync(s => s.SignalId, StringComparer.Ordinal, ct);
        return DiffSignals(hypeCase, existing);
    }

    private int DiffSignals(HypeCase hypeCase, Dictionary<string, HypeCaseSignal> existing)
    {
        var wanted = FiredSignalIds(hypeCase);
        int changed = 0;
        foreach (var (signalId, row) in existing)
        {
            if (!wanted.Contains(signalId))
            {
                _db.HypeCaseSignals.Remove(row);
                changed++;
            }
            else if (row.Version != HypeSignals.Version)
            {
                row.Version = HypeSignals.Version;
                changed++;
            }
        }
        foreach (var signalId in wanted)
        {
            if (existing.ContainsKey(signalId))
                continue;
            _db.HypeCaseSignals.Add(new HypeCaseSignal
            {
                CaseId = hypeCase.Id,
                SignalId = signalId,
                Version = HypeSignals.Version,
            });
            changed++;
        }
        hypeCase.SignalsVersion = HypeSignals.Version;
        return changed;
    }

    private HashSet<string> FiredSignalIds(HypeCase hypeCase)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var detail = HypeCaseLibrary.TryReadDetail(hypeCase);
        if (detail is null)
            return wanted;
        try
        {
            foreach (var match in HypeSignals.Evaluate(detail))
                wanted.Add(match.SignalId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Signal evaluation failed for hype case {Id}; indexing none", hypeCase.Id);
        }
        return wanted;
    }
}
