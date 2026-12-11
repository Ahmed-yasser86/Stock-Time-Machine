using System.Globalization;
using System.Text.Json;
using StockTimeMachine;

// Reproducible corpus analysis runner. Reads read-only exports (article
// embeddings, price closes, reaction closes, one live MovesWindow JSON) and
// emits the calibration diagnostics behind the scientific backlog items.
// Nothing here runs on the request path; every resampling seed is fixed and
// printed, so a report can be replayed exactly.
//
// Usage: dotnet run --project backend/StockTimeMachine.Analysis -- <corpusDir> [outputJson]

if (args.Length > 0 && string.Equals(args[0], "eventstudy", StringComparison.Ordinal))
    return StockTimeMachine.Analysis.EventStudy.EventStudyRunner.Run(args[1..]);

var corpusDir = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("STM_ANALYSIS_CORPUS") ?? ".";
var outputPath = args.Length > 1 ? args[1] : Path.Combine(corpusDir, "analysis-results.json");
const ulong Seed = 20261211;
const int Permutations = 1000;

// Structural-invariance battery: an isolated, read-only mode that needs no
// database and no live service. It prefers the exported corpus when present
// (capped so the O(n^3) greedy clustering stays bounded) and always runs on a
// known-structure synthetic corpus too.
if (args.Length > 0 && args[0] == "--structural")
{
    var structuralCorpus = args.Length > 1
        ? args[1]
        : Environment.GetEnvironmentVariable("STM_ANALYSIS_CORPUS") ?? ".";
    var structuralOutput = args.Length > 2
        ? args[2]
        : Path.Combine(structuralCorpus, "structural-invariance.json");

    var articles = StructuralInvariance.SyntheticCorpus(perCompany: 12, noise: 0.5, seed: Seed);
    var dataSource = "synthetic";
    // Known-structure duplicates: three copies of one A article and two of one
    // B article, so the duplicate section measures a real inflation.
    var firstA = articles.First(a => a.Company == "A").Vector;
    var firstB = articles.First(a => a.Company == "B").Vector;
    for (int i = 0; i < 3; i++) articles.Add(("A", firstA));
    for (int i = 0; i < 2; i++) articles.Add(("B", firstB));
    var embeddingsPath = Path.Combine(structuralCorpus, "embeddings.txt");
    if (File.Exists(embeddingsPath))
    {
        var exported = Corpus.ReadEmbeddings(embeddingsPath)
            .GroupBy(e => e.Symbol)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .SelectMany(g => g.OrderBy(e => e.Id, StringComparer.Ordinal).Take(20))
            .Take(120)
            .Select(e => (Company: e.Symbol, e.Vector))
            .ToList();
        if (exported.Select(e => e.Company).Distinct().Count() >= 2 && exported.Count >= 6)
        {
            articles = exported;
            dataSource = "exported-corpus (capped at 20/symbol, 120 total)";
        }
    }

    var structural = StructuralInvariance.Run(
        articles,
        thresholds: new[] { 0.60, 0.70, 0.75, 0.80, 0.85, 0.90 },
        stabilitySamples: 50,
        separationPermutations: 200,
        seed: Seed);
    var structuralReport = new
    {
        Mode = "structural-invariance",
        Seed,
        DataSource = dataSource,
        Articles = articles.Count,
        Fingerprint = StructuralInvariance.Fingerprint(structural),
        Battery = structural,
    };
    var structuralJson = JsonSerializer.Serialize(
        structuralReport, new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(structuralOutput, structuralJson);
    Console.WriteLine(structuralJson);
    Console.WriteLine($"\nwritten: {structuralOutput}");
    return 0;
}

var prices = Corpus.ReadPrices(Path.Combine(corpusDir, "prices.csv"));
var embeddings = Corpus.ReadEmbeddings(Path.Combine(corpusDir, "embeddings.txt"));
var window = Corpus.ReadWindow(Path.Combine(corpusDir, "moves_live.json"));

// ---- classic z vs robust (median/MAD) z on the same windows ----
var robustPerSymbol = prices
    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
    .Select(kv => (Symbol: kv.Key, Result: RobustMoveDetection.Compare(kv.Value.OrderBy(p => p.Date).ToList())))
    .ToList();
var robust = new
{
    Seed = (ulong?)null,
    TailAtFlag = RobustMoveDetection.TwoSidedTailAtFlag,
    DaysEvaluated = robustPerSymbol.Sum(x => x.Result.DaysEvaluated),
    ClassicFlags = robustPerSymbol.Sum(x => x.Result.ClassicFlags),
    RobustFlags = robustPerSymbol.Sum(x => x.Result.RobustFlags),
    FlagOverlap = robustPerSymbol.Sum(x => x.Result.FlagOverlap),
    FlagOnlyClassic = robustPerSymbol.Sum(x => x.Result.FlagOnlyClassic),
    FlagOnlyRobust = robustPerSymbol.Sum(x => x.Result.FlagOnlyRobust),
    TopKOverlap = robustPerSymbol.Sum(x => x.Result.TopKOverlap),
    TopKOnlyClassic = robustPerSymbol.Sum(x => x.Result.TopKOnlyClassic),
    TopKOnlyRobust = robustPerSymbol.Sum(x => x.Result.TopKOnlyRobust),
    ExpectedFalsePositives = robustPerSymbol.Sum(x => x.Result.DaysEvaluated) * RobustMoveDetection.TwoSidedTailAtFlag,
    FamilyWiseError = 1 - Math.Pow(1 - RobustMoveDetection.TwoSidedTailAtFlag, robustPerSymbol.Sum(x => x.Result.DaysEvaluated)),
    PerSymbol = robustPerSymbol.Select(x => new
    {
        x.Symbol, x.Result.DaysEvaluated, x.Result.ClassicFlags, x.Result.RobustFlags,
        x.Result.FlagOnlyClassic, x.Result.FlagOnlyRobust, x.Result.TopKOverlap,
    }).ToList(),
};

// ---- regime overlap against i.i.d. and circular-block nulls ----
var regimes = prices.ToDictionary(
    kv => kv.Key,
    kv => RegimeClassifier.Classify(kv.Value.OrderBy(p => p.Date).ToList()));
var regimePairs = new List<(string A, string B, RegimeOverlapResult R)>();
var symbols = regimes.Keys.OrderBy(s => s, StringComparer.Ordinal).ToList();
for (int i = 0; i < symbols.Count; i++)
    for (int j = i + 1; j < symbols.Count; j++)
    {
        var result = RegimeOverlapAnalysis.Compare(regimes[symbols[i]], regimes[symbols[j]], Permutations, Seed);
        if (result.UsableDays >= 30) regimePairs.Add((symbols[i], symbols[j], result));
    }
var regimeSummary = new
{
    Seed,
    Permutations,
    Pairs = regimePairs.Count,
    MedianObservedAgreement = AnalysisMath.Median(regimePairs.Select(p => p.R.ObservedAgreement).ToList()),
    MedianKappa = AnalysisMath.Median(regimePairs.Select(p => p.R.Kappa).ToList()),
    NaiveSignificant = regimePairs.Count(p => p.R.NaivePValue < 0.05),
    BlockSignificant = regimePairs.Count(p => p.R.BlockPValue < 0.05),
    NullsDisagree = regimePairs.Count(p => p.R.NullsDisagree),
    NaiveOnlySignificant = regimePairs.Count(p => p.R.NaivePValue < 0.05 && p.R.BlockPValue >= 0.05),
    BlockOnlySignificant = regimePairs.Count(p => p.R.BlockPValue < 0.05 && p.R.NaivePValue >= 0.05),
    BlockLengthMin = regimePairs.Min(p => p.R.BlockLength),
    BlockLengthMedian = AnalysisMath.Median(regimePairs.Select(p => (double)p.R.BlockLength).ToList()),
    BlockLengthMax = regimePairs.Max(p => p.R.BlockLength),
    Example = regimePairs.OrderByDescending(p => p.R.ObservedAgreement).FirstOrDefault() is var ex && ex.R is not null
        ? new { ex.A, ex.B, ex.R.ObservedAgreement, ex.R.Kappa, ex.R.NaivePValue, ex.R.BlockPValue, ex.R.BlockLength }
        : null,
};

// ---- uncertainty-weight sensitivity over real rolling windows ----
var uncertaintyWindows = UncertaintyWeightSensitivity.RollingInputs(window);
var sensitivity = UncertaintyWeightSensitivity.Run(uncertaintyWindows, latinSamples: 1000, seed: Seed);
var liveComponents = window.Uncertainty?.Components ?? new List<UncertaintyComponent>();
var liveInput = new UncertaintyInput(
    liveComponents.FirstOrDefault(c => c.Name == "evidence-coverage")?.Value ?? 0, true,
    liveComponents.FirstOrDefault(c => c.Name == "evidence-conflict")?.Value ?? 0, true,
    liveComponents.FirstOrDefault(c => c.Name == "market-instability")?.Value ?? 0, true);
var sensitivitySummary = new
{
    Seed,
    LatinSamples = 1000,
    Windows = sensitivity.Windows,
    LiveScore = window.Uncertainty?.Score,
    RecomputedLiveScore = Math.Round(UncertaintyWeightSensitivity.Score(
        liveInput, new[] { UncertaintyWeightSensitivity.CoverageWeight, UncertaintyWeightSensitivity.ConflictWeight, UncertaintyWeightSensitivity.InstabilityWeight }), 1),
    BaselineMedianScore = sensitivity.BaselineMedianScore,
    OneAtATime = sensitivity.OneAtATime.Select(p => new
    {
        p.Label, Spearman = Math.Round(p.Spearman, 4), BandChangeShare = Math.Round(p.BandChangeShare, 4),
    }).ToList(),
    LatinSpearmanMin = sensitivity.LatinSpearmanMin,
    LatinSpearmanMean = sensitivity.LatinSpearmanMean,
    LatinBandChangeShare = sensitivity.LatinBandChangeShare,
    LatinMaxScoreRange = sensitivity.LatinMaxScoreRange,
};

// ---- cosine calibration per representation ----
var articleUnits = embeddings
    .Select(e => (Group: e.Symbol, Vector: AnalysisMath.Unit(e.Vector)))
    .ToList();
var threadUnits = new List<(string Group, double[] Vector)>();
foreach (var group in embeddings.GroupBy(e => e.Symbol).OrderBy(g => g.Key, StringComparer.Ordinal))
{
    var vectors = group.Select(e => e.Vector).ToList();
    var clusters = EmbeddingClustering.Cluster(vectors);
    for (int c = 0; c < clusters.Count; c++)
        threadUnits.Add((group.Key, AnalysisMath.MeanPool(clusters[c].Select(i => vectors[i]).ToList())));
}
var companyHalfUnits = new List<(string Group, double[] Vector)>();
foreach (var group in embeddings.GroupBy(e => e.Symbol).OrderBy(g => g.Key, StringComparer.Ordinal))
{
    var vectors = group.Select(e => e.Vector).ToList();
    if (vectors.Count < 2) continue;
    for (int half = 0; half < 2; half++)
        companyHalfUnits.Add((group.Key, AnalysisMath.MeanPool(
            vectors.Where((_, i) => i % 2 == half).ToList())));
}
var cosineCalibrations = new[]
{
    CosineCalibration.Calibrate("article", articleUnits, 30000, Seed),
    CosineCalibration.Calibrate("thread (0.75 average-linkage)", threadUnits, 30000, Seed),
    CosineCalibration.Calibrate("company-half mean pool", companyHalfUnits, 30000, Seed),
}.Select(c => new
{
    c.Representation, c.Units, c.NullPairs, c.ObservedPairs,
    NullMedian = Math.Round(c.NullMedian, 4), NullP90 = Math.Round(c.NullP90, 4),
    NullP95 = Math.Round(c.NullP95, 4), NullP99 = Math.Round(c.NullP99, 4),
    ObservedMedian = Math.Round(c.ObservedMedian, 4),
    FprAt070 = Math.Round(c.FalsePositiveRateAt070, 4),
    FprAt085 = Math.Round(c.FalsePositiveRateAt085, 4),
    ThresholdAt5Pct = Math.Round(c.ThresholdAtFivePercent, 4),
    GapTo070 = Math.Round(c.GapTo070, 4),
    GapTo085 = Math.Round(c.GapTo085, 4),
    Percentile070 = Math.Round(c.PercentileOf070, 4),
    Percentile085 = Math.Round(c.PercentileOf085, 4),
}).ToList();

// ---- resemblance permutation null + temporal split (diagnostic) ----
var articleResemblanceUnits = embeddings
    .Select(e => new ResemblanceUnit(e.Id, AnalysisMath.Unit(e.Vector), e.Symbol, null))
    .ToList();
var resemblanceNull = ResemblanceCalibration.PermutationNull(
    articleResemblanceUnits, Permutations, Seed, pairSamples: 20000);

// Dated subset: the MSFT window's news articles, each with a real publication
// date and a thread label from the production clustering threshold.
var embeddingById = embeddings.ToDictionary(e => e.Id, e => e.Vector, StringComparer.Ordinal);
var dated = window.EvidenceByDate.Values
    .SelectMany(e => e.News)
    .Where(n => embeddingById.ContainsKey(n.Id))
    .GroupBy(n => n.Id)
    .Select(g => g.First())
    .OrderBy(n => n.PublishedAt)
    .ToList();
var datedVectors = dated.Select(n => embeddingById[n.Id]).ToList();
var datedClusters = EmbeddingClustering.Cluster(datedVectors);
var clusterOf = new Dictionary<string, int>(StringComparer.Ordinal);
for (int c = 0; c < datedClusters.Count; c++)
    foreach (var index in datedClusters[c])
        clusterOf[dated[index].Id] = c;
var temporalUnits = dated
    .Select(n => new ResemblanceUnit(n.Id, AnalysisMath.Unit(embeddingById[n.Id]),
        "t" + clusterOf[n.Id], DateOnly.FromDateTime(n.PublishedAt)))
    .ToList();
var temporalSplit = dated.Count >= 4
    ? ResemblanceCalibration.TemporalSplit(temporalUnits, 0.05, Permutations, Seed)
    : new TemporalSplitResult(0, 0, 0, 0, 0, 0.05);
var resemblance = new
{
    Seed,
    Permutations,
    Null = new
    {
        resemblanceNull.Units, resemblanceNull.PairSamples,
        Percentile070 = Math.Round(resemblanceNull.ThresholdPercentile070, 4),
        Percentile085 = Math.Round(resemblanceNull.ThresholdPercentile085, 4),
        Fpr070 = Math.Round(resemblanceNull.ImpliedFpr070, 4),
        Fpr085 = Math.Round(resemblanceNull.ImpliedFpr085, 4),
        NullMedian = Math.Round(resemblanceNull.NullMedian, 4),
        NullP95 = Math.Round(resemblanceNull.NullP95, 4),
        ObservedMedian = Math.Round(resemblanceNull.ObservedMedian, 4),
    },
    TemporalSplit = new
    {
        temporalSplit.CalibrationUnits, temporalSplit.EvaluationUnits,
        CalibratedThreshold = Math.Round(temporalSplit.CalibratedThreshold, 4),
        CalibrationRate = Math.Round(temporalSplit.CalibrationRate, 4),
        EvaluationRate = Math.Round(temporalSplit.EvaluationRate, 4),
        temporalSplit.TargetRate,
    },
};

var report = new
{
    Corpus = corpusDir,
    Seed,
    GeneratedUtc = "fixed: no clock in the report",
    Prices = new { Symbols = prices.Count, Rows = prices.Sum(p => p.Value.Count) },
    Embeddings = new { Articles = embeddings.Count, Symbols = embeddings.Select(e => e.Symbol).Distinct().Count() },
    Sci008 = robust,
    Sci006 = regimeSummary,
    Sci007 = sensitivitySummary,
    Sci015 = cosineCalibrations,
    Sci002 = resemblance,
};

File.WriteAllText(outputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"\nwritten: {outputPath}");
return 0;

// ---- corpus readers -------------------------------------------------

internal sealed record EmbeddingRow(string Id, string Symbol, float[] Vector);

internal static class Corpus
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Dictionary<string, List<PricePoint>> ReadPrices(string path)
    {
        var bySymbol = new Dictionary<string, List<PricePoint>>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('|');
            if (parts.Length < 3) continue;
            if (!DateOnly.TryParse(parts[1], CultureInfo.InvariantCulture, out var date)) continue;
            if (!decimal.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var close)) continue;
            if (!bySymbol.TryGetValue(parts[0], out var rows))
                bySymbol[parts[0]] = rows = new List<PricePoint>();
            rows.Add(new PricePoint { Date = date, Close = close, High = close, Low = close, Volume = 1 });
        }
        foreach (var rows in bySymbol.Values) rows.Sort((a, b) => a.Date.CompareTo(b.Date));
        return bySymbol;
    }

    public static List<EmbeddingRow> ReadEmbeddings(string path)
    {
        var rows = new List<EmbeddingRow>();
        foreach (var line in File.ReadLines(path))
        {
            var first = line.IndexOf('|');
            var second = first < 0 ? -1 : line.IndexOf('|', first + 1);
            if (second < 0) continue;
            var vector = JsonSerializer.Deserialize<float[]>(line[(second + 1)..]);
            if (vector is { Length: > 0 })
                rows.Add(new EmbeddingRow(line[..first], line[(first + 1)..second], vector));
        }
        return rows;
    }

    public static MovesWindow ReadWindow(string path)
    {
        var text = File.ReadAllText(path);
        var end = text.LastIndexOf('}');
        return JsonSerializer.Deserialize<MovesWindow>(text[..(end + 1)], Json) ?? new MovesWindow();
    }
}
