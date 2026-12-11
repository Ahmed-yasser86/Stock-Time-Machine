namespace StockTimeMachine;

// One supporting case handed to the aftermath service: frozen reaction
// closes, the peak that anchors the horizon, and the company's sector (the
// sector ETF leg is resolved from it).
public sealed record AftermathCaseInput(
    string CaseId,
    string Symbol,
    DateOnly PeakDate,
    string Sector,
    IReadOnlyList<HypeCaseReaction> Reaction);

public sealed record AftermathRequest(IReadOnlyList<AftermathCaseInput> Cases);

// Orchestrates the aftermath figure: joins stored stock closes with cached
// benchmark series, then delegates the math to AftermathAnalyzer. Every IO
// failure degrades to a labeled unadjusted result, never an exception.
public interface IAftermathService
{
    Task<AftermathAnalysis> AnalyzeAsync(AftermathRequest request, CancellationToken ct = default);
}
