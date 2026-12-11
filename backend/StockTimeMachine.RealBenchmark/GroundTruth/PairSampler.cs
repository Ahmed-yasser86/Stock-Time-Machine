namespace StockTimeMachine.RealBenchmark;

// Turns human signatures into graded pair labels, then caps every
// (dataset, category, split) cell so no single easy category dominates.
// Labels come only from the source annotations and from text duplicates.
public static class PairSampler
{
    public static IReadOnlyList<GroundTruthPair> Build(
        IReadOnlyList<NarrativeUnit> units,
        IReadOnlyDictionary<string, BenchArticle> articles,
        DuplicateIndex duplicates,
        int capPerCell = 30)
    {
        var pairs = new List<GroundTruthPair>();
        foreach (var datasetGroup in units.GroupBy(u => u.Dataset))
        {
            var list = datasetGroup.OrderBy(u => u.Id, StringComparer.Ordinal).ToList();
            var duplicateGroups = list.ToDictionary(
                u => u.Id,
                u => u.ArticleIds.Select(duplicates.GroupOf).Where(g => g >= 0).ToHashSet());
            var articleSets = list.ToDictionary(u => u.Id, u => u.ArticleIds.ToHashSet(StringComparer.Ordinal));
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var a = list[i];
                    var b = list[j];
                    // Type slices of the same article are not independent units.
                    if (articleSets[a.Id].Overlaps(articleSets[b.Id])) continue;
                    var sharedDuplicate = duplicateGroups[a.Id].Overlaps(duplicateGroups[b.Id]);
                    var subtypeJaccard = Jaccard(a.Subtypes, b.Subtypes);
                    var typeJaccard = Jaccard(a.Types, b.Types);
                    var polarityJaccard = Jaccard(a.Polarities, b.Polarities);
                    var category = Category(a, b, sharedDuplicate, subtypeJaccard, typeJaccard, polarityJaccard);
                    var companySplit = UnitBuilder.PairSplit(a.CompanyFold, b.CompanyFold);
                    var timeSplit = UnitBuilder.PairSplit(a.TimeFold, b.TimeFold);
                    string? dupA = null, dupB = null;
                    if (sharedDuplicate)
                    {
                        foreach (var aid in a.ArticleIds)
                            foreach (var bid in b.ArticleIds)
                                if (dupA is null && duplicates.SameGroup(aid, bid))
                                    (dupA, dupB) = (aid, bid);
                    }
                    pairs.Add(new GroundTruthPair(
                        $"pair-{UnitBuilder.Hash8(a.Id + "|" + b.Id)}", a.Id, b.Id, category,
                        subtypeJaccard, typeJaccard, polarityJaccard, companySplit, timeSplit, dupA, dupB));
                }
        }

        return pairs
            .GroupBy(p => (p.UnitA[..p.UnitA.IndexOf(':')], p.Category, p.CompanySplit, p.TimeSplit))
            .SelectMany(g => g
                .OrderBy(p => UnitBuilder.Hash8(p.Id + "|" + p.Category), StringComparer.Ordinal)
                .Take(capPerCell))
            .OrderBy(p => p.Id, StringComparer.Ordinal)
            .ToList();
    }

    public static PairCategory Category(
        NarrativeUnit a, NarrativeUnit b, bool duplicate,
        double subtypeJaccard, double typeJaccard, double polarityJaccard)
    {
        if (duplicate) return PairCategory.Duplicate;
        bool sameSubtypes = SetEqual(a.Subtypes, b.Subtypes);
        bool samePolarities = SetEqual(a.Polarities, b.Polarities);
        if (sameSubtypes && samePolarities)
            return a.Company == b.Company ? PairCategory.Identical : PairCategory.Equivalent;
        if (subtypeJaccard >= 0.5) return PairCategory.PartiallyOverlapping;
        if (typeJaccard > 0) return PairCategory.RelatedButDistinct;
        return PairCategory.Unrelated;
    }

    private static bool SetEqual(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First == p.Second);

    public static double Jaccard(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 && b.Count == 0) return 1;
        var setA = a.ToHashSet(StringComparer.Ordinal);
        var setB = b.ToHashSet(StringComparer.Ordinal);
        var union = setA.Count + setB.Count - setA.Count(x => setB.Contains(x));
        return union == 0 ? 1 : setA.Count(x => setB.Contains(x)) / (double)union;
    }
}
