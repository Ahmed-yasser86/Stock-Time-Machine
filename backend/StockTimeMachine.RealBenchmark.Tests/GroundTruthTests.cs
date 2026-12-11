namespace StockTimeMachine.RealBenchmark.Tests;

public class GroundTruthTests
{
    private static NarrativeUnit Unit(
        string id, string company, string year,
        string[] subtypes, string[] types, string[] polarities) =>
        new(id, SentiventLoader.DatasetName, company, year, string.Join("+", subtypes),
            new[] { id + "-a1", id + "-a2" }, subtypes, types, polarities);

    [Fact]
    public void Categories_follow_the_declared_rules()
    {
        var a = Unit("u1", "X", "2016", new[] { "M&A", "Earnings" }, new[] { "Acquisition", "FinancialReport" }, new[] { "positive" });
        var same = Unit("u2", "Y", "2016", new[] { "M&A", "Earnings" }, new[] { "Acquisition", "FinancialReport" }, new[] { "positive" });
        var identical = Unit("u3", "X", "2017", new[] { "M&A", "Earnings" }, new[] { "Acquisition", "FinancialReport" }, new[] { "positive" });
        var partial = Unit("u4", "Z", "2016", new[] { "M&A", "Earnings", "Lawsuit" }, new[] { "Acquisition", "FinancialReport", "Legal" }, new[] { "positive" });
        var related = Unit("u5", "W", "2016", new[] { "Acquisition" }, new[] { "Acquisition" }, new[] { "positive" });
        var unrelated = Unit("u6", "V", "2016", new[] { "Guidance" }, new[] { "Guidance" }, new[] { "negative" });

        Assert.Equal(PairCategory.Equivalent, PairSampler.Category(a, same, false, J(a, same), T(a, same), P(a, same)));
        Assert.Equal(PairCategory.Identical, PairSampler.Category(a, identical, false, J(a, identical), T(a, identical), P(a, identical)));
        Assert.Equal(PairCategory.PartiallyOverlapping, PairSampler.Category(a, partial, false, J(a, partial), T(a, partial), P(a, partial)));
        Assert.Equal(PairCategory.RelatedButDistinct, PairSampler.Category(a, related, false, J(a, related), T(a, related), P(a, related)));
        Assert.Equal(PairCategory.Unrelated, PairSampler.Category(a, unrelated, false, J(a, unrelated), T(a, unrelated), P(a, unrelated)));
        Assert.Equal(PairCategory.Duplicate, PairSampler.Category(a, unrelated, true, 0, 0, 0));
    }

    private static double J(NarrativeUnit a, NarrativeUnit b) => PairSampler.Jaccard(a.Subtypes, b.Subtypes);
    private static double T(NarrativeUnit a, NarrativeUnit b) => PairSampler.Jaccard(a.Types, b.Types);
    private static double P(NarrativeUnit a, NarrativeUnit b) => PairSampler.Jaccard(a.Polarities, b.Polarities);

    [Fact]
    public void Jaccard_handles_empty_and_partial_sets()
    {
        Assert.Equal(1, PairSampler.Jaccard(Array.Empty<string>(), Array.Empty<string>()));
        Assert.Equal(0, PairSampler.Jaccard(new[] { "a" }, Array.Empty<string>()));
        Assert.Equal(1.0 / 3, PairSampler.Jaccard(new[] { "a", "b" }, new[] { "b", "c" }), 12);
    }

    [Fact]
    public void Folds_are_balanced_disjoint_and_deterministic()
    {
        var keys = Enumerable.Range(1, 10).Select(i => $"k{i}").ToList();
        var folds = UnitBuilder.Folds(keys);
        Assert.Equal(10, folds.Count);
        Assert.Equal(6, folds.Values.Count(f => f == "train"));
        Assert.Equal(2, folds.Values.Count(f => f == "validation"));
        Assert.Equal(2, folds.Values.Count(f => f == "test"));
        Assert.Equal(folds, UnitBuilder.Folds(keys));
    }

    [Fact]
    public void Pair_split_excludes_cross_fold_pairs_from_evaluation()
    {
        Assert.Equal("test", UnitBuilder.PairSplit("test", "test"));
        Assert.Equal("cross", UnitBuilder.PairSplit("train", "test"));
        Assert.Equal("unavailable", UnitBuilder.PairSplit("unavailable", "test"));
    }

    [Fact]
    public void Unit_ids_are_stable_and_include_time_when_known()
    {
        var a = UnitBuilder.IdFor("SENTiVENT", "AAL", "Beat|positive", "2016");
        var b = UnitBuilder.IdFor("SENTiVENT", "AAL", "Beat|positive", "2017");
        Assert.NotEqual(a, b);
        Assert.Equal(a, UnitBuilder.IdFor("SENTiVENT", "AAL", "Beat|positive", "2016"));
    }

    [Fact]
    public void Duplicate_index_groups_exact_and_near_duplicates_only()
    {
        var articles = new List<BenchArticle>
        {
            Article("a", "X", "the company declared a special dividend of nine dollars per share"),
            Article("b", "X", "the company declared a special dividend of nine dollars per share"),
            Article("c", "X", "the company declared a special dividend of nine dollars per share today"),
            Article("d", "Y", "regulators questioned the nuclear plant cost recovery plan"),
        };
        var index = DuplicateIndex.Build(articles);
        Assert.True(index.SameGroup("a", "b"));
        Assert.True(index.SameGroup("a", "c"));
        Assert.False(index.SameGroup("a", "d"));
    }

    private static BenchArticle Article(string id, string company, string text) =>
        new(id, SentiventLoader.DatasetName, company, null, text,
            new[] { new HumanEvent("FinancialReport", "Beat", "positive") }, "train");
}
