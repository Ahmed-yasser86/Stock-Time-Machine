using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace StockTimeMachine.AttributionStudy;

// Isolated, offline-by-default attribution evaluation. It reads a controlled
// fixture corpus with fixture-defined ground truth, scores representation,
// retrieval and reasoning conditions separately, and never references the
// production attribution path, its prompts, thresholds or schemas.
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
                case "fixtures":
                    return Fixtures();
                case "probe":
                    return await ProbeAsync();
                case "run":
                    return await RunAsync(args);
                case "plan":
                    return HybridProgram.Plan(args);
                case "packet":
                    return HybridProgram.Packet(args);
                case "preannotate":
                    return await HybridProgram.PreAnnotateAsync(args);
                case "agreement":
                    return HybridProgram.Agreement(args);
                default:
                    Usage();
                    return 2;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or FormatException or JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static void Usage() =>
        Console.Error.WriteLine(
            "usage:\n" +
            "  fixtures\n" +
            "  probe\n" +
            "  run --out <dir> [--prereg PREREGISTRATION.md] [--pilot 1|0] [--max-calls 40] [--pilot-stories 12]\n" +
            "  plan --registry <export.json> [--out <dir>] [--target 100]\n" +
            "  packet --registry <export.json> [--out <dir>] [--target 100] [--seed hybrid-v1]\n" +
            "  preannotate --packet <review-packet.json> [--annotations <json>] [--out <dir>] [--max-calls 40]\n" +
            "  agreement --labels <labels.json> [--out <dir>]");

    private static int Fixtures()
    {
        var corpus = FixtureCorpus.All;
        Console.WriteLine($"stories={corpus.Count} documents={corpus.Sum(s => s.Documents.Count)}");
        foreach (var group in corpus.GroupBy(s => s.Stratum).OrderBy(g => g.Key))
            Console.WriteLine($"  {group.Key,-32} {group.Count(),2} stories  {group.Sum(s => s.Documents.Count),3} documents");
        return 0;
    }

    private static async Task<int> ProbeAsync()
    {
        var gemini = BuildGemini();
        if (!gemini.IsEnabled)
        {
            Console.Error.WriteLine("Gemini:ApiKey is not configured.");
            return 3;
        }
        var reply = await gemini.GenerateJsonAsync("Return exactly this JSON and nothing else: {\"ok\": true}");
        Console.WriteLine(reply ?? "<no reply>");
        return reply is null ? 4 : 0;
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var options = ParseOptions(args);
        var outDir = options.GetValueOrDefault("out") ?? "artifacts/attribution/run";
        var preregPath = options.GetValueOrDefault("prereg") ?? "PREREGISTRATION.md";
        if (!File.Exists(preregPath))
        {
            Console.Error.WriteLine(
                $"pre-registration file '{preregPath}' is required before a run; the endpoint must be frozen first.");
            return 3;
        }
        var preregHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(preregPath))).ToLowerInvariant();

        var corpus = FixtureCorpus.All;
        var runner = new AttributionRunner();
        var results = new List<ArmResult>();

        foreach (var arm in Arms.Deterministic())
            results.Add(runner.RunDeterministic(arm, corpus));

        // Exploratory sensitivity, not a pre-registered arm: at R0/R1 the only
        // tie-break among same-day versions is an arbitrary document-id order.
        // Reversing it shows how much of the R0 result that convention drives.
        results.Add(runner.RunDeterministic(
            new ArmDefinition("sens-R0-Q1-reverse-id", RepresentationLevel.R0CurrentPackage,
                RetrievalLevel.Q1FullCandidateSet, ReasoningMode.Deterministic),
            corpus,
            new RuleAttributor(new RuleOptions(ReverseIdTieBreak: true))));

        var pilot = new List<ModelPilotOutcome>();
        var modelLive = false;
        string? modelId = null;

        var wantPilot = !options.TryGetValue("pilot", out var pilotOption) ||
                        !string.Equals(pilotOption, "0", StringComparison.Ordinal);
        if (wantPilot)
        {
            var gemini = BuildGemini();
            modelId = gemini.SummaryModel;
            if (!gemini.IsEnabled)
            {
                Console.Error.WriteLine("Gemini:ApiKey is not configured; model arms NEEDS-LIVE.");
            }
            else
            {
                var probe = await gemini.GenerateJsonAsync("Return exactly this JSON and nothing else: {\"ok\": true}");
                if (probe is null)
                {
                    Console.Error.WriteLine("Gemini probe failed (network or quota); model arms NEEDS-LIVE.");
                }
                else
                {
                    modelLive = true;
                    Directory.CreateDirectory(outDir);
                    var model = new CachingAttributionModel(
                        new GeminiAttributionModel(gemini),
                        Path.Combine(outDir, "cache"),
                        PromptBuilder.Version);
                    var budget = new CallBudget(IntOption(options, "max-calls", 40));
                    var stories = PilotSelection.Select(corpus, IntOption(options, "pilot-stories", 12));
                    foreach (var arm in Arms.Model())
                    {
                        if (budget.Exhausted)
                            break;
                        pilot.Add(await runner.RunModelAsync(arm, stories, model, budget));
                    }
                    results.AddRange(pilot.Select(p => p.Arm));
                }
            }
        }

        var metrics = results.Select(r => r.Compute()).ToList();
        var byId = metrics.ToDictionary(m => m.ArmId, StringComparer.Ordinal);
        var effects = Analysis.Compute(byId);
        var tables = ReportWriter.Write(
            metrics, results, pilot, effects, preregHash, modelId, modelLive,
            DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture));

        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "results-tables.md"), tables);
        File.WriteAllText(
            Path.Combine(outDir, "run-metadata.txt"),
            $"preregistration={preregPath}\nsha256={preregHash}\nmodel={modelId ?? "none"}\nmodel_live={modelLive}\n" +
            $"calls={pilot.Sum(p => p.Calls)}\ncost_usd={pilot.Sum(p => p.EstimatedCostUsd).ToString("0.0000", CultureInfo.InvariantCulture)}\n");

        foreach (var m in metrics)
        {
            Console.WriteLine(
                $"{m.ArmId,-14} originClaims={m.All.Claims,2} coverage={Pct(m.All.Coverage),6} " +
                $"FDR={Pct(m.All.Fdr),6} F1(knowable)={F(m.Knowable.F1),5} " +
                $"repubF1={F(m.Republication.F1),5} ampF1={F(m.Amplification.F1),5} indF1={F(m.Independent.F1),5}");
        }
        Console.WriteLine($"bottleneck (pre-registered rule): {Analysis.Verdict(effects)}");
        Console.WriteLine($"model arms: {(modelLive ? "ran" : "NEEDS-LIVE")}  calls={pilot.Sum(p => p.Calls)}  " +
                          $"estCost=${pilot.Sum(p => p.EstimatedCostUsd).ToString("0.0000", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"tables written to {Path.Combine(outDir, "results-tables.md")}");
        return 0;
    }

    internal static IGeminiClient BuildGemini()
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

    private static int IntOption(IReadOnlyDictionary<string, string> options, string key, int fallback) =>
        options.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;

    private static string Pct(double value) =>
        double.IsNaN(value) ? "n/a" : (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string F(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("0.000", CultureInfo.InvariantCulture);
}
