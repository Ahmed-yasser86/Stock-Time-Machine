using System.Globalization;
using System.Text.Json;

namespace StockTimeMachine.Analysis.EventStudy;

// Command line for the event study:
//   dotnet run --project backend/StockTimeMachine.Analysis -- eventstudy --fixture planted
//   dotnet run --project backend/StockTimeMachine.Analysis -- eventstudy --corpus <dir> [--anchors a.csv] [--scores s.csv] [--market SPY]
public static class EventStudyRunner
{
    private sealed record ReactionCheck(
        string Label,
        int Cases,
        int WithCar,
        double? AucPlaceholderMomentum,
        double MeanCar,
        double MedianCar,
        double SharePositive,
        string Note);

    public static int Run(string[] args)
    {
        var options = ParseOptions(args);
        var seed = UlongOption(options, "seed", 20261211);
        var permutations = IntOption(options, "permutations", 10_000);
        var bootstrap = IntOption(options, "bootstrap", 2_000);
        var studyOptions = EventStudyOptions.Default with
        {
            Seed = seed,
            Permutations = permutations,
            BootstrapResamples = bootstrap,
        };
        var outputPath = options.GetValueOrDefault("out");

        if (options.TryGetValue("fixture", out var fixture))
        {
            var input = fixture switch
            {
                "planted" => SyntheticFixtures.Planted(seed),
                "null" => SyntheticFixtures.Null(seed),
                _ => throw new ArgumentException($"unknown fixture '{fixture}' (expected planted|null)"),
            };
            var report = EventStudyPipeline.Run(input, studyOptions);
            Print(report);
            WriteJson(outputPath, report);
            return 0;
        }

        if (options.TryGetValue("corpus", out var corpusDir))
            return RunCorpus(corpusDir, options, studyOptions, outputPath);

        Console.Error.WriteLine(
            "usage: eventstudy (--fixture planted|null | --corpus <dir>) [--out <json>] " +
            "[--seed N] [--permutations N] [--bootstrap N] " +
            "[--anchors <csv>] [--scores <csv>] [--market <symbol>]");
        return 2;
    }

    private static int RunCorpus(
        string corpusDir,
        IReadOnlyDictionary<string, string> options,
        EventStudyOptions studyOptions,
        string? outputPath)
    {
        var pricesPath = Path.Combine(corpusDir, "prices.csv");
        if (!File.Exists(pricesPath))
        {
            Console.Error.WriteLine($"missing price export '{pricesPath}'");
            return 3;
        }

        var stocks = ReadPrices(pricesPath);
        var first = stocks.Values.Min(s => s.Dates.First());
        var last = stocks.Values.Max(s => s.Dates.Last());

        PriceSeries market;
        string marketSource;
        if (options.TryGetValue("market", out var marketSymbol) && stocks.TryGetValue(marketSymbol, out var explicitMarket))
        {
            market = explicitMarket;
            marketSource = $"{marketSymbol} from the export";
        }
        else
        {
            market = MarketProxy.EqualWeight(stocks.Values);
            marketSource = "equal-weight cross-sectional proxy (SPY absent from the export)";
        }

        IAnchorSource anchorSource = options.TryGetValue("anchors", out var anchorPath)
            ? new CsvAnchorSource(anchorPath)
            : new UnavailableAnchorSource(
                "no anchor export supplied; run the documented EDGAR/SecFilings command and pass --anchors <csv>");
        var anchors = new List<AnchorRecord>();
        var anchorStatus = "";
        foreach (var symbol in stocks.Keys.OrderBy(s => s, StringComparer.Ordinal))
        {
            var loaded = anchorSource.Load(symbol, first, last);
            anchors.AddRange(loaded.Anchors);
            anchorStatus = loaded.Status;
        }

        var scores = options.TryGetValue("scores", out var scoresPath) && File.Exists(scoresPath)
            ? ReadScores(scoresPath)
            : new Dictionary<(string Symbol, DateOnly Date), double>();

        var input = new EventStudyInput("corpus-" + Path.GetFileName(corpusDir.TrimEnd('\\', '/')), market, stocks, anchors, scores, marketSource);
        var report = EventStudyPipeline.Run(input, studyOptions);
        Print(report);
        Console.WriteLine($"anchors.status={anchorStatus}");
        if (scores.Count == 0)
            Console.WriteLine("scores.status=NEEDS-LIVE: no score export supplied; H1 is not computed.");

        var reaction = ReactionCheckRun(corpusDir, market, stocks);
        if (reaction is not null)
        {
            Console.WriteLine(
                $"reaction-check (exploratory, NOT anchored): cases={reaction.Cases} withCar={reaction.WithCar} " +
                $"aucPlaceholderMomentum={(reaction.AucPlaceholderMomentum?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "n/a")} " +
                $"meanCar={reaction.MeanCar.ToString("0.0000", CultureInfo.InvariantCulture)} " +
                $"medianCar={reaction.MedianCar.ToString("0.0000", CultureInfo.InvariantCulture)} " +
                $"sharePositive={reaction.SharePositive.ToString("0.0000", CultureInfo.InvariantCulture)}");
            Console.WriteLine($"reaction.note={reaction.Note}");
        }

        WriteJson(outputPath, new { Anchored = report, AnchorStatus = anchorStatus, Reaction = reaction });
        return 0;
    }

    // The exported corpus has reaction cases but no filing dates or platform
    // scores. This check only exercises alignment and the market model on real
    // prices; the score is a placeholder trailing momentum, so it is not H1.
    private static ReactionCheck? ReactionCheckRun(
        string corpusDir,
        PriceSeries market,
        IReadOnlyDictionary<string, PriceSeries> stocks)
    {
        var path = Path.Combine(corpusDir, "reactions.csv");
        if (!File.Exists(path))
            return null;

        var cases = new Dictionary<string, (string Symbol, DateOnly Peak)>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('|');
            if (parts.Length < 3)
                continue;
            if (!DateOnly.TryParse(parts[2], CultureInfo.InvariantCulture, out var peak))
                continue;
            cases.TryAdd(parts[0], (parts[1], peak));
        }

        var cars = new List<double>();
        var scores = new List<double>();
        var labels = new List<bool>();
        foreach (var (_, value) in cases.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            if (!stocks.TryGetValue(value.Symbol, out var series))
                continue;
            var index = -1;
            for (var i = 0; i < series.Count; i++)
                if (series.Dates[i] >= value.Peak)
                {
                    index = i;
                    break;
                }
            if (index < 6)
                continue;
            var outcome = MarketModelStudy.Car(series, market, index);
            if (!outcome.Included)
                continue;
            cars.Add(outcome.Car);
            labels.Add(outcome.Car > 0);
            scores.Add(series.CloseAt(index) / series.CloseAt(index - 5) - 1);
        }

        var sorted = cars.OrderBy(c => c).ToArray();
        return new ReactionCheck(
            "reaction-cases-exploratory",
            cases.Count,
            cars.Count,
            // Same min-n discipline as the study metrics: with fewer than 20
            // cases an AUC is noise dressed as a number, so it is withheld.
            cars.Count >= 20 ? EventStudyStats.Auc(scores, labels) : null,
            cars.Count == 0 ? 0 : cars.Average(),
            cars.Count == 0 ? 0 : EventStudyStats.Quantile(sorted, 0.5),
            cars.Count == 0 ? 0 : cars.Count(c => c > 0) / (double)cars.Count,
            "Product peak dates, not external anchors; the score is trailing momentum, not the platform score. Not H1/H2.");
    }

    private static Dictionary<string, PriceSeries> ReadPrices(string path)
    {
        var bySymbol = new Dictionary<string, List<(DateOnly Date, double Close)>>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('|');
            if (parts.Length < 3)
                continue;
            if (!DateOnly.TryParse(parts[1], CultureInfo.InvariantCulture, out var date))
                continue;
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var close))
                continue;
            if (!bySymbol.TryGetValue(parts[0], out var rows))
                bySymbol[parts[0]] = rows = new List<(DateOnly, double)>();
            rows.Add((date, close));
        }
        return bySymbol.ToDictionary(
            kv => kv.Key,
            kv => PriceSeries.FromBars(kv.Key, kv.Value),
            StringComparer.Ordinal);
    }

    private static Dictionary<(string Symbol, DateOnly Date), double> ReadScores(string path)
    {
        var scores = new Dictionary<(string, DateOnly), double>();
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('|');
            if (parts.Length < 3)
                continue;
            if (!DateOnly.TryParse(parts[1], CultureInfo.InvariantCulture, out var date))
                continue;
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
                continue;
            scores[(parts[0], date)] = score;
        }
        return scores;
    }

    private static void Print(EventStudyReport report)
    {
        static string F(double value) => value.ToString("0.0000", CultureInfo.InvariantCulture);
        static string N(double? value) => value is { } v ? F(v) : "n/a";

        Console.WriteLine($"label={report.Label}");
        Console.WriteLine($"market={report.MarketSource}");
        Console.WriteLine(
            $"included={report.IncludedEvents} development={report.DevelopmentCount} " +
            $"confirmatory={report.ConfirmatoryCount} split={report.SplitDate}");
        Console.WriteLine(
            $"car.all n={report.CarAll.Count} mean={F(report.CarAll.Mean)} median={F(report.CarAll.Median)} " +
            $"sharePositive={F(report.CarAll.SharePositive)}");
        Console.WriteLine(
            $"car.confirmatory n={report.CarConfirmatory.Count} mean={F(report.CarConfirmatory.Mean)} " +
            $"median={F(report.CarConfirmatory.Median)} sharePositive={F(report.CarConfirmatory.SharePositive)}");
        if (report.Metrics is { } m)
            Console.WriteLine(
                $"metrics n={m.N} positives={m.Positives} prevalence={F(m.Prevalence)} auc={F(m.Auc)} " +
                $"precision@5={N(m.PrecisionAt5)} precision@10={N(m.PrecisionAt10)} spearman={F(m.Spearman)}");
        else
            Console.WriteLine("metrics n/a (AUC undefined: one class or no scored events)");
        if (report.Paired is { } p)
            Console.WriteLine($"paired pairs={p.Pairs} meanDiff={F(p.MeanDifference)} medianDiff={F(p.MedianDifference)} rawP={F(p.RawP)}");
        else
            Console.WriteLine("paired n/a");
        foreach (var test in report.Family)
            Console.WriteLine(
                $"family {test.Name} value={F(test.Value)} rawP={F(test.RawP)} adjustedP={F(test.AdjustedP)} " +
                $"significant={test.Significant.ToString().ToLowerInvariant()}");
        if (report.Bootstrap is { } b)
            Console.WriteLine(
                $"bootstrap auc=[{N(b.AucLow)}, {N(b.AucHigh)}] p@5=[{N(b.Precision5Low)}, {N(b.Precision5High)}] " +
                $"p@10=[{N(b.Precision10Low)}, {N(b.Precision10High)}] spearman=[{N(b.SpearmanLow)}, {N(b.SpearmanHigh)}] " +
                $"paired=[{N(b.PairedLow)}, {N(b.PairedHigh)}]");
        Console.WriteLine("exclusions=" + (report.Exclusions.Count == 0
            ? "none"
            : string.Join(", ", report.Exclusions.Select(kv => $"{kv.Key}:{kv.Value}"))));
        foreach (var limitation in report.Limitations)
            Console.WriteLine($"limitation={limitation}");
        Console.WriteLine($"seed={report.Seed} permutations={report.Permutations} bootstrap={report.BootstrapResamples}");
    }

    private static void WriteJson(string? path, object value)
    {
        if (path is null)
            return;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"written={path}");
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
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
        options.TryGetValue(key, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static ulong UlongOption(IReadOnlyDictionary<string, string> options, string key, ulong fallback) =>
        options.TryGetValue(key, out var value) && ulong.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
}
