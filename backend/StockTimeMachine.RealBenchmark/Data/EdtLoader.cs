using System.Text.RegularExpressions;

namespace StockTimeMachine.RealBenchmark;

// Reads the EDT corporate-event corpus (Trade the Event, ACL 2021 Findings),
// distributed as one token/tag per line and a blank line between documents.
// Event types are the human token-level annotations. Ticker and date are
// recovered from the article text by explicit rules; both are reported as
// derived metadata, not human labels.
public static partial class EdtLoader
{
    public const string DatasetName = "EDT";

    [GeneratedRegex(
        @"\(\s*(NYSE\s*MKT|NYSE\s*American|NYSE|NASDAQ|Nasdaq|AMEX|OTC(?:BB)?)\s*:?\s*([A-Za-z]{1,5}(?:\.[A-Za-z]{1,2})?)\s*\)",
        RegexOptions.IgnoreCase)]
    private static partial Regex ExchangeTicker();

    [GeneratedRegex(
        @"\b(NYSE\s*MKT|NYSE\s*American|NYSE|NASDAQ|Nasdaq|AMEX|OTC(?:BB)?)\s*:\s*([A-Za-z]{1,5}(?:\.[A-Za-z]{1,2})?)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex BareTicker();

    public static IReadOnlyList<BenchArticle> LoadFile(string path)
    {
        var sourceSplit = Path.GetFileNameWithoutExtension(path);
        var raw = File.ReadAllText(path);
        var documents = Regex.Split(raw, @"\r?\n\r?\n");
        var articles = new List<BenchArticle>();
        int index = 0;
        foreach (var document in documents)
        {
            if (document.Trim().Length == 0) continue;
            var tokens = new List<string>();
            var types = new List<string>();
            foreach (var line in document.Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                if (trimmed.Trim().Length == 0) continue;
                int cut = trimmed.LastIndexOfAny(new[] { '\t', ' ' });
                if (cut <= 0) continue;
                var token = trimmed[..cut];
                var tag = trimmed[(cut + 1)..].Trim();
                tokens.Add(token);
                if (tag.Length > 2 && (tag[0] == 'I' || tag[0] == 'B') && tag[1] == '-')
                    types.Add(tag[2..]);
            }
            if (tokens.Count == 0) continue;
            var text = TextSignals.Detokenize(tokens);
            var company = Company(text);
            var events = types
                .Distinct(StringComparer.Ordinal)
                .OrderBy(t => t, StringComparer.Ordinal)
                .Select(t => new HumanEvent(t, t, ""))
                .ToList();
            articles.Add(new BenchArticle(
                $"edt-{sourceSplit}-{index:D5}", DatasetName, company ?? "",
                TextSignals.ExtractDate(text), text, events, sourceSplit));
            index++;
        }
        return articles;
    }

    // First exchange-qualified ticker in the text. Multi-company press
    // releases are common; the first ticker is the article's opening subject,
    // which is the convention used here and recorded as a limitation.
    public static string? Company(string text)
    {
        var parenthetical = ExchangeTicker().Match(text);
        var bare = BareTicker().Match(text);
        Match? best = null;
        if (parenthetical.Success && bare.Success)
            best = parenthetical.Index <= bare.Index ? parenthetical : bare;
        else if (parenthetical.Success) best = parenthetical;
        else if (bare.Success) best = bare;
        if (best is null) return null;
        var ticker = best.Groups[2].Value.ToUpperInvariant();
        return ticker.Length == 0 ? null : ticker;
    }
}
