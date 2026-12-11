namespace StockTimeMachine.RealBenchmark;

// One human-annotated news article from either source dataset. The event
// fields are copied verbatim from the source annotations; nothing here is
// inferred from an embedding or from a language model.
public sealed record HumanEvent(string Type, string Subtype, string Polarity);

public sealed record BenchArticle(
    string Id,
    string Dataset,
    string Company,
    string? Date,
    string Text,
    IReadOnlyList<HumanEvent> Events,
    string SourceSplit)
{
    // Distinct human event subtypes, ordered, used for ground-truth overlap.
    public IReadOnlyList<string> Subtypes => Events
        .Select(e => e.Subtype)
        .Where(s => s.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(s => s, StringComparer.Ordinal)
        .ToList();

    public IReadOnlyList<string> Types => Events
        .Select(e => e.Type)
        .Where(s => s.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(s => s, StringComparer.Ordinal)
        .ToList();

    public IReadOnlyList<string> Polarities => Events
        .Select(e => e.Polarity)
        .Where(s => s.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(s => s, StringComparer.Ordinal)
        .ToList();

    public string? TimeBucket => Date is { Length: >= 7 } ? Date[..7] : null;
}

// A narrative unit: the articles of one company that share one human event
// signature. It is the smallest set the pooling mechanisms can meaningfully
// compare (a single article collapses every mechanism to plain cosine).
public sealed record NarrativeUnit(
    string Id,
    string Dataset,
    string Company,
    string? TimeBucket,
    string Signature,
    IReadOnlyList<string> ArticleIds,
    IReadOnlyList<string> Subtypes,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> Polarities)
{
    public string CompanyFold { get; init; } = "";
    public string TimeFold { get; init; } = "";
}

public enum PairCategory
{
    Identical,
    Equivalent,
    PartiallyOverlapping,
    RelatedButDistinct,
    Unrelated,
    Duplicate,
}

public sealed record GroundTruthPair(
    string Id,
    string UnitA,
    string UnitB,
    PairCategory Category,
    double SubtypeJaccard,
    double TypeJaccard,
    double PolarityJaccard,
    string CompanySplit,
    string TimeSplit,
    string? DuplicateArticleA = null,
    string? DuplicateArticleB = null)
{
    public bool IsPositive => Category is PairCategory.Identical
        or PairCategory.Equivalent or PairCategory.PartiallyOverlapping
        or PairCategory.Duplicate;

    // Graded human relevance used for rank correlation: exact duplicates and
    // identical narratives are strongest, then equivalents, then partial
    // overlap, then related-but-distinct, then unrelated.
    public double Grade => Category switch
    {
        PairCategory.Duplicate => 1.0,
        PairCategory.Identical => 1.0,
        PairCategory.Equivalent => 0.9,
        PairCategory.PartiallyOverlapping => 0.6,
        PairCategory.RelatedButDistinct => 0.3,
        _ => 0.0,
    };
}
