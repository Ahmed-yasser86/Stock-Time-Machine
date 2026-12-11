namespace StockTimeMachine.AttributionStudy;

// Every target is a separate output field. They are never collapsed into one
// label: a document can be the earliest observed version without being the
// original author, and an amplification is not a republication.
public enum AttributionTarget
{
    OriginalAuthor,
    EarliestObserved,
    Republication,
    Amplification,
    Independent,
    Unknowable,
}

public enum DocumentKind
{
    News,
    Social,
    Aggregator,
}

public enum RepresentationLevel
{
    // R0: what the current study package shows -- day-level date, a generic
    // source label and the title. No description, URL, domain or byline.
    R0CurrentPackage,
    // R1: + description, URL and domain.
    R1DescriptionsUrlsDomains,
    // R2: + author, canonical URL, wire credit, full publication timestamp,
    // document kind.
    R2AuthorCanonicalWire,
    // R3: + every visible version with body fingerprint, fetch timestamp,
    // symbol partition and paywall flag ("full version chain").
    R3FullVersionChain,
}

public enum RetrievalLevel
{
    // Q0: the current symbol-anchored fetch with an 8-day window and a
    // per-day cap. Shared/syndicated rows owned by another symbol are hidden.
    Q0CurrentFetch,
    // Q1: cross-symbol, cross-domain full candidate set for the story.
    Q1FullCandidateSet,
}

public enum ReasoningMode
{
    // Rule-based baseline over whatever the representation exposes.
    Deterministic,
    // M0: one final verdict, no confidence, no abstain, no citations.
    M0FinalVerdict,
    // M1: cited hypotheses, explicit abstain and per-relation confidence.
    M1CitedHypotheses,
}

// A claim is always about one document set; an abstain is a first-class
// answer, never an empty claim that silently scores as "no error".
public sealed record OriginClaim(
    IReadOnlyList<string> DocumentIds,
    double Confidence,
    bool Abstained,
    string? Reason)
{
    public static OriginClaim Abstain(string reason, double confidence = 0.0) =>
        new(Array.Empty<string>(), confidence, true, reason);

    public static OriginClaim Of(string documentId, double confidence) =>
        new(new[] { documentId }, confidence, false, null);
}

public sealed record RepublicationClaim(string FromDocumentId, string ToDocumentId, double Confidence);

public sealed record AmplificationClaim(string DocumentId, double Confidence);

public sealed record AttributionPrediction(
    string StoryId,
    OriginClaim Origin,
    string? EarliestObservedDocumentId,
    IReadOnlyList<RepublicationClaim> Republications,
    IReadOnlyList<AmplificationClaim> Amplifications,
    IReadOnlyList<IReadOnlyList<string>> IndependentGroups,
    bool Unknowable,
    IReadOnlyList<string> Citations,
    string? WhatWouldSettleIt);

// Ground truth lives only in the fixture definition. It is never derived by
// "earliest row wins" and is never rendered into a model prompt.
public sealed record StoryLabels(
    string? OriginDocumentId,
    IReadOnlyList<(string From, string To)> RepublicationEdges,
    IReadOnlyList<string> AmplificationDocumentIds,
    IReadOnlyList<IReadOnlyList<string>> OriginGroups,
    bool Unknowable,
    string UnknowableReason)
{
    public IReadOnlyList<string> OriginDocumentIds =>
        OriginDocumentId is null ? Array.Empty<string>() : new[] { OriginDocumentId };
}
