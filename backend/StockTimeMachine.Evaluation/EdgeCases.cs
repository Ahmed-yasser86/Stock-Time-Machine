namespace StockTimeMachine.Evaluation;

// Hand-built fixtures for the failure modes named in the brief. Each case is
// a small, exactly-known pair; the table records Overall/Shared/Specific and
// two ranking probes where a single narrative or a single outlier could
// otherwise dominate.
public static class EdgeCaseStudy
{
    private const int Dim = 32;

    public static (IReadOnlyList<EdgeRow> Edges, IReadOnlyList<RankRow> Ranks) Run()
    {
        var mechanisms = MechanismCatalog.All.Append(MechanismCatalog.MaxPair).ToList();
        var edges = new List<EdgeRow>();
        var ranks = new List<RankRow>();
        foreach (var mechanism in mechanisms)
        {
            foreach (var (name, a, b) in Cases())
            {
                var result = mechanism.Compare(a, b, WeightScheme.Articles);
                edges.Add(new EdgeRow(
                    name, mechanism.Name, result.Overall,
                    result.Decomposed ? result.Shared : null,
                    result.Decomposed ? result.Specific : null));
            }
            var outlierRank = RankOfTrueMatch(mechanism);
            ranks.Add(outlierRank);
        }
        return (edges, ranks);
    }

    private static RankRow RankOfTrueMatch(ISimilarityMechanism mechanism)
    {
        // A's mass is 100 articles on one outlier and 9 on the shared narratives.
        var shared = Enumerable.Range(0, 9).Select(i => new NarrativeCluster(Axis(i), 1)).ToList();
        var aWithOutlier = new NarrativeSet("a", shared.Append(new NarrativeCluster(Axis(20), 100)).ToList());
        var trueMatch = new NarrativeSet("true", Enumerable.Range(0, 9).Select(i => new NarrativeCluster(Axis(i), 1)).ToList());
        var candidates = new List<(string Name, NarrativeSet Set)> { ("true", trueMatch) };
        for (int c = 0; c < 4; c++)
        {
            var other = Enumerable.Range(21 + c * 2, 6).Select(i => new NarrativeCluster(Axis(i % Dim), 1)).ToList();
            candidates.Add(($"unrelated-{c}", new NarrativeSet($"unrelated-{c}", other)));
        }
        var scores = candidates
            .Select(c => (c.Name, Score: mechanism.Compare(aWithOutlier, c.Set, WeightScheme.Articles).Overall))
            .OrderByDescending(x => x.Score)
            .ToList();
        var trueScore = scores.First(x => x.Name == "true").Score;
        var bestOther = scores.Where(x => x.Name != "true").Max(x => x.Score);
        var rank = scores.FindIndex(x => x.Name == "true") + 1;
        return new RankRow("outlier-dominance", mechanism.Name, rank, scores.Count, trueScore, bestOther);
    }

    public static double OneMatchingNarrativeScore(ISimilarityMechanism mechanism) =>
        Score(mechanism, "one-matching-narrative");

    public static double BroadVsDistinctScore(ISimilarityMechanism mechanism) =>
        Score(mechanism, "broad-vs-distinct");

    public static double Score(ISimilarityMechanism mechanism, string caseName)
    {
        var (_, a, b) = Cases().First(c => c.Name == caseName);
        return mechanism.Compare(a, b, WeightScheme.Articles).Overall;
    }

    private static IEnumerable<(string Name, NarrativeSet A, NarrativeSet B)> Cases()
    {
        yield return ("empty-company",
            new NarrativeSet("a", Array.Empty<NarrativeCluster>()),
            new NarrativeSet("b", new[] { new NarrativeCluster(Axis(0), 3), new NarrativeCluster(Axis(1), 1) }));

        yield return ("single-cluster-each",
            new NarrativeSet("a", new[] { new NarrativeCluster(Axis(0), 1) }),
            new NarrativeSet("b", new[] { new NarrativeCluster(AtCosine(0, 1, 0.7), 1) }));

        // One perfect narrative out of ten.
        var bTen = new List<NarrativeCluster> { new(Axis(0), 1) };
        for (int i = 1; i < 10; i++) bTen.Add(new NarrativeCluster(Axis(i), 1));
        yield return ("one-matching-narrative",
            new NarrativeSet("a", new[] { new NarrativeCluster(Axis(0), 10) }),
            new NarrativeSet("b", bTen));

        yield return ("duplicate-clusters",
            new NarrativeSet("a", new[] { new NarrativeCluster(Axis(0), 5), new NarrativeCluster(Axis(0), 5) }),
            new NarrativeSet("b", new[] { new NarrativeCluster(Axis(0), 10) }));

        var broad = new double[Dim];
        broad[0] = broad[1] = broad[2] = 1;
        yield return ("broad-vs-distinct",
            new NarrativeSet("a", new[] { new NarrativeCluster(broad, 3) }),
            new NarrativeSet("b", new[] { new NarrativeCluster(Axis(0), 1), new NarrativeCluster(Axis(1), 1), new NarrativeCluster(Axis(2), 1) }));

        yield return ("asymmetric-match",
            new NarrativeSet("a", new[] { new NarrativeCluster(Axis(0), 1) }),
            new NarrativeSet("b", bTen));

        // Three clean narratives vs thirty noisy members of them.
        var aThree = Enumerable.Range(0, 3).Select(i => new NarrativeCluster(Axis(i), 5)).ToList();
        var bMany = new List<NarrativeCluster>();
        for (int i = 0; i < 30; i++)
            bMany.Add(new NarrativeCluster(AtCosine(i % 3, 3 + i % 20, 0.9), 1));
        yield return ("different-cluster-counts",
            new NarrativeSet("a", aThree), new NarrativeSet("b", bMany));

        // Outlier dominance, measured twice: the delta between the two rows is
        // the outlier sensitivity.
        var sharedNine = Enumerable.Range(0, 9).Select(i => new NarrativeCluster(Axis(i), 1)).ToList();
        var bNine = new NarrativeSet("b", sharedNine);
        yield return ("outlier-dominance-with-outlier",
            new NarrativeSet("a", sharedNine.Append(new NarrativeCluster(Axis(20), 100)).ToList()), bNine);
        yield return ("outlier-dominance-without-outlier",
            new NarrativeSet("a", sharedNine), bNine);
    }

    private static double[] Axis(int index)
    {
        var v = new double[Dim];
        v[index % Dim] = 1;
        return v;
    }

    private static double[] AtCosine(int axis, int other, double cosine)
    {
        var v = new double[Dim];
        v[axis % Dim] = cosine;
        v[other % Dim] = Math.Sqrt(Math.Max(0, 1 - cosine * cosine));
        return v;
    }
}
