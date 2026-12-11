using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StockTimeMachine.AttributionStudy;

// CLI surface for the hybrid human-validation tooling. It is read-only with
// respect to the registry: it consumes an exported snapshot and writes only
// gitignored artifacts. No production path is called and no database is opened.
public static class HybridProgram
{
    public static int Plan(string[] args) => Guard(() => Export(args, writePacket: false));

    public static int Packet(string[] args) => Guard(() => Export(args, writePacket: true));

    public static int Agreement(string[] args) => Guard(() => AgreementCore(args));

    private static int Guard(Func<int> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static int Export(string[] args, bool writePacket)
    {
        var options = Options(args);
        if (!options.TryGetValue("registry", out var registryPath))
        {
            Console.Error.WriteLine(
                "--registry <export.json> is required. Export it read-only first: " +
                "powershell -ExecutionPolicy Bypass -File scripts/export-reference-corpus.ps1 " +
                "-Output artifacts/hybrid/registry.json");
            return 2;
        }
        var outDir = options.GetValueOrDefault("out") ?? "artifacts/hybrid";
        var target = IntOption(options, "target", 100);
        var seed = options.GetValueOrDefault("seed") ?? "hybrid-v1";

        var cases = RegistrySnapshot.Load(registryPath);
        var indexPath = options.GetValueOrDefault("case-index")
                        ?? Path.Combine("artifacts", "hybrid-owner", "case-index.json");
        var index = File.Exists(indexPath)
            ? CaseIndex.Parse(File.ReadAllText(indexPath))
            : CaseIndex.CreateNew();
        var population = ReviewPacketExporter.BuildPopulation(cases, index);
        var plan = SamplingPlan.Build(population, target);
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "sampling-plan.md"), plan.Describe());

        // The case index is owner-only: it maps the opaque ids back to registry
        // ids and holds the salt. It is written outside the packet directory by
        // default and must never be shipped with the packet.
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(indexPath)) ?? ".");
        File.WriteAllText(indexPath, index.ToJson());

        if (!writePacket)
        {
            Console.WriteLine($"plan: {population.Count} pre-event items, target {target} -> {outDir}");
            return 0;
        }

        var packet = ReviewPacketExporter.Build(cases, target, seed, index);
        File.WriteAllText(Path.Combine(outDir, "review-packet.csv"), packet.ToCsv());
        File.WriteAllText(Path.Combine(outDir, "review-packet.md"), packet.ToMarkdown());
        File.WriteAllText(Path.Combine(outDir, "review-packet.json"), packet.ToJson());
        Console.WriteLine($"packet: {packet.Items.Count} of {population.Count} items (seed {seed}) -> {outDir}");
        return 0;
    }

    public static async Task<int> PreAnnotateAsync(string[] args)
    {
        try
        {
            return await PreAnnotateCoreAsync(args);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static async Task<int> PreAnnotateCoreAsync(string[] args)
    {
        var options = Options(args);
        if (!options.TryGetValue("packet", out var packetPath))
        {
            Console.Error.WriteLine("--packet <review-packet.json> is required");
            return 2;
        }
        var packet = ReviewPacket.ParseJson(File.ReadAllText(packetPath));
        var outDir = options.GetValueOrDefault("out") ?? "artifacts/hybrid";
        Directory.CreateDirectory(outDir);

        PreAnnotationValidation validation;
        if (options.TryGetValue("annotations", out var annotationsPath))
        {
            PreAnnotationSchema.TryParse(File.ReadAllText(annotationsPath), packet.Items, out validation);
        }
        else
        {
            var gemini = Program.BuildGemini();
            if (!gemini.IsEnabled)
            {
                Console.Error.WriteLine(
                    "AI pre-annotation is NEEDS-LIVE: Gemini:ApiKey is not configured, so no model call is made. " +
                    "Validate a stored answer with --annotations <json>, or configure the key and rerun.");
                return 3;
            }
            var model = new CachingAttributionModel(
                new GeminiAttributionModel(gemini),
                Path.Combine(outDir, "cache"),
                PreAnnotationSchema.PromptVersion);
            var budget = new CallBudget(IntOption(options, "max-calls", 40));
            validation = await PreAnnotationRunner.RunAsync(packet.Items, model, budget);
        }

        File.WriteAllText(
            Path.Combine(outDir, "preannotation-validation.json"),
            JsonSerializer.Serialize(
                new
                {
                    valid = validation.IsValid,
                    errors = validation.Errors,
                    annotations = validation.Annotations.Select(a => new
                    {
                        item_id = a.ItemId,
                        label = a.Label.ToString().ToLowerInvariant(),
                        confidence = a.Confidence,
                        evidence = a.Evidence,
                        rationale = a.Rationale,
                    }),
                },
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        File.WriteAllText(
            Path.Combine(outDir, "human-queue.csv"),
            QueueCsv(PreAnnotationQueue.Prioritize(packet.Items, validation.Annotations)));
        Console.WriteLine(
            $"pre-annotation: valid={validation.IsValid} errors={validation.Errors.Count} -> {outDir}");
        return validation.IsValid ? 0 : 3;
    }

    private static int AgreementCore(string[] args)
    {
        var options = Options(args);
        if (!options.TryGetValue("labels", out var labelsPath))
        {
            Console.Error.WriteLine("--labels <labels.json> is required (array of units, each an array of coder labels)");
            return 2;
        }
        var report = HybridAgreement.Analyze(LabelFile.Parse(File.ReadAllText(labelsPath)));
        var outDir = options.GetValueOrDefault("out") ?? "artifacts/hybrid";
        Directory.CreateDirectory(outDir);
        File.WriteAllText(
            Path.Combine(outDir, "agreement-report.json"),
            JsonSerializer.Serialize(
                new
                {
                    units = report.Units,
                    coders = report.Coders,
                    ratings = report.Ratings,
                    missing_labels = report.MissingLabels,
                    observed_agreement = report.ObservedAgreement,
                    chance_agreement = report.ChanceAgreement,
                    krippendorff_alpha = report.KrippendorffAlpha,
                    gwet_ac1 = report.GwetAc1,
                    prevalence = report.Prevalence,
                    unanimous_wilson_low = report.UnanimousWilson.Low,
                    unanimous_wilson_high = report.UnanimousWilson.High,
                    shared_model_family_limitation = report.SharedModelFamilyLimitation,
                    validity_status = report.ValidityStatus,
                    notes = report.Notes,
                },
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        File.WriteAllText(Path.Combine(outDir, "agreement-report.md"), AgreementMarkdown(report));
        Console.WriteLine(
            $"agreement: units={report.Units} alpha={Number(report.KrippendorffAlpha)} " +
            $"ac1={Number(report.GwetAc1)} -> {outDir}");
        return 0;
    }

    private static string QueueCsv(IReadOnlyList<PrioritizedItem> queue)
    {
        var sb = new StringBuilder();
        sb.AppendLine(
            "priority,item_id,symbol,cluster_id,title,preannotation_label," +
            "preannotation_confidence,preannotation_rationale");
        foreach (var entry in queue)
        {
            sb.AppendLine(string.Join(",",
                entry.Priority.ToString(CultureInfo.InvariantCulture),
                Csv(entry.Item.ItemId),
                Csv(entry.Item.Symbol),
                Csv(entry.Item.ClusterId),
                Csv(entry.Item.Title),
                Csv(entry.Annotation?.Label.ToString().ToLowerInvariant() ?? ""),
                entry.Annotation is null
                    ? ""
                    : entry.Annotation.Confidence.ToString("0.000", CultureInfo.InvariantCulture),
                Csv(entry.Annotation?.Rationale ?? "")));
        }
        return sb.ToString();
    }

    private static string AgreementMarkdown(AgreementReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Hybrid attribution agreement report");
        sb.AppendLine();
        sb.AppendLine("Agreement is reliability, not validity. It says whether the coders agree, never whether they are right.");
        sb.AppendLine();
        sb.AppendLine("| quantity | value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| units (>= 2 labels) | {report.Units} |");
        sb.AppendLine($"| coders (max per unit) | {report.Coders} |");
        sb.AppendLine($"| ratings | {report.Ratings} |");
        sb.AppendLine($"| missing labels | {report.MissingLabels} |");
        sb.AppendLine($"| observed agreement | {Number(report.ObservedAgreement)} |");
        sb.AppendLine($"| chance agreement (AC1 term) | {Number(report.ChanceAgreement)} |");
        sb.AppendLine($"| Krippendorff alpha (nominal) | {Number(report.KrippendorffAlpha)} |");
        sb.AppendLine($"| Gwet AC1 | {Number(report.GwetAc1)} |");
        sb.AppendLine(
            $"| unanimous units [Wilson] | {Percent(report.UnanimousWilson.Low)}, " +
            $"{Percent(report.UnanimousWilson.High)} |");
        sb.AppendLine();
        sb.AppendLine("## Prevalence");
        sb.AppendLine();
        sb.AppendLine("| label | share of ratings |");
        sb.AppendLine("|---|---|");
        foreach (var (label, share) in report.Prevalence)
            sb.AppendLine($"| {label} | {Percent(share)} |");
        sb.AppendLine();
        sb.AppendLine("## Validity");
        sb.AppendLine();
        sb.AppendLine(report.ValidityStatus);
        sb.AppendLine();
        sb.AppendLine(report.SharedModelFamilyLimitation
            ? "Shared-model-family limitation: the automated coders are not independent agents, so agreement is not independent evidence."
            : "");
        sb.AppendLine();
        sb.AppendLine("## Notes");
        sb.AppendLine();
        foreach (var note in report.Notes)
            sb.AppendLine("- " + note);
        return sb.ToString().TrimEnd();
    }

    private static Dictionary<string, string> Options(string[] args)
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

    private static string Csv(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
            ? value
            : "\"" + value.Replace("\"", "\"\"") + "\"";

    private static string Number(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("0.0000", CultureInfo.InvariantCulture);

    private static string Percent(double value) =>
        double.IsNaN(value) ? "n/a" : (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}
