using System.Globalization;
using System.Text.Json;

namespace StockTimeMachine.Evaluation;

// Research runner for the narrative-pooling study. This project consumes one
// production primitive read-only (EmbeddingClustering for real-corpus thread
// construction); no production project references it, and it is never on the
// request path. Usage:
//   dotnet run --project backend/StockTimeMachine.Evaluation -- [corpusDir] [outJson]
// corpusDir defaults to %TEMP%/opencode when it exists, outJson to
// %TEMP%/pooling-evaluation.json. Flags: --permutations=N --bootstrap=N --seed=N
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--adaptive", StringComparer.Ordinal))
        {
            var adaptiveOut = args
                .Where(a => a.StartsWith("--out=", StringComparison.Ordinal))
                .Select(a => a[6..])
                .FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "adaptive-threshold-evaluation.json");
            var adaptive = AdaptiveThreshold.Run();
            File.WriteAllText(adaptiveOut, JsonSerializer.Serialize(adaptive, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(AdaptiveThreshold.Summary(adaptive));
            Console.WriteLine($"report: {adaptiveOut}");
            return 0;
        }

        if (args.Contains("--clustering", StringComparer.Ordinal))
        {
            var clusteringOut = args
                .Where(a => a.StartsWith("--out=", StringComparison.Ordinal))
                .Select(a => a[6..])
                .FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "clustering-evaluation.json");
            var clustering = ClusteringEvaluation.Run();
            File.WriteAllText(clusteringOut, JsonSerializer.Serialize(clustering, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(ClusteringEvaluation.Summary(clustering));
            Console.WriteLine($"report: {clusteringOut}");
            return 0;
        }

        if (args.Contains("--clustering-real", StringComparer.Ordinal))
        {
            var realOut = args
                .Where(a => a.StartsWith("--out=", StringComparison.Ordinal))
                .Select(a => a[6..])
                .FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "clustering-real-evaluation.json");
            var realCorpusDir = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).FirstOrDefault()
                ?? Path.Combine(Path.GetTempPath(), "opencode");
            var embeddingsPath = Path.Combine(realCorpusDir, "embeddings.txt");
            if (!File.Exists(embeddingsPath))
            {
                Console.Error.WriteLine($"missing embedding export '{embeddingsPath}'");
                return 3;
            }
            var articles = Corpus.ReadEmbeddings(embeddingsPath);
            var real = ClusteringEvaluation.RunReal(articles);
            File.WriteAllText(realOut, JsonSerializer.Serialize(real, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(ClusteringEvaluation.Summary(real));
            Console.WriteLine($"report: {realOut}");
            return 0;
        }

        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var flags = args.Where(a => a.StartsWith("--", StringComparison.Ordinal))
            .Select(a => a[2..].Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

        var defaultCorpus = Path.Combine(Path.GetTempPath(), "opencode");
        var corpusDir = positional.Count > 0
            ? positional[0]
            : Directory.Exists(defaultCorpus) ? defaultCorpus : null;
        var outputPath = positional.Count > 1
            ? positional[1]
            : Path.Combine(Path.GetTempPath(), "pooling-evaluation.json");

        var options = new StudyOptions(
            corpusDir,
            Permutations: IntFlag(flags, "permutations", 99),
            BootstrapResamples: IntFlag(flags, "bootstrap", 200),
            Seed: (ulong)IntFlag(flags, "seed", 20261211));

        Console.WriteLine($"corpus: {corpusDir ?? "(synthetic only)"}");
        Console.WriteLine($"seed: {options.Seed}  permutations: {options.Permutations}  bootstrap: {options.BootstrapResamples}");
        var report = PoolingStudy.Run(options, message => Console.WriteLine($"  {message}"));

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputPath, json);
        Console.WriteLine($"report: {outputPath}");
        PrintSummary(report);
        return 0;
    }

    private static int IntFlag(IReadOnlyDictionary<string, string> flags, string name, int fallback) =>
        flags.TryGetValue(name, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static void PrintSummary(StudyReport report)
    {
        Console.WriteLine();
        Console.WriteLine("ACCURACY (pooled over scenarios)");
        foreach (var row in report.Accuracy.Where(r => r.Scenario == "pooled").OrderByDescending(r => r.Auc ?? 0))
            Console.WriteLine($"  {row.Mechanism,-24} AUC {F(row.Auc)} [{F(row.AucLow)}, {F(row.AucHigh)}]  AP {F(row.AveragePrecision)}  rho {F(row.SpearmanWithTruth)}");

        Console.WriteLine();
        Console.WriteLine("CALIBRATION (permutation null)");
        foreach (var row in report.Calibration.OrderBy(r => r.Brier))
            Console.WriteLine($"  {row.Mechanism,-24} Brier {row.Brier:F3}  ECE {row.Ece:F3}  KS {row.KsDistance:F3} (p {row.KsPValue:F3})  FPR@5% {row.FalsePositiveRate05:P1}  disc {row.Discoveries} (true {row.TrueDiscoveries}, FDR {row.RealizedFdr:P1})  z+ {row.MedianZPositive:F2}  z0 {row.MedianZNull:F2}  degenerate {row.DegenerateNulls}");

        Console.WriteLine();
        Console.WriteLine("INVARIANCE / STABILITY");
        foreach (var row in report.Invariance.OrderBy(r => r.Mechanism, StringComparer.Ordinal))
            Console.WriteLine($"  {row.Mechanism,-24} permΔ {row.PermutationMaxDelta:E1}  splitΔ {row.SplitMergeMedianDelta:F3}  +noiseΔ {row.AppendedNoiseMedianDelta:+0.000;-0.000}  reassignΔ {row.ReassignmentMedianDelta:F3}  weights rho {row.WeightSchemeSpearman:F3}");
        foreach (var row in report.Stability.OrderBy(r => r.Mechanism, StringComparer.Ordinal))
            Console.WriteLine($"  {row.Mechanism,-24} subsample rho {row.SubSampleSpearman:F3}  drop-cluster rho {row.DropClusterSpearman:F3}  reassign rho {row.ReassignSpearman:F3}");

        Console.WriteLine();
        Console.WriteLine("COST (log-log slope over 2..64 clusters)");
        foreach (var row in report.Cost.OrderBy(r => r.LogLogSlope))
            Console.WriteLine($"  {row.Mechanism,-24} slope {row.LogLogSlope:F2}  [{string.Join(", ", row.Points.Select(p => $"{p.Clusters}:{p.Microseconds:F3}us"))}]");

        Console.WriteLine();
        Console.WriteLine("PARAMETER SENSITIVITY");
        foreach (var row in report.Sensitivity.OrderBy(r => r.Mechanism, StringComparer.Ordinal).ThenBy(r => r.Parameter, StringComparer.Ordinal).ThenBy(r => r.Value))
            Console.WriteLine($"  {row.Mechanism,-16} {row.Parameter,-16} {row.Value,5:F2}  AUC {row.PooledAuc:F3}  rho {row.PooledSpearman:F3}  one-match {row.OneMatchingNarrative:F3}  broad {row.BroadVsDistinct:F3}");

        Console.WriteLine();
        Console.WriteLine("RANK STABILITY (bootstrap Kendall tau vs full ranking)");
        foreach (var row in report.RankStability)
            Console.WriteLine($"  {row.Metric,-20} median {row.MedianKendallTau:F3}  p05 {row.P05KendallTau:F3}  ({row.Resamples} resamples)");

        Console.WriteLine();
        Console.WriteLine("EDGE CASES");
        foreach (var group in report.EdgeCases.GroupBy(r => r.Case).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var cells = group.Select(r => $"{r.Mechanism}={r.Overall:F3}");
            Console.WriteLine($"  {group.Key,-34} {string.Join("  ", cells)}");
        }
        foreach (var row in report.Ranks)
            Console.WriteLine($"  rank[{row.Case}] {row.Mechanism,-24} #{row.Rank}/{row.Candidates} (true {row.TrueScore:F3}, best other {row.BestOtherScore:F3})");

        if (report.RealCorpus is not null)
        {
            Console.WriteLine();
            Console.WriteLine($"REAL CORPUS: {report.RealCorpus.Articles} articles, {report.RealCorpus.Symbols} symbols, " +
                              $"{report.RealCorpus.CrossSymbolNearDuplicates} cross-symbol near-duplicates");
            Console.WriteLine($"  clusters: {string.Join(", ", report.RealCorpus.ClusterCounts)}");
            foreach (var row in report.RealData.Where(r => r.Analysis.StartsWith("half-company-auc", StringComparison.Ordinal)).OrderByDescending(r => r.Value))
                Console.WriteLine($"  {row.Mechanism,-24} {row.Analysis,-30} {row.Value:F3} [{row.Low:F3}, {row.High:F3}]");
            foreach (var row in report.RealData.Where(r => r.Analysis.StartsWith("cross-company-median-score", StringComparison.Ordinal)).OrderByDescending(r => r.Value))
                Console.WriteLine($"  {row.Mechanism,-24} {row.Analysis,-30} median {row.Value:F3}  p95 {row.Low:F3}");
            foreach (var row in report.RealData.Where(r => r.Analysis == "subsample-spearman").OrderByDescending(r => r.Value))
                Console.WriteLine($"  {row.Mechanism,-24} subsample rho {row.Value:F3}");
            foreach (var row in report.RealData.Where(r => r.Analysis.Contains("-null-", StringComparison.Ordinal)).OrderBy(r => r.Analysis).ThenBy(r => r.Mechanism, StringComparer.Ordinal))
                Console.WriteLine($"  {row.Mechanism,-24} {row.Analysis,-38} {row.Value:F3}");
        }
    }

    private static string F(double? value) => value.HasValue ? value.Value.ToString("F3", CultureInfo.InvariantCulture) : "n/a";
}
