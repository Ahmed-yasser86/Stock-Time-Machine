namespace StockTimeMachine.RealBenchmark;

// Duplicate/near-duplicate recognition from text alone. Exact duplicates are
// grouped globally by normalized text; near-duplicates (5-gram Jaccard >= 0.8)
// are searched only inside one dataset+company, which bounds the quadratic
// comparison and is where reposted wire copy actually occurs. Both rules are
// independent of embeddings.
public sealed class DuplicateIndex
{
    public const double NearDuplicateThreshold = 0.8;

    private readonly Dictionary<string, int> _groupByArticle;

    private DuplicateIndex(Dictionary<string, int> groupByArticle) => _groupByArticle = groupByArticle;

    public int GroupOf(string articleId) => _groupByArticle.TryGetValue(articleId, out var g) ? g : -1;

    public IReadOnlyList<IGrouping<int, string>> Groups =>
        _groupByArticle.GroupBy(kv => kv.Value, kv => kv.Key).ToList();

    public bool SameGroup(string a, string b)
    {
        var ga = GroupOf(a);
        return ga >= 0 && ga == GroupOf(b);
    }

    public static DuplicateIndex Build(IReadOnlyList<BenchArticle> articles)
    {
        var parent = Enumerable.Range(0, articles.Count).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }

        var normalized = articles
            .Select(a => string.Join(' ', System.Text.RegularExpressions.Regex
                .Matches(a.Text.ToLowerInvariant(), "[a-z0-9]+")
                .Select(m => m.Value)))
            .ToList();
        var exact = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < articles.Count; i++)
        {
            if (exact.TryGetValue(normalized[i], out var first)) Union(first, i);
            else exact[normalized[i]] = i;
        }

        var shingles = articles.Select(a => TextSignals.ShingleSet(a.Text)).ToList();
        foreach (var group in Enumerable.Range(0, articles.Count)
                     .GroupBy(i => articles[i].Dataset + "|" + articles[i].Company))
        {
            var indices = group.ToList();
            for (int x = 0; x < indices.Count; x++)
                for (int y = x + 1; y < indices.Count; y++)
                {
                    int i = indices[x], j = indices[y];
                    if (Find(i) == Find(j)) continue;
                    if (TextSignals.ShingleJaccard(shingles[i], shingles[j]) >= NearDuplicateThreshold)
                        Union(i, j);
                }
        }

        // Compact roots into stable group numbers.
        var groupByArticle = new Dictionary<string, int>(StringComparer.Ordinal);
        var rootToGroup = new Dictionary<int, int>();
        for (int i = 0; i < articles.Count; i++)
        {
            var root = Find(i);
            if (!rootToGroup.TryGetValue(root, out var g))
            {
                g = rootToGroup.Count;
                rootToGroup[root] = g;
            }
            groupByArticle[articles[i].Id] = g;
        }
        return new DuplicateIndex(groupByArticle);
    }
}
