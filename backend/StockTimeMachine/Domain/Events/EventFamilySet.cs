namespace StockTimeMachine;

// One article's symbolic event signature: the distinct closed families it
// matched plus the multiplicity of each (a multiset kept for a secondary,
// stricter comparison). "other" is never stored here - it is a coverage gap,
// not an event - so Covered says whether at least one real family was found.
public sealed record EventFamilySet(
    IReadOnlySet<string> Families,
    IReadOnlyDictionary<string, int> Counts,
    bool Covered)
{
    public static EventFamilySet Empty { get; } = new(
        new HashSet<string>(StringComparer.Ordinal),
        new Dictionary<string, int>(StringComparer.Ordinal),
        false);

    public static EventFamilySet From(IEnumerable<string> families)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var family in families)
        {
            if (string.IsNullOrWhiteSpace(family) || family == EventFamilies.Other)
                continue;
            counts[family] = counts.TryGetValue(family, out var n) ? n + 1 : 1;
        }
        return new EventFamilySet(
            new HashSet<string>(counts.Keys, StringComparer.Ordinal),
            counts,
            counts.Count > 0);
    }

    // Intersection-over-union of the distinct family sets. Two articles with no
    // matched family share nothing: 0, not a vacuous 1.
    public static double Jaccard(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
            return 0;
        var intersection = a.Count(b.Contains);
        var union = a.Count + b.Count - intersection;
        return union == 0 ? 0 : (double)intersection / union;
    }

    // Sum-of-minimum over sum-of-maximum: weights repeated families, so a
    // thread that mentions the same family three times is closer to a thread
    // that mentions it twice than the plain set would say.
    public static double MultisetJaccard(
        IReadOnlyDictionary<string, int> a, IReadOnlyDictionary<string, int> b)
    {
        var keys = a.Keys.Union(b.Keys, StringComparer.Ordinal);
        int intersection = 0, union = 0;
        foreach (var key in keys)
        {
            var x = a.TryGetValue(key, out var ax) ? ax : 0;
            var y = b.TryGetValue(key, out var bx) ? bx : 0;
            intersection += Math.Min(x, y);
            union += Math.Max(x, y);
        }
        return union == 0 ? 0 : (double)intersection / union;
    }
}
