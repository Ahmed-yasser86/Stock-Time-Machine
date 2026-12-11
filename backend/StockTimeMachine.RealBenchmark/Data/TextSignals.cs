using System.Globalization;
using System.Text.RegularExpressions;

namespace StockTimeMachine.RealBenchmark;

// Text-only signals used to align articles in time and to recognize
// duplicates. Neither routine looks at an embedding.
public static partial class TextSignals
{
    [GeneratedRegex(
        @"\b(Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\s*\.?\s*(\d{1,2})\s*,\s*(\d{4})\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex MonthDayYear();

    // First explicit dateline-style date, preferring the article opening where
    // press-release datelines live. Returns ISO yyyy-MM-dd or null.
    public static string? ExtractDate(string text)
    {
        var head = text.Length <= 600 ? text : text[..600];
        var match = MonthDayYear().Match(head);
        if (!match.Success) match = MonthDayYear().Match(text);
        if (!match.Success) return null;
        var month = DateTime.ParseExact(match.Groups[1].Value[..3], "MMM", CultureInfo.InvariantCulture).Month;
        var day = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var year = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        if (day is < 1 or > 31 || year is < 1990 or > 2030) return null;
        try
        {
            return new DateTime(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // Word 5-gram Jaccard. Used only to recognize duplicate/near-duplicate
    // text, never to define semantic similarity.
    public static double ShingleJaccard(string a, string b)
    {
        var sa = ShingleSet(a);
        var sb = ShingleSet(b);
        if (sa.Count == 0 || sb.Count == 0) return 0;
        var intersection = sa.Count(s => sb.Contains(s));
        return intersection / (double)(sa.Count + sb.Count - intersection);
    }

    public static double ShingleJaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        var intersection = a.Count(s => b.Contains(s));
        return intersection / (double)(a.Count + b.Count - intersection);
    }

    public static HashSet<string> ShingleSet(string text)
    {
        var words = Regex.Matches(text.ToLowerInvariant(), "[a-z0-9]+")
            .Select(m => m.Value)
            .ToArray();
        var shingles = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i + 5 <= words.Length; i++)
            shingles.Add(string.Join(' ', words.Skip(i).Take(5)));
        if (shingles.Count == 0 && words.Length > 0)
            shingles.Add(string.Join(' ', words));
        return shingles;
    }

    // EDT ships token-per-line text. Join with spaces, then repair the most
    // common punctuation spacing so embeddings see prose rather than a token
    // stream. This is lossless for content words and documented preprocessing.
    public static string Detokenize(IReadOnlyList<string> tokens)
    {
        var joined = string.Join(' ', tokens);
        joined = Regex.Replace(joined, @"\s+([.,;:!?%\)\]\}])", "$1");
        joined = Regex.Replace(joined, @"([\(\[\{])\s+", "$1");
        joined = Regex.Replace(joined, @"\s+('s|'re|'ve|'d|'ll|'m|n't)\b", "$1");
        joined = Regex.Replace(joined, @"\s+-\s+", " - ");
        return Regex.Replace(joined, @"\s{2,}", " ").Trim();
    }
}
