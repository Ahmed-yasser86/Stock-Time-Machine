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
        var artifacts = ResolveArtifacts(
            root,
            flags.TryGetValue("artifacts", out var explicitArtifacts) ? explicitArtifacts : null,
            Environment.GetEnvironmentVariable("STM_BENCHMARK_ARTIFACTS"));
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
                return await Embed(root, artifacts, flags);
            case "evaluate":
                Evaluate(options);
                return 0;
            case "all":
                Prepare(root, artifacts, IntFlag(flags, "edt-max", 500), IntFlag(flags, "cap", 30));
                var status = await Embed(root, artifacts, flags);
                if (status != 0) return status;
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
        "  --artifacts=DIR   output directory (default artifacts/benchmark, or $STM_BENCHMARK_ARTIFACTS)\n" +
        "  --edt-max=N       EDT articles to sample (default 500)\n" +
        "  --cap=N           max pairs per (dataset, category, split) cell (default 30)\n" +
        "  --bootstrap=N     bootstrap resamples (default 500)\n" +
        "  --seed=N          deterministic seed (default 20261211)\n" +
        "  --max-chunks=N    embedding chunk cap (default 2500)\n" +
        "  --batch-size=N    chunks per batchEmbedContents request (default 16)\n" +
        "  --resume          keep retrying transient/quota failures with backoff until done or the cost cap is hit\n" +
        "  --rate=N          embedding requests per minute (minimum interval = 60/N seconds; default 120 = 500ms)\n" +
        "  --min-interval-ms=N  minimum interval between request starts (used when --rate is absent; --delay-ms is an alias)\n" +
        "  --tpm=N           tokens per minute budget (default 30000, mirrors the gemini-embed policy)\n" +
        "  --requests-per-day=N  daily request budget (default 1000)\n" +
        "  --retry-max-s=N   cap on an honoured server Retry-After (default 90; backoff ladder 90/120/180)\n" +
        "  --attempts-before-daily=N  multi-hour 429s before assuming the daily quota is exhausted (default 20)\n" +
        "  --max-cost-usd=X  hard spend cap for this run (default 0.15 at $0.20/M tokens)\n" +
        "  --wait-for-quota  legacy: sleep once for the server-stated quota reset instead of failing\n" +
        "  --only-dataset=N  embed only SENTiVENT or EDT\n" +
        "  --no-identity     skip the half-company identity diagnostic");

    private static void Prepare(string root, string artifacts, int edtMax, int cap)
    {
        var raw = Path.Combine(artifacts, "raw");
        var sentivent = SentiventLoader.LoadDirectory(Path.Combine(raw, "sentivent_unified_document"));
        var sentifmDirectory = Path.Combine(raw, "sentifm", "bratannotationfiles");
        var sentifm = SentifmLoader.LoadDirectory(sentifmDirectory);
        var sentifmAcquired = Directory.Exists(sentifmDirectory)
            ? Directory.EnumerateFiles(sentifmDirectory, "*.txt").Count()
            : 0;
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

        var articles = sentivent.Concat(sentifm).Concat(edt).OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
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
                new("SENTiFM", "SentiFM company-specific economic news event dataset (OSF enu2k), brat annotation files, accessed 2026-12-12",
                    "Not declared (the OSF node license is null); local research use only",
                    "https://osf.io/enu2k/",
                    "Expert human company, event and event-attribute annotations on English economic news (2004-2013 in the released files; the paper describes 2004-2014).",
                    sentifmAcquired, sentifm.Count, sentifm.Select(a => a.Company).Distinct().Count(),
                    units.Count(u => u.Dataset == SentifmLoader.DatasetName), sentifm.Count(a => a.Date is not null),
                    "Company is the human is_about_company subject; date comes from the corpus file name; documents without a company relation are excluded."),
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
        Console.WriteLine($"SENTiFM: {sentifmAcquired} documents acquired, {sentifm.Count} with a company subject, {sentifm.Select(a => a.Company).Distinct().Count()} companies, {sentifm.Count(a => a.Date is not null)} dated");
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

    // Resumable embedding: every successful chunk is cached by content hash and
    // every article is persisted to embeddings.tsv before the next request, so a
    // restart (or a new process after a quota wait) never re-spends quota.
    // --resume retries 429/quota/5xx with strict pacing, Retry-After and
    // exponential backoff until the sample is embedded or the cost cap is hit.
    private static async Task<int> Embed(string root, string artifacts, IReadOnlyDictionary<string, string> flags)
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
            // Company-level sources first (SENTiVENT, then SENTiFM), the
            // event-level EDT sample last, so a quota stop leaves the
            // company-level comparison complete.
            .OrderBy(a => a.Dataset switch
            {
                var d when d == SentiventLoader.DatasetName => 0,
                var d when d == SentifmLoader.DatasetName => 1,
                _ => 2,
            })
            .ThenByDescending(a => companyCount[a.Dataset + "|" + a.Company])
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList();
        var apiKey = ApiKey(root);
        var model = Environment.GetEnvironmentVariable("GEMINI_EMBEDDING_MODEL") ?? "gemini-embedding-2-preview";
        var interval = flags.ContainsKey("rate")
            ? RateLimitPolicy.IntervalForRate(IntFlag(flags, "rate", 120))
            : TimeSpan.FromMilliseconds(IntFlag(flags, "min-interval-ms", IntFlag(flags, "delay-ms", 500)));
        var resume = flags.ContainsKey("resume");
        var policy = new RateLimitPolicy
        {
            MinInterval = interval,
            MaxRetries = resume ? int.MaxValue : flags.ContainsKey("wait-for-quota") ? 1 : 0,
            MaxHonoredRetryAfter = TimeSpan.FromSeconds(IntFlag(flags, "retry-max-s", 90)),
            AttemptsBeforeDailyWait = IntFlag(flags, "attempts-before-daily", 20),
            TokensPerMinute = IntFlag(flags, "tpm", 30_000),
            RequestsPerDay = IntFlag(flags, "requests-per-day", 1_000),
        };
        var budget = new CostBudget(
            flags.TryGetValue("max-cost-usd", out var capText)
                && double.TryParse(capText, NumberStyles.Float, CultureInfo.InvariantCulture, out var cap)
                ? cap : 0.15,
            0.20);
        Console.WriteLine($"articles {articles.Count}, already embedded {articles.Count - missing.Count}, to embed {missing.Count}");
        Console.WriteLine($"model {model}, batch {IntFlag(flags, "batch-size", 16)}, chunks cap {IntFlag(flags, "max-chunks", 2500)}, " +
            $"min interval {interval.TotalMilliseconds:F0}ms, resume {resume}, cost cap ${budget.CapUsd:F2}");

        using var embedder = new GeminiEmbedder(
            apiKey, model, Path.Combine(artifacts, "embedding-cache.jsonl"),
            policy, IntFlag(flags, "max-chunks", 2500), IntFlag(flags, "batch-size", 16), budget);
        var status = 0;
        var note = $"wall 0s; tpm {policy.TokensPerMinute:F0}; requests/day {policy.RequestsPerDay}; counters and cost from this process only";
        try
        {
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
        }
        catch (CostCapExceededException exception)
        {
            Console.WriteLine($"stopped at the cost cap: {exception.Message}");
            note = "stopped at the cost cap; " + note;
            status = 3;
        }
        catch (QuotaExhaustedException exception)
        {
            Console.WriteLine($"stopped by quota: {exception.Message}");
            note = "stopped by quota; " + note;
            status = 4;
        }

        var dimensions = store.Count == 0 ? 0 : store.All.Values.First().Length;
        var stats = new EmbeddingRunStats(
            model, "gemini-embedding-2-preview routes to gemini-embedding-2 from 2026-11-06 (same embedding space)",
            embedder.Chunks, embedder.Requests, embedder.CacheHits,
            embedder.EstimatedTokens, embedder.EstimatedUsd, store.Count, DateTime.UtcNow.ToString("o"),
            dimensions, IntFlag(flags, "batch-size", 16),
            $"wall {embedder.WallTime.TotalSeconds:F0}s; tpm {policy.TokensPerMinute:F0}; requests/day {policy.RequestsPerDay}; {note}");
        Persistence.WriteJson(Path.Combine(artifacts, "embedding-run.json"), stats);
        store.ExportCorpus(
            Path.Combine(artifacts, "embeddings.txt"),
            articles.ToDictionary(a => a.Id, a => a.Company, StringComparer.Ordinal));
        Console.WriteLine($"embedded {store.Count} articles; chunks {embedder.Chunks}, requests {embedder.Requests}, cache hits {embedder.CacheHits}, tokens ~{embedder.EstimatedTokens:F0}, cost ~${embedder.EstimatedUsd:F4}, wall {embedder.WallTime.TotalMinutes:F1} min");
        return status;
    }

    private static void Evaluate(BenchmarkOptions options)
    {
        var report = BenchmarkRunner.Run(options, message => Console.WriteLine($"  {message}"));
        Persistence.WriteJson(Path.Combine(options.ArtifactsDir, "report.json"), report);
        Console.WriteLine();
        Console.WriteLine("DATASET COMPOSITION (measured from the prepared articles)");
        foreach (var row in report.Composition ?? Array.Empty<CompositionRow>())
            Console.WriteLine($"  {row.Dataset,-9} articles {row.Articles,4} companies {row.Companies,3} single-article {row.SingleArticleCompanies,3}  median/company {row.MedianArticlesPerCompany,4:F0} max {row.MaxArticlesPerCompany,3}  types {row.EventTypes,2} subtypes {row.EventSubtypes,2}  events/article {row.MeanEventsPerArticle,5:F2}  chars {row.MeanTextChars,6:F0}  dated {row.DatedArticles,4}");
        Console.WriteLine();
        Console.WriteLine("UNIT PAIRS (test, non-duplicate)");
        foreach (var row in report.Metrics.Where(r => r.Level != "company").OrderBy(r => r.Dataset).ThenBy(r => r.Level).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Level,-7} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3} eff {row.EffectiveN,4:F0}  AUC {(double.IsNaN(row.Auc) ? "n/a" : row.Auc.ToString("F3", CultureInfo.InvariantCulture))} [{F(row.AucLow)}, {F(row.AucHigh)}]  AP {F(row.AveragePrecision)}  F1 {F(row.F1)} @ {F(row.Threshold)}");
        Console.WriteLine();
        Console.WriteLine("COMPANY PAIRS (test, company-cluster bootstrap)");
        foreach (var row in report.Metrics.Where(r => r.Level == "company").OrderBy(r => r.Dataset).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3} clusters/eff-n {row.EffectiveN,4:F0}  AUC {(double.IsNaN(row.Auc) ? "n/a" : row.Auc.ToString("F3", CultureInfo.InvariantCulture))} [{F(row.AucLow)}, {F(row.AucHigh)}]  AP {F(row.AveragePrecision)}  rho {F(row.SpearmanGrade)}");
        Console.WriteLine();
        Console.WriteLine("DUPLICATE SENSITIVITY");
        foreach (var row in report.Duplicates.Where(r => r.DuplicatePairs > 0).OrderBy(r => r.Dataset).ThenBy(r => r.Mechanism))
            Console.WriteLine($"  {row.Dataset,-9} {row.Mechanism,-26} dup {row.DuplicatePairs,3}  AUC all {F(row.AucAll)} without {F(row.AucWithoutDuplicates)} delta {F(row.Delta)}  dup score {F(row.MeanDuplicateScore)} vs equiv {F(row.MeanEquivalentNonDuplicateScore)}");
        Console.WriteLine();
        Console.WriteLine("SQRT VS ARTICLE WEIGHTING (BBM)");
        foreach (var row in report.Weighting)
            Console.WriteLine($"  {row.Dataset,-9} rho {F(row.SpearmanArticlesVsSqrt)}  AUC articles {F(row.AucArticles)} sqrt {F(row.AucSqrt)} delta {F(row.DeltaAuc)}");
        Console.WriteLine();
        Console.WriteLine("WEIGHTING EVIDENCE (company-level BBM; cluster bootstrap)");
        foreach (var row in (report.WeightingComparison ?? Array.Empty<WeightingComparisonRow>())
                     .OrderBy(r => r.Dataset).ThenBy(r => r.Scope))
            Console.WriteLine($"  {row.Dataset,-9} {row.Scope,-19} n {row.Pairs,4} pos {row.Positives,3} cls {row.Clusters,3}  " +
                $"AUC articles {F(row.AucArticles)} [{F(row.AucArticlesLow)}, {F(row.AucArticlesHigh)}]  sqrt {F(row.AucSqrt)} [{F(row.AucSqrtLow)}, {F(row.AucSqrtHigh)}]  equal {F(row.AucEqual)} [{F(row.AucEqualLow)}, {F(row.AucEqualHigh)}]  " +
                $"dSqrt {F(row.DeltaSqrt)} [{F(row.DeltaSqrtLow)}, {F(row.DeltaSqrtHigh)}]{(row.SqrtSignificant ? "*" : " ")}  dEqual {F(row.DeltaEqual)} [{F(row.DeltaEqualLow)}, {F(row.DeltaEqualHigh)}]{(row.EqualSignificant ? "*" : " ")}  rho {F(row.SpearmanArticlesVsSqrt)}/{F(row.SpearmanArticlesVsEqual)}");
        Console.WriteLine();
        Console.WriteLine("DUPLICATE INJECTION (BBM; inflation = after - before)");
        foreach (var row in (report.DuplicateInjection ?? Array.Empty<DuplicateInjectionRow>())
                     .OrderBy(r => r.Dataset).ThenBy(r => r.Experiment).ThenBy(r => r.Scheme))
            Console.WriteLine($"  {row.Dataset,-9} {row.Experiment,-19} {row.Scheme,-14} n {row.Pairs,4} pos {row.Positives,3}  " +
                $"inflate pos {F(row.MeanInflationPositive)} neg {F(row.MeanInflationNegative)} |d| {F(row.MeanAbsInflation)}  rho {F(row.SpearmanWithBaseline)}  AUC {F(row.AucBaseline)} -> {F(row.AucWithInjected)}");
        Console.WriteLine();
        Console.WriteLine("BBM ABLATIONS (company pairs; paired cluster bootstrap vs production BBM)");
        foreach (var row in (report.BbmAblations ?? Array.Empty<BbmAblationRow>())
                     .OrderBy(r => r.Dataset).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Variant,-24} n {row.Pairs,4} pos {row.Positives,3} cls {row.Clusters,3}  " +
                $"AUC {F(row.Auc)} [{F(row.AucLow)}, {F(row.AucHigh)}]  d {F(row.DeltaVsBaseline)} [{F(row.DeltaLow)}, {F(row.DeltaHigh)}]{(row.Significant ? "*" : " ")}  rho {F(row.SpearmanVsBaseline)}");
        Console.WriteLine();
        Console.WriteLine("PAIRED CONTRASTS (company-cluster bootstrap; * = 95% interval excludes 0)");
        foreach (var row in report.Power
                     .Where(r => r.Level.StartsWith("company", StringComparison.Ordinal))
                     .OrderBy(r => r.Dataset).ThenBy(r => r.Level).ThenBy(r => r.Contrast))
            Console.WriteLine($"  {row.Dataset,-9} {row.Level,-13} {row.Contrast,-50} n {row.Pairs,4}  {F(row.AucA)} vs {F(row.AucB)}  diff {F(row.AucDiff)} [{F(row.AucDiffLow)}, {F(row.AucDiffHigh)}]{(row.Significant ? " *" : "  ")}  rel {(double.IsNaN(row.RelativeDiff) ? "n/a" : row.RelativeDiff.ToString("+0.0%;-0.0%;0.0%", CultureInfo.InvariantCulture))}  SE {F(row.SeDiff)}  MDD {F(row.MinimumDetectableDiff)}  res {row.Resamples}");
        Console.WriteLine();
        Console.WriteLine("UNIT-LEVEL PAIRED CONTRASTS (unit-company-all, company-cluster bootstrap; * = 95% interval excludes 0)");
        foreach (var row in report.Power
                     .Where(r => r.Level == "unit-company-all")
                     .OrderBy(r => r.Dataset).ThenBy(r => r.Contrast))
            Console.WriteLine($"  {row.Dataset,-9} {row.Contrast,-50} n {row.Pairs,4}  {F(row.AucA)} vs {F(row.AucB)}  diff {F(row.AucDiff)} [{F(row.AucDiffLow)}, {F(row.AucDiffHigh)}]{(row.Significant ? " *" : "  ")}  SE {F(row.SeDiff)}");
        Console.WriteLine();
        Console.WriteLine("JACKKNIFE BY COMPANY (contrast after removing every pair touching one company)");
        foreach (var row in report.Jackknife ?? Array.Empty<JackknifeRow>())
            Console.WriteLine($"  {row.Dataset,-9} {row.Contrast,-50} full {F(row.FullDiff)}  range [{F(row.MinDiff)}, {F(row.MaxDiff)}]  sign flips {row.SignFlips}/{row.Companies}  most {row.MostInfluentialCompany} {F(row.MostInfluentialDiff)}");
        Console.WriteLine();
        Console.WriteLine("SIZE-CONTROLLED COMPANY PAIRS (average AUC over 20 capped subsamples)");
        foreach (var row in (report.SizeControlled ?? Array.Empty<SizeControlledRow>()).OrderBy(r => r.Dataset).ThenBy(r => r.Cap).ThenByDescending(r => r.MeanAuc))
            Console.WriteLine($"  {row.Dataset,-9} cap {row.Cap,2} {row.Mechanism,-26} AUC {F(row.MeanAuc)} sd {F(row.SdAuc)}  vs BBM {F(row.DeltaVsBbm)}");
        Console.WriteLine();
        Console.WriteLine("ARTICLE-COUNT STRATA (company pairs by size ratio)");
        foreach (var row in (report.ArticleCountStrata ?? Array.Empty<ArticleCountStratumRow>()).OrderBy(r => r.Dataset).ThenBy(r => r.Stratum).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Stratum,-9} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {F(row.Auc)}  articles {row.MeanMinArticles:F1}-{row.MeanMaxArticles:F1}");
        Console.WriteLine();
        Console.WriteLine("LABEL SENSITIVITY (company-level AUC under alternative human-label definitions)");
        foreach (var row in (report.LabelSensitivity ?? Array.Empty<LabelSensitivityRow>()).OrderBy(r => r.Dataset).ThenBy(r => r.Definition).ThenBy(r => r.Rank))
            Console.WriteLine($"  {row.Dataset,-9} {row.Definition,-20} #{row.Rank} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {F(row.Auc)}");
        Console.WriteLine();
        Console.WriteLine("NARRATIVE CATEGORY (company pairs by event-type vocabulary overlap)");
        foreach (var row in (report.NarrativeCategories ?? Array.Empty<NarrativeCategoryRow>()).OrderBy(r => r.Dataset).ThenBy(r => r.Category).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Category,-16} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {F(row.Auc)}");
        Console.WriteLine();
        Console.WriteLine("TEMPORAL DISTANCE (dated company pairs; median-year distance)");
        foreach (var row in (report.Temporal ?? Array.Empty<TemporalRow>()).OrderBy(r => r.Dataset).ThenBy(r => r.Bucket).ThenByDescending(r => r.Auc))
            Console.WriteLine($"  {row.Dataset,-9} {row.Bucket,-10} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {F(row.Auc)}  mean score {F(row.MeanScore)}");
        Console.WriteLine();
        Console.WriteLine("EMBEDDING NOISE (cosine of duplicate texts; a difference below the spread is not interpretable)");
        foreach (var row in report.EmbeddingNoise ?? Array.Empty<EmbeddingNoiseRow>())
            Console.WriteLine($"  {row.Dataset,-9} duplicate groups {row.DuplicateGroups} comparisons {row.Comparisons}  mean cosine {F(row.MeanCosine)}  min {F(row.MinCosine)}");
        Console.WriteLine();
        Console.WriteLine("IDENTITY DIAGNOSTIC (half-company, expected to saturate)");
        foreach (var row in report.IdentityDiagnostic.OrderBy(r => r.Dataset).ThenBy(r => r.Mechanism))
            Console.WriteLine($"  {row.Dataset,-9} {row.Mechanism,-26} n {row.Pairs,4} pos {row.Positives,3}  AUC {F(row.Auc)}");
        Console.WriteLine();
        Console.WriteLine("report: " + Path.Combine(options.ArtifactsDir, "report.json"));
    }

    private static string F(double value) => double.IsNaN(value) ? "n/a" : value.ToString("F3", CultureInfo.InvariantCulture);

    // The embedding cache is expensive; it must survive a deleted worktree.
    // An explicit --artifacts wins, then the shared-location environment
    // variable, then the repository-local default.
    internal static string ResolveArtifacts(string root, string? explicitPath, string? environment)
    {
        var configured = !string.IsNullOrWhiteSpace(explicitPath)
            ? explicitPath
            : !string.IsNullOrWhiteSpace(environment) ? environment : "artifacts/benchmark";
        return Path.GetFullPath(Path.Combine(root, configured));
    }

    private static string ApiKey(string root)
    {
        // Gemini__ApiKey is the ASP.NET Core configuration form of Gemini:ApiKey
        // and is how a caller injects a key at run time without persisting it.
        var environment = Environment.GetEnvironmentVariable("Gemini__ApiKey")
            ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY");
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
