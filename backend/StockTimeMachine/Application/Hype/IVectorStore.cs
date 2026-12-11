namespace StockTimeMachine;

// Vector-store boundary for hype resemblance. Implementations live in
// Infrastructure only (Qdrant today); Application sees plain records.
// Every method degrades to unavailable/empty — callers always keep their
// in-memory path, so a downed store never breaks the feature.
public record VectorPoint(
    string Id,
    float[] Vector,
    string CaseId,
    string Symbol,
    DateOnly PeakDate);

public record VectorHit(
    string Id,
    float[] Vector,
    string CaseId,
    string Symbol,
    DateOnly PeakDate);

public interface IVectorAvailability
{
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
}

// Read side: health census plus the three ANN searches.
public interface IVectorReader : IVectorAvailability
{
    Task<(bool Reachable, ulong Points)> HealthAsync(CancellationToken ct = default);
    Task<IReadOnlyList<VectorHit>> SearchAsync(
        float[] query, int limit, CancellationToken ct = default);
    Task<IReadOnlyList<VectorHit>> SearchCasesAsync(
        float[] query, int limit, CancellationToken ct = default);
    Task<IReadOnlyList<VectorHit>> SearchStructuralAsync(
        float[] query, int limit, CancellationToken ct = default);
}

// Write side: the three upserts (article, case, structural levels).
public interface IVectorWriter : IVectorAvailability
{
    Task<int> UpsertAsync(
        string caseId, string symbol, DateOnly peakDate,
        IReadOnlyList<(string ArticleId, float[] Vector)> vectors,
        CancellationToken ct = default);
    Task<int> UpsertCaseAsync(
        string caseId, string symbol, DateOnly peakDate,
        float[] vector, CancellationToken ct = default);
    Task<int> UpsertStructuralAsync(
        string caseId, string symbol, DateOnly peakDate,
        float[] vector, CancellationToken ct = default);
}

// Composite kept for the DI registration and existing test doubles: consumers
// depend on the narrow reader/writer port they actually use.
public interface IVectorStore : IVectorReader, IVectorWriter
{
}
