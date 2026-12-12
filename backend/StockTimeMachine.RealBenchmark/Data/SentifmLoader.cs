using System.Globalization;
using System.Text.RegularExpressions;

namespace StockTimeMachine.RealBenchmark;

// Reads the SentiFM company-specific economic news corpus
// (Jacobs et al., "Economic Event Detection in Company-Specific News Text",
// ECONLP 2018) distributed as brat .txt/.ann pairs on OSF (node enu2k).
//
// Company identity is the human `is_about_company` relation, not a ticker
// match: the primary company of a document is the company entity that the
// most human event annotations point at. The document date comes from the
// corpus file name (dd-MM-yyyy), which is corpus metadata rather than a human
// annotation, and is recorded as such in the manifest.
public static partial class SentifmLoader
{
    public const string DatasetName = "SENTiFM";

    // Only spelling/renaming variants and divisions of one corporate group.
    // Every entry is a surface string that the human annotations actually use;
    // unrelated companies are never merged.
    private static readonly Dictionary<string, string> CompanyAliases = new(StringComparer.Ordinal)
    {
        ["BHP Billiton"] = "BHP",
        ["Wm Morrison"] = "Morrison",
        ["BG Group"] = "BG",
        ["Ver-izon Wireless"] = "Verizon Wireless",
        ["Rio"] = "Rio Tinto",
        ["BarCap"] = "Barclays",
        ["Barclays Capital"] = "Barclays",
    };

    [GeneratedRegex(@"(\d{1,2})-(\d{1,2})-(\d{4})$")]
    private static partial Regex FileNameDate();

    public static string CanonicalCompany(string company) =>
        CompanyAliases.TryGetValue(company.Trim(), out var canonical) ? canonical : company.Trim();

    public static string? DateFromFileName(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var match = FileNameDate().Match(stem);
        if (!match.Success) return null;
        int day = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        int month = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        int year = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        if (year is < 1990 or > 2030) return null;
        try
        {
            return new DateTime(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static IReadOnlyList<BenchArticle> LoadDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return Array.Empty<BenchArticle>();
        var articles = new List<BenchArticle>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.txt").OrderBy(p => p, StringComparer.Ordinal))
        {
            var article = ParseDocument(path);
            if (article is not null) articles.Add(article);
        }
        return articles;
    }

    // A document is kept only when at least one human is_about_company
    // relation names its subject. The .ann file is required: a text without
    // annotations would contribute no human label.
    public static BenchArticle? ParseDocument(string textPath)
    {
        var annPath = Path.ChangeExtension(textPath, ".ann");
        if (!File.Exists(annPath)) return null;
        var text = File.ReadAllText(textPath);
        var entities = new Dictionary<string, Entity>(StringComparer.Ordinal);
        var attributes = new Dictionary<string, List<Attribute>>(StringComparer.Ordinal);
        var relations = new List<Relation>();
        foreach (var line in File.ReadLines(annPath))
        {
            var parts = line.Split('\t');
            if (parts.Length < 2) continue;
            if (parts[0].StartsWith('T'))
            {
                var fields = parts[1].Split(' ');
                if (fields.Length < 3) continue;
                if (!int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)) continue;
                if (!int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var end)) continue;
                entities[parts[0]] = new Entity(fields[0], start, end, parts.Length > 2 ? parts[2] : "");
            }
            else if (parts[0].StartsWith('A'))
            {
                var fields = parts[1].Split(' ');
                if (fields.Length < 2) continue;
                if (!attributes.TryGetValue(fields[1], out var list))
                    attributes[fields[1]] = list = new List<Attribute>();
                list.Add(new Attribute(fields[0], fields[0]));
            }
            else if (parts[0].StartsWith('R'))
            {
                var fields = parts[1].Split(' ');
                var args = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var argument in fields.Skip(1))
                {
                    var pair = argument.Split(':', 2);
                    if (pair.Length == 2) args[pair[0]] = pair[1];
                }
                if (args.TryGetValue("Arg1", out var arg1) && args.TryGetValue("Arg2", out var arg2))
                    relations.Add(new Relation(fields[0], arg1, arg2));
            }
        }

        // Only `is_about_company` names the subject of an event.
        // `is_about_target` and `is_about_acquirer` name the roles of the other
        // parties in a deal, so counting them would make an acquired company or
        // an acquirer look like the article's subject.
        const string AboutCompany = "is_about_company";
        var companyMentions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var relation in relations)
        {
            if (relation.Id != AboutCompany) continue;
            if (!entities.TryGetValue(relation.Arg1, out var eventEntity)) continue;
            if (!entities.TryGetValue(relation.Arg2, out var companyEntity)) continue;
            if (eventEntity.Label == "Company" || companyEntity.Label != "Company") continue;
            companyMentions[relation.Arg2] = companyMentions.GetValueOrDefault(relation.Arg2) + 1;
        }
        if (companyMentions.Count == 0) return null;
        var primaryId = companyMentions
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => entities[kv.Key].Start)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .First().Key;
        var primary = entities[primaryId];
        var company = CanonicalCompany(primary.Text);
        if (company.Length == 0) return null;

        var linkedToPrimary = relations
            .Where(r => r.Id == AboutCompany)
            .Where(r => r.Arg2 == primaryId && entities.TryGetValue(r.Arg1, out var e) && e.Label != "Company")
            .Select(r => r.Arg1)
            .ToHashSet(StringComparer.Ordinal);
        var eventIds = entities
            .Where(kv => kv.Value.Label != "Company")
            .Select(kv => kv.Key)
            .Where(id => linkedToPrimary.Count == 0 || linkedToPrimary.Contains(id))
            .OrderBy(id => entities[id].Start)
            .ThenBy(id => id, StringComparer.Ordinal)
            .ToList();

        var events = new List<HumanEvent>();
        foreach (var id in eventIds)
        {
            var entity = entities[id];
            var labels = attributes.TryGetValue(id, out var list)
                ? list.Where(a => a.Label != "Confidence").Select(a => a.Label).Distinct(StringComparer.Ordinal).OrderBy(l => l, StringComparer.Ordinal).ToList()
                : new List<string>();
            if (labels.Count == 0)
            {
                events.Add(new HumanEvent(entity.Label, "", ""));
                continue;
            }
            foreach (var label in labels)
            {
                var parts = label.Split('_');
                var polarity = parts.Length > 1 ? parts[^1] : "";
                events.Add(new HumanEvent(entity.Label, label, polarity));
            }
        }

        return new BenchArticle(
            "sentifm-" + Path.GetFileNameWithoutExtension(textPath),
            DatasetName,
            company,
            DateFromFileName(textPath),
            text,
            events,
            "sentifm");
    }

    private sealed record Entity(string Label, int Start, int End, string Text);
    private sealed record Attribute(string Id, string Label);
    private sealed record Relation(string Id, string Arg1, string Arg2);
}
