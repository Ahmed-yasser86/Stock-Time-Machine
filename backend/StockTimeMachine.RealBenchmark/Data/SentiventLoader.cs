using System.Text.Json;

namespace StockTimeMachine.RealBenchmark;

// Reads SENTiVENT's expert-annotated unified document view. The release has no
// explicit ticker column, so the company is recovered from the stable id
// prefix used by the corpus (aal00 -> AAL, f01 -> F, ...). Every prefix is
// listed here and an unknown prefix is an error, not a guess.
public static class SentiventLoader
{
    public const string DatasetName = "SENTiVENT";

    private static readonly Dictionary<string, string> CompanyByPrefix = new(StringComparer.Ordinal)
    {
        ["aal"] = "AAL", ["aapl"] = "AAPL", ["abbv"] = "ABBV", ["amd"] = "AMD",
        ["amzn"] = "AMZN", ["ba"] = "BA", ["bac"] = "BAC", ["celg"] = "CELG",
        ["chk"] = "CHK", ["cmg"] = "CMG", ["cost"] = "COST", ["cvx"] = "CVX",
        ["dis"] = "DIS", ["duk"] = "DUK", ["f"] = "F", ["fb"] = "FB",
        ["fox"] = "FOX", ["ge"] = "GE", ["gm"] = "GM", ["goog"] = "GOOG",
        ["gs"] = "GS", ["jnj"] = "JNJ", ["kmi"] = "KMI", ["msft"] = "MSFT",
        ["nem"] = "NEM", ["nflx"] = "NFLX", ["pg"] = "PG", ["t"] = "T",
        ["wfc"] = "WFC", ["wmt"] = "WMT",
    };

    public static BenchArticle ParseLine(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        var id = root.GetProperty("id").GetString() ?? throw new InvalidDataException("SENTiVENT row without id");
        var text = root.GetProperty("text").GetString() ?? "";
        var split = root.GetProperty("split").GetString() ?? "";
        var company = CompanyFor(id);

        var events = new List<HumanEvent>();
        if (root.TryGetProperty("annotations", out var annotations))
        {
            foreach (var annotation in annotations.EnumerateArray())
            {
                if (!annotation.TryGetProperty("kind", out var kind) || kind.GetString() != "event") continue;
                var type = annotation.TryGetProperty("event_type", out var t) ? t.GetString() ?? "" : "";
                var subtype = annotation.TryGetProperty("event_subtype", out var s) ? s.GetString() ?? "" : "";
                var polarity = annotation.TryGetProperty("scoped_polarity", out var p)
                    ? p.GetString() ?? ""
                    : annotation.TryGetProperty("polarity", out var p2) ? p2.GetString() ?? "" : "";
                events.Add(new HumanEvent(type, subtype, polarity));
            }
        }

        return new BenchArticle(
            id, DatasetName, company, TextSignals.ExtractDate(text), text, events, split);
    }

    public static string CompanyFor(string id)
    {
        var prefix = new string(id.TakeWhile(c => !char.IsDigit(c)).ToArray());
        if (CompanyByPrefix.TryGetValue(prefix, out var company)) return company;
        throw new InvalidDataException($"SENTiVENT id '{id}' has unmapped company prefix '{prefix}'");
    }

    public static IReadOnlyList<BenchArticle> LoadDirectory(string directory)
    {
        var articles = new List<BenchArticle>();
        foreach (var split in new[] { "train", "validation", "test" })
        {
            var path = Path.Combine(directory, $"{split}.jsonl");
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadLines(path))
            {
                if (line.Trim().Length == 0) continue;
                articles.Add(ParseLine(line));
            }
        }
        return articles;
    }

    public static IReadOnlyDictionary<string, string> CompanyMap => CompanyByPrefix;
}
