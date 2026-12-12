using System.Globalization;
using System.Text.Json;

namespace StockTimeMachine.RealBenchmark;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
        {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }

        var command = args[0];
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var argument in args.Skip(1).Where(a => a.StartsWith("--", StringComparison.Ordinal)))
        {
            var parts = argument[2..].Split('=', 2);
            flags[parts[0]] = parts.Length == 2 ? parts[1] : "true";
        }
        var root = flags.TryGetValue("root", out var explicitRoot)
            ? Path.GetFullPath(explicitRoot)
            : FindRepoRoot(Directory.GetCurrentDirectory());
        var artifacts = Path.GetFullPath(Path.Combine(root, Flag(flags, "artifacts", "artifacts/benchmark")));
        var options = new BenchmarkOptions(
            artifacts,
            IntFlag(flags, "bootstrap", 500),
            (ulong)IntFlag(flags, "seed", 20261211),
            !flags.ContainsKey("no-identity"));

        switch (command)
        {
            case "prepare":
                Prepare(root, artifacts, IntFlag(flags, "edt-max", 500), IntFlag(flags, "cap", 30));
                return 0;
            case "rebuild":
                Rebuild(artifacts, IntFlag(flags, "cap", 30));
                return 0;
            case "metadata":
                Metadata(artifacts);
                return 0;
            case "embed":
                await Embed(root, artifacts, flags);
                return 0;
            case "evaluate":
                Evaluate(options);
                return 0;
            case "all":
                Prepare(root, artifacts, IntFlag(flags, "edt-max", 500), IntFlag(flags, "cap", 30));
                await Embed(root, artifacts, flags);
                Evaluate(options);
                return 0;
            default:
                Console.Error.WriteLine($"unknown command '{command}'");
                PrintUsage();
                return 2;
        }
    }

    private static void PrintUsage() => Console.WriteLine(
        "usage: dotnet run --project backend/StockTimeMachine.RealBenchmark -- <prepare|rebuild|metadata|embed|evaluate|all> [flags]\n" +
        "  --root=DIR        repository root (default: discovered from the working directory)\n" +
        "  --artifacts=DIR   output directory (default artifacts/benchmark)\n" +
        "  --edt-max=N       EDT articles to sample (default 500)\n" +
        "  --cap=N           max pairs per (dataset, category, split) cell (default 30)\n" +
        "  --bootstrap=N     bootstrap resamples (default 500)\n" +
        "  --seed=N          deterministic seed (default 20261211)\n" +
        "  --max-chunks=N    embedding chunk cap (default 2500)\n" +
        "  --batch-size=N    chunks per batchEmbedContents request (default 16)\n" +
        "  --delay-ms=N      spacing between embedding requests (default 500)\n" +
        "  --wait-for-quota  sleep once for the server-stated quota reset instead of failing\n" +
        "  --only-dataset=N  embed only SENTiVENT or EDT\n" +
        "  --no-identity     skip the half-company identity diagnostic");

    private static void Prepare(string root, string artifacts, int edtMax, int cap)
    {
        var raw = Path.Combine(artifacts, "raw");
        var sentivent = SentiventLoader.LoadDirectory(Path.Combine(raw, "sentivent_unified_document"));
        var edtAll = new List<BenchArticle>();
        foreach (var file in new[] { "train.txt", "dev.txt" })
        {
            var path = Path.Combine(raw, "edt_event_detection", file);
            if (File.Exists(path)) edtAll.AddRange(EdtLoader.LoadFile(path));
        }
        var mapped = edtAll.Where(a => a.Company.Length > 0 && a.Events.Count > 0).ToList();
        int perType = Math.Max(1, (int)Math.Ceiling(edtMax / 11.0));
        var edt = mapped
            .GroupBy(a => a.Types.FirstOrDefault() ?? "none")
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .SelectMany(g => g
                .OrderBy(a => UnitBuilder.Hash8(a.Id), StringComparer.Ordinal)
                .Take(perType))
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToList();

        var articles = sentivent.Concat(edt).OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
        var duplicates = DuplicateIndex.Build(articles);
        var duplicateGroups = duplicates.Groups.Where(g => g.Count() > 1).ToList();
        Console.WriteLine($"text duplicate groups: {duplicateGroups.Count} covering {duplicateGroups.Sum(g => g.Count())} articles");
        var units = UnitBuilder.Build(articles);
        var articleById = articles.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var pairs = PairSampler.Build(units, articleById, duplicates, cap);

        Persistence.WriteJsonl(Path.Combine(artifacts, "articles.jsonl"), articles);
        Persistence.WriteJsonl(Path.Combine(artifacts, "units.jsonl"), units);
        Persistence.WriteJsonl(Path.Combine(artifacts, "pairs.jsonl"), pairs);

        var manifest = new BenchmarkManifest(
            DateTime.UtcNow.ToString("o"),
            new List<DatasetRecord>
            {
                new("SENTiVENT", "GillesJacobs/sentivent (HF), unified document view, accessed 2026-12-11",
                    "CC-BY-4.0", "https://huggingface.co/datasets/GillesJacobs/sentivent",
                    "Expert human event/subtype/participant and implicit-sentiment annotations.",
                    sentivent.Count, sentivent.Count, sentivent.Select(a => a.Company).Distinct().Count(),
                    units.Count(u => u.Dataset == SentiventLoader.DatasetName), sentivent.Count(a => a.Date is not null),
                    "No publication date in the released view; time-disjoint evaluation not possible for this source."),
                new("EDT", "Trade the Event (ACL 2021 Findings), HF mirror agungpambudi/corporate-event-detection, accessed 2026-12-11",
                    "Not declared (no LICENSE in the original repository or HF card); local research use only",
                    "https://huggingface.co/datasets/agungpambudi/corporate-event-detection",
                    "Human token-level corporate-event annotations (two annotators, adjudicated).",
                    edtAll.Count, edt.Count, edt.Select(a => a.Company).Distinct().Count(),
                    units.Count(u => u.Dataset == EdtLoader.DatasetName), edt.Count(a => a.Date is not null),
                    "Ticker and date are regex-derived from text, not human labels; multi-company releases use the first ticker."),
            },
            articles.Count, units.Count, pairs.Count,
            pairs.GroupBy(p => p.Category.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            pairs.GroupBy(p => p.CompanySplit).ToDictionary(g => g.Key, g => g.Count()),
            "20261211",
            "Prepared by StockTimeMachine.RealBenchmark. Pair labels derive from human annotations and text duplicates only.");

        Persistence.WriteJson(Path.Combine(artifacts, "manifest.json"), manifest);
        Console.WriteLine($"SENTiVENT: {sentivent.Count} articles, {sentivent.Select(a => a.Company).Distinct().Count()} companies, {sentivent.Count(a => a.Date is not null)} dated");
        Console.WriteLine($"EDT: {edtAll.Count} documents acquired, {mapped.Count} ticker-mapped, {edt.Count} sampled, {edt.Count(a => a.Date is not null)} dated");
        Console.WriteLine($"units: {units.Count}  pairs: {pairs.Count}");
        foreach (var group in pairs.GroupBy(p => p.Category).OrderBy(g => g.Key))
            Console.WriteLine($"  {group.Key,-22} {group.Count()}");
        Console.WriteLine($"wrote {artifacts}");
    }

    // Re-derive units and pairs from the already-acquired articles (no new
    // download or embedding). Used when the unit definition changes.
    private static void Rebuild(string artifacts, int cap)
    {
        var articles = Persistence.ReadJsonl<BenchArticle>(Path.Combine(artifacts, "articles.jsonl"));
        var duplicates = DuplicateIndex.Build(articles);
        var duplicateGroups = duplicates.Groups.Where(g => g.Count() > 1).ToList();
        Console.WriteLine($"text duplicate groups: {duplicateGroups.Count} covering {duplicateGroups.Sum(g => g.Count())} articles");
        var units = UnitBuilder.Build(articles);
        var articleById = articles.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var pairs = PairSampler.Build(units, articleById, duplicates, cap);
        Persistence.WriteJsonl(Path.Combine(artifacts, "units.jsonl"), units);
        Persistence.WriteJsonl(Path.Combine(artifacts, "pairs.jsonl"), pairs);
        var manifestPath = Path.Combine(artifacts, "manifest.json");
        var manifest = Persistence.ReadJson<BenchmarkManifest>(manifestPath);
        if (manifest is not null)
            Persistence.WriteJson(manifestPath, manifest with
            {
                // Keep each dataset's unit count in step with the total; a
                // Rebuild used to update only the top-level fields.
                Datasets = manifest.Datasets
                    .Select(d => d with { Units = units.Count(u => u.Dataset == d.Name) })
                    .ToList(),
                Units = units.Count,
                Pairs = pairs.Count,
                PairsByCategory = pairs.GroupBy(p => p.Category.ToString()).ToDictionary(g => g.Key, g => g.Count()),
                PairsBySplit = pairs.GroupBy(p => p.CompanySplit).ToDictionary(g => g.Key, g => g.Count()),
            });
        Console.WriteLine($"units: {units.Count}  pairs: {pairs.Count}");
        foreach (var group in pairs.GroupBy(p => p.Category).OrderBy(g => g.Key))
            Console.WriteLine($"  {group.Key,-22} {group.Count()}");
    }

    // Records the factual embedding metadata that is recoverable from the
    // artifacts (model, dimensions, batch, date, article and chunk counts)
    // instead of citing numbers that only existed in a console log.
    private static void Metadata(string artifacts)
    {
        var articles = Persistence.ReadJsonl<BenchArticle>(Path.Combine(artifacts, "articles.jsonl"));
        var store = new ArticleEmbeddingStore(Path.Combine(artifacts, "embeddings.tsv"));
        var embedded = articles.Where(a => store.Contains(a.Id)).ToList();
        var dimensions = embedded.Count == 0 ? 0 : store[embedded[0].Id].Length;
        long chunks = embedded.Sum(a => (long)Math.Ceiling(a.Text.Length / 1000.0));
        var tokens = embedded.Sum(a => a.Text.Length / 4.0);
        var model = "gemini-embedding-2-preview";
        var cachePath = Path.Combine(artifacts, "embedding-cache.jsonl");
        if (File.Exists(cachePath))
        {
            foreach (var line in File.ReadLines(cachePath).Take(1))
            {
                using var document = JsonDocument.Parse(line);
                model = document.RootElement.GetProperty("m").GetString() ?? model;
            }
        }
        var stats = new EmbeddingRunStats(
            model,
            "gemini-embedding-2-preview routes to gemini-embedding-2 from 2026-11-06 (same embedding space)",
            chunks, 0, 0, tokens, tokens / 1_000_000 * 0.20, store.Count,
            File.GetLastWriteTimeUtc(Path.Combine(artifacts, "embeddings.tsv")).ToString("o"),
            dimensions, 1,
            "Recorded from artifacts after the fact. Requests and cache hits were not persisted before this fix and are 0 = not recorded. Chunks are 1000-character chunks of the embedded article text, tokens are chars/4, cost is the published $0.20/M estimate. Batch 1 because the completed requests used embedContent; the batch path was never exercised before quota exhaustion.");
        Persistence.WriteJson(Path.Combine(artifacts, "embedding-run.json"), stats);
        Console.WriteLine($"recorded {store.Count} articles, {dimensions} dimensions, {chunks} chunks, ~{tokens:F0} tokens, model {model}");
    }

    private static async Task Embed(string root, string artifacts, IReadOnlyDictionary<string, string> flags)
    {
        var articles = Persistence.ReadJsonl<BenchArticle>(Path.Combine(artifacts, "articles.jsonl"));
        var store = new ArticleEmbeddingStore(Path.Combine(artifacts, "embeddings.tsv"));
        // Priority: SENTiVENT first (richest human annotations, multi-article
        // company sets), then EDT companies with the most articles, so a quota
        // stop leaves the most informative subset embedded.
        var companyCount = articles
            .GroupBy(a => a.Dataset + "|" + a.Company)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var onlyDataset = Flag(flags, "only-dataset", "");
        var missing = articles
            .Where(a => !store.Contains(a.Id))
            .Where(a => onlyDataset.Length == 0 || a.Dataset == onlyDataset)
            .OrderBy(a => a.Dataset == SentiventLoader.DatasetName ? 0 : 1)
            .ThenByDescending(a => companyCount[a.Dataset + "|" + a.Company])
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList();
        var apiKey = ApiKey(root);
        var model = Environment.GetEnvironmentVariable("GEMINI_EMBEDDING_MODEL") ?? "gemini-embedding-2-preview";
        Console.WriteLine($"articles {articles.Count}, already embedded {articles.Count - missing.Count}, to embed {missing.Count}");
        Console.WriteLine($"model {model}, batch {IntFlag(flags, "batch-size", 16)}, chunks cap {IntFlag(flags, "max-chunks", 2500)}");

        using var embedder = new GeminiEmbedder(
            apiKey, model, Path.Combine(artifacts, "embedding-cache.jsonl"),
            IntFlag(flags, "delay-ms", 500), IntFlag(flags, "max-chunks", 2500),
            IntFlag(flags, "batch-size", 16), flags.ContainsKey("wait-for-quota"));
        int done = 0;
        var total = missing.Count;
        foreach (var article in missing)
        {
            var vector = await embedder.EmbedAsync(article.Text);
            store.Add(article.Id, vector);
            done++;
            if (done % 10 == 0 || done == total)
                Console.WriteLine($"  embedded {done}/{total} ({embedder.Requests} requests, {embedder.CacheHits} cache hits, ~{embedder.EstimatedTokens:F0} tokens)");
        }

        var dimensions = store.Count == 0 ? 0 : store.All.Values.First().Length;
        var stats = new EmbeddingRunStats(
            model, "gemini-embedding-2-preview routes to gemini-embedding-2 from 2026-11-06 (same embedding space)",
            embedder.Chunks, embedder.Requests, embedder.CacheHits,
            embedder.EstimatedTokens, embedder.EstimatedUsd, store.Count, DateTime.UtcNow.ToString("o"),
            dimensions, IntFlag(flags, "batch-size", 16), "counters and cost from this process only");
        Persistence.WriteJson(Path.Combine(artifacts, "embedding-run.json"), stats);
        store.ExportCorpus(
            Path.Combine(artifacts, "embeddings.txt"),
            articles.ToDictionary(a => a.Id, a => a.Company, StringComparer.Ordinal));
        Console.WriteLine($"embedded {store.Count} articles; chunks {embedder.Chunks}, requests {embedder.Requests}, cache hits {embedder.CacheHits}, tokens ~{embedder.EstimatedTokens:F0}, cost ~${embedder.EstimatedUsd:F4}");
    }

    private static void Evaluate(BenchmarkOptions options)
    {
        var report = BenchmarkRunner.Run(options, message => Console.WriteLine($"  {message}"));
        Persistence.WriteJson(Path.Combine(options.ArtifactsDir, "report.json"), report);
        Console.WriteLine();
        Console.WriteLine("UNIT PAIRS (test, non-duplicate)");
        foreach (var row in report.Metrics.Where(r => r.Level != "company").OrderBy(r => r.Dataset).ThenBy(r => r.Level).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Level,-7} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {(double.IsNaN(row.Auc) ? "n/a" : row.Auc.ToString("F3", CultureInfo.InvariantCulture))} [{F(row.AucLow)}, {F(row.AucHigh)}]  AP {F(row.AveragePrecision)}  F1 {F(row.F1)} @ {F(row.Threshold)}");
        Console.WriteLine();
        Console.WriteLine("COMPANY PAIRS (test)");
        foreach (var row in report.Metrics.Where(r => r.Level == "company").OrderBy(r => r.Dataset).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {(double.IsNaN(row.Auc) ? "n/a" : row.Auc.ToString("F3", CultureInfo.InvariantCulture))} [{F(row.AucLow)}, {F(row.AucHigh)}]  AP {F(row.AveragePrecision)}  rho {F(row.SpearmanGrade)}");
        Console.WriteLine();
        Console.WriteLine("DUPLICATE SENSITIVITY");
        foreach (var row in report.Duplicates.Where(r => r.DuplicatePairs > 0).OrderBy(r => r.Dataset).ThenBy(r => r.Mechanism))
            Console.WriteLine($"  {row.Dataset,-9} {row.Mechanism,-26} dup {row.DuplicatePairs,3}  AUC all {F(row.AucAll)} without {F(row.AucWithoutDuplicates)} delta {F(row.Delta)}  dup score {F(row.MeanDuplicateScore)} vs equiv {F(row.MeanEquivalentNonDuplicateScore)}");
        Console.WriteLine();
        Console.WriteLine("SQRT VS ARTICLE WEIGHTING (BBM)");
        foreach (var row in report.Weighting)
            Console.WriteLine($"  {row.Dataset,-9} rho {F(row.SpearmanArticlesVsSqrt)}  AUC articles {F(row.AucArticles)} sqrt {F(row.AucSqrt)} delta {F(row.DeltaAuc)}");
        Console.WriteLine();
        Console.WriteLine("IDENTITY DIAGNOSTIC (half-company, expected to saturate)");
        foreach (var row in report.IdentityDiagnostic.OrderBy(r => r.Dataset).ThenBy(r => r.Mechanism))
            Console.WriteLine($"  {row.Dataset,-9} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {F(row.Auc)}");
        Console.WriteLine();
        Console.WriteLine("report: " + Path.Combine(options.ArtifactsDir, "report.json"));
    }

    private static string F(double value) => double.IsNaN(value) ? "n/a" : value.ToString("F3", CultureInfo.InvariantCulture);

    private static string ApiKey(string root)
    {
        var environment = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (!string.IsNullOrEmpty(environment)) return environment;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var ids = new List<string>();
        var project = Path.Combine(root, "backend", "StockTimeMachine.Web", "StockTimeMachine.Web.csproj");
        if (File.Exists(project))
        {
            var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(project), "<UserSecretsId>([^<]+)</UserSecretsId>");
            if (match.Success) ids.Add(match.Groups[1].Value.Trim());
        }
        var explicitId = Environment.GetEnvironmentVariable("GEMINI_USER_SECRETS_ID");
        if (!string.IsNullOrEmpty(explicitId)) ids.Add(explicitId);
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            var path = Path.Combine(appData, "Microsoft", "UserSecrets", id, "secrets.json");
            if (!File.Exists(path)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("Gemini:ApiKey", out var key))
            {
                var value = key.GetString();
                if (!string.IsNullOrEmpty(value)) return value;
            }
        }
        throw new InvalidOperationException("Gemini API key not found: set GEMINI_API_KEY or the Web project's user secret Gemini:ApiKey");
    }

    private static string FindRepoRoot(string start)
    {
        foreach (var origin in new[] { start, AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(origin);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "backend", "StockTimeMachine.Web", "StockTimeMachine.Web.csproj")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        return start;
    }

    private static string Flag(IReadOnlyDictionary<string, string> flags, string name, string fallback) =>
        flags.TryGetValue(name, out var value) ? value : fallback;

    private static int IntFlag(IReadOnlyDictionary<string, string> flags, string name, int fallback) =>
        flags.TryGetValue(name, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
}
