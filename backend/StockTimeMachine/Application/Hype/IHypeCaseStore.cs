namespace StockTimeMachine;

// Registry of frozen hype-cycle cases. Rows survive job pruning: this is the
// Layer 1 case library that signal mining queries. Mirrors
// IInvestigationJobStore (same async + cancellation shape).
public interface IHypeCaseStore
{
    // Upsert by stable Id ("{SYMBOL}:{peak yyyy-MM-dd}"): reinvestigating a
    // date refreshes the case instead of duplicating it.
    Task<HypeCase> SaveAsync(HypeCase hypeCase, CancellationToken ct = default);
    Task<HypeCase?> GetAsync(string symbol, DateOnly peakDate, CancellationToken ct = default);
    Task<IReadOnlyList<HypeCase>> ListBySymbolAsync(string symbol, int take = 20, CancellationToken ct = default);
    Task<IReadOnlyList<HypeCase>> ListRecentAsync(int take = 50, CancellationToken ct = default);
    // Uncapped registry read for mining paths (signals, reindex, stats):
    // resemblance and evaluation must see every case, not the N most recent.
    Task<IReadOnlyList<HypeCase>> ListAllAsync(CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
    // Bounded registry read with the same ordering as ListAllAsync, for the
    // in-memory resemblance fallback (which only ever uses the first N).
    Task<IReadOnlyList<HypeCase>> ListForMiningAsync(int take, CancellationToken ct = default);
    // Supporting cases for one fired signal, no later than maxPeakDate,
    // excluding excludeId. Reads the persisted signal index, never the whole
    // registry.
    Task<IReadOnlyList<HypeCase>> ListBySignalAsync(
        string signalId, DateOnly maxPeakDate, string excludeId, CancellationToken ct = default);
    // True when every registry case's index rows match the current evaluator.
    Task<bool> SignalsIndexIsCurrentAsync(CancellationToken ct = default);
    // Rebuild index rows for cases with missing/stale signals; returns the
    // number of changed rows.
    Task<int> BackfillSignalsAsync(CancellationToken ct = default);
}
