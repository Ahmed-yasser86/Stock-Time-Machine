using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace StockTimeMachine.RealBenchmark;

// Builds narrative units from human annotations and assigns leakage-resistant
// folds independently over companies and over years.
public static class UnitBuilder
{
    public static IReadOnlyList<NarrativeUnit> Build(IReadOnlyList<BenchArticle> articles)
    {
        // One unit per (company, event type, year). An article with several
        // event types contributes to several units; pairs that share an
        // article are discarded later, so the slices are not compared against
        // themselves. This is deliberately not a partition: a partition at
        // exact signature level made 286 units from 288 articles, i.e. almost
        // every unit was a single article and every pooling mechanism tied.
        var units = new List<NarrativeUnit>();
        var slices = articles
            .Where(a => a.Company.Length > 0)
            .SelectMany(a => a.Types.Distinct(StringComparer.Ordinal).Select(type => (
                Article: a,
                Type: type,
                Year: a.Date is { Length: >= 4 } ? a.Date[..4] : null)))
            .GroupBy(x => (x.Article.Dataset, x.Article.Company, x.Type, x.Year));
        foreach (var group in slices)
        {
            var members = group.Select(x => x.Article)
                .GroupBy(a => a.Id).Select(g => g.First())
                .OrderBy(a => a.Id, StringComparer.Ordinal)
                .ToList();
            var type = group.Key.Type;
            var events = members.SelectMany(a => a.Events).Where(e => e.Type == type).ToList();
            units.Add(new NarrativeUnit(
                IdFor(group.Key.Dataset, group.Key.Company, type, group.Key.Year),
                group.Key.Dataset,
                group.Key.Company,
                group.Key.Year,
                type,
                members.Select(a => a.Id).ToList(),
                events.Select(e => e.Subtype).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList(),
                new[] { type },
                events.Select(e => e.Polarity).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList()));
        }

        // Folds are assigned per dataset. Sorting one combined key list would
        // put an entire dataset in one contiguous rank block (all SENTiVENT
        // companies landed in the test fold), which is not a split at all.
        var companyFolds = new Dictionary<string, string>(StringComparer.Ordinal);
        var timeFolds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in units.GroupBy(u => u.Dataset))
        {
            foreach (var (key, fold) in Folds(group.Select(u => u.Company)))
                companyFolds[group.Key + "|" + key] = fold;
            foreach (var (key, fold) in Folds(group.Where(u => u.TimeBucket is not null).Select(u => u.TimeBucket!)))
                timeFolds[group.Key + "|" + key] = fold;
        }
        return units
            .Select(u => u with
            {
                CompanyFold = companyFolds[u.Dataset + "|" + u.Company],
                TimeFold = u.TimeBucket is null ? "unavailable" : timeFolds[u.Dataset + "|" + u.TimeBucket],
            })
            .OrderBy(u => u.Id, StringComparer.Ordinal)
            .ToList();
    }

    // Group at the event-type level, not the exact subtype signature: a unit
    // must contain several articles for pooling mechanisms to be identifiable
    // at all (a one-article unit collapses every mechanism to plain cosine).
    // The subtypes inside a unit stay on the record and drive the pair labels.
    public static string SignatureOf(BenchArticle article) =>
        string.Join("+", article.Types);

    public static string IdFor(string dataset, string company, string signature, string? year) =>
        $"{dataset}:{company}:{(year ?? "na")}:{Hash8(signature)}";

    // Deterministic 60/20/20 fold assignment by sorted key rank. Rank-based
    // assignment keeps the folds balanced even for 30 companies, unlike a
    // hash cut which can leave a fold empty.
    public static IReadOnlyDictionary<string, string> Folds(IEnumerable<string> keys)
    {
        var distinct = keys.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        int n = distinct.Count;
        int trainEnd = (int)Math.Round(n * 0.60);
        int valEnd = (int)Math.Round(n * 0.80);
        for (int i = 0; i < n; i++)
            result[distinct[i]] = i < trainEnd ? "train" : i < valEnd ? "validation" : "test";
        return result;
    }

    public static string PairSplit(string foldA, string foldB)
    {
        if (foldA == "unavailable" || foldB == "unavailable") return "unavailable";
        if (foldA == foldB) return foldA;
        return "cross";
    }

    public static string Hash8(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes[..4]).ToLowerInvariant();
    }

    // Reproducible process-independent seed. string.GetHashCode is randomized
    // per process in .NET, which made bootstrap CIs and stress deltas differ
    // between runs; SHA-256 does not.
    public static ulong Seed64(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }
}
