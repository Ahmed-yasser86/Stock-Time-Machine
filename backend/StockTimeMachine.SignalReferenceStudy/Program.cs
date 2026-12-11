using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace StockTimeMachine.SignalReferenceStudy;

// Offline reference-labeling harness. It reads a frozen corpus snapshot,
// asks one model several independent reviewers to judge dated events against
// a study-owned rubric, and measures inter-reviewer reliability. It never
// references the production signal evaluator, its thresholds, or its outputs.
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            Usage();
            return 2;
        }
        try
        {
            switch (args[0])
            {
                case "probe":
                    return await ProbeAsync();
                case "select":
                    return Select(args);
                case "package":
                    return Package(args);
                case "run":
                    return await RunAsync(args);
                default:
                    Usage();
                    return 2;
            }
        }
        catch (Exception ex) when (ex is CorpusFormatException or ArgumentException or IOException)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static void Usage() =>
        Console.Error.WriteLine(
            "usage:\n" +
            "  probe\n" +
            "  select  --corpus <snapshot.json> [--seed 20261211] [--events 30]\n" +
            "  package --corpus <snapshot.json> --unit <event#signal>\n" +
            "  run     --corpus <snapshot.json> --out <dir> [--seed 20261211] [--events 30]");

    private static async Task<int> ProbeAsync()
    {
        var gemini = BuildGemini();
        if (!gemini.IsEnabled)
        {
            Console.Error.WriteLine("Gemini:ApiKey is not configured.");
            return 3;
        }
        var reply = await gemini.GenerateJsonAsync(
            "Return exactly this JSON and nothing else: {\"ok\": true}");
        Console.WriteLine(reply ?? "<null>");
        return reply is null ? 4 : 0;
    }

    private static int Select(string[] args)
    {
        var options = ParseOptions(args);
        var corpus = Required(options, "corpus");
        var seed = IntOption(options, "seed", 20261211);
        var events = IntOption(options, "events", StudyOptions.HardEventCap);
        var units = EventSelector.Select(CorpusLoader.Load(File.ReadAllText(corpus)), events, seed);
        foreach (var unit in units)
            Console.WriteLine(unit.UnitId);
        Console.Error.WriteLine($"{units.Count} unit(s), seed {seed}");
        return 0;
    }

    private static int Package(string[] args)
    {
        var options = ParseOptions(args);
        var corpus = CorpusLoader.Load(File.ReadAllText(Required(options, "corpus")));
        var unitId = Required(options, "unit");
        var unit = corpus
            .SelectMany(e => e.Signals.Select(s => new StudyUnit($"{e.Id}#{s}", e, s)))
            .FirstOrDefault(u => string.Equals(u.UnitId, unitId, StringComparison.Ordinal))
            ?? throw new ArgumentException($"unit '{unitId}' not found");
        Console.WriteLine(EventPackageBuilder.Build(unit).ToPromptText());
        return 0;
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var options = ParseOptions(args);
        var corpusPath = Required(options, "corpus");
        var outDir = options.GetValueOrDefault("out") ?? "artifacts/sci005/run";
        var seed = IntOption(options, "seed", 20261211);
        var maxEvents = IntOption(options, "events", StudyOptions.HardEventCap);

        var corpus = CorpusLoader.Load(File.ReadAllText(corpusPath));
        var units = EventSelector.Select(corpus, maxEvents, seed);

        var gemini = BuildGemini();
        if (!gemini.IsEnabled)
        {
            Console.Error.WriteLine("Gemini:ApiKey is not configured.");
            return 3;
        }

        Directory.CreateDirectory(outDir);
        var model = new CachingStudyModel(
            new GeminiStudyModel(gemini), Path.Combine(outDir, "cache"), Rubric.Version);
        var runner = new StudyRunner(model, new StudyOptions(seed, maxEvents));
        var run = await runner.RunAsync(units);
        var analysis = PilotAnalysisCalculator.Compute(run);

        File.WriteAllText(Path.Combine(outDir, "units.jsonl"), PilotReport.UnitsJsonLines(run) + Environment.NewLine);
        File.WriteAllText(
            Path.Combine(outDir, "analysis.json"),
            JsonSerializer.Serialize(analysis, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(
            Path.Combine(outDir, "pilot-report.md"),
            PilotReport.Render(analysis, run, seed, maxEvents, model.ModelId));

        Console.WriteLine(
            $"units={analysis.Units} labels={analysis.ReviewerLabels} " +
            $"alpha={analysis.KrippendorffAlpha:0.0000} gate={(analysis.GatePassed ? "PASS" : "FAIL")} " +
            $"unresolved={analysis.Unresolved} calls={analysis.Calls} cacheHits={analysis.CacheHits} " +
            $"estCost=${analysis.EstimatedCostUsd:0.0000}");
        return 0;
    }

    private static IGeminiClient BuildGemini()
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddUserSecrets(typeof(Program).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();
        var options = new GeminiOptions
        {
            ApiKey = config["Gemini:ApiKey"] ?? "",
            SummaryModel = config["Gemini:SummaryModel"] ?? "gemini-3.5-flash-lite",
            EmbeddingModel = config["Gemini:EmbeddingModel"] ?? "gemini-embedding-2-preview",
        };
        var loggerFactory = LoggerFactory.Create(builder =>
            builder.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning));
        return new GeminiClient(
            new HttpClient(), loggerFactory.CreateLogger<GeminiClient>(), config, Options.Create(options));
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"unexpected argument '{args[i]}'");
            var key = args[i][2..];
            var value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[++i]
                : "true";
            options[key] = value;
        }
        return options;
    }

    private static string Required(IReadOnlyDictionary<string, string> options, string key) =>
        options.TryGetValue(key, out var value) ? value : throw new ArgumentException($"--{key} is required");

    private static int IntOption(IReadOnlyDictionary<string, string> options, string key, int fallback) =>
        options.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;
}
