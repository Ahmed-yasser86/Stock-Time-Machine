namespace StockTimeMachine;

// One dimension of the per-dimension similarity contract. Score is nullable on
// purpose: a dimension without evidence returns null with a reason instead of
// a fabricated zero, exactly like the research output contract.
//
// N            contributing comparisons behind the score (article pairs,
//              family units, companies - documented per dimension)
// Coverage     0..1, share of the input that carried a usable representation
// NullPercentile where this score sits in the label-free score distribution of
//              every compared thread pair (mid-rank, ties counted half);
//              null when fewer than two pairs were scored
// NullN        size of that distribution
public sealed record DimensionScore(
    string Dimension,
    string Label,
    double? Score,
    string Primary,
    IReadOnlyDictionary<string, double> Secondary,
    int N,
    double Coverage,
    double? NullPercentile,
    int NullN,
    string Explanation,
    string? Reason = null)
{
    // A method, not a property: it must not become a serialized field.
    public bool IsScored() => Score is not null;
}

// The vector of dimension scores returned per thread pair. Never one fused
// number: company, event and topical are different questions with different
// optimal representations, and stance/negation/temporal/narrative are honestly
// unsupported until the schema or labels exist.
public sealed record SimilarityContract(
    string Version,
    DimensionScore Company,
    DimensionScore Event,
    DimensionScore Topical,
    DimensionScore Stance,
    DimensionScore Negation,
    DimensionScore Temporal,
    DimensionScore Narrative)
{
    public const string CurrentVersion = "similarity-contract-v1";

    // A method, not a property: it must not become a serialized field.
    public IReadOnlyList<DimensionScore> All() => new[]
    {
        Company, Event, Topical, Stance, Negation, Temporal, Narrative,
    };
}

public static class SimilarityDimensions
{
    public const string Company = "company_identity";
    public const string Event = "event_identity";
    public const string Topical = "topical_relatedness";
    public const string Stance = "stance";
    public const string Negation = "negation";
    public const string Temporal = "temporal_status";
    public const string Narrative = "narrative_framing";
}
