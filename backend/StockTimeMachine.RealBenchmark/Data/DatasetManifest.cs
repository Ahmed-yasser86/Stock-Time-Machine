namespace StockTimeMachine.RealBenchmark;

public sealed record DatasetRecord(
    string Name,
    string Version,
    string License,
    string Source,
    string Annotation,
    int ArticlesAcquired,
    int ArticlesUsed,
    int Companies,
    int Units,
    int DatedArticles,
    string Limitation);

public sealed record BenchmarkManifest(
    string GeneratedAtUtc,
    IReadOnlyList<DatasetRecord> Datasets,
    int Articles,
    int Units,
    int Pairs,
    IReadOnlyDictionary<string, int> PairsByCategory,
    IReadOnlyDictionary<string, int> PairsBySplit,
    string Seed,
    string Notes);
