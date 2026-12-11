namespace StockTimeMachine.SignalReferenceStudy;

public sealed record ConsensusOutcome(
    string Status,
    Verdict? FinalVerdict,
    double? Confidence,
    string Rationale,
    IReadOnlyList<ReviewResponse> Reviews,
    AdjudicationResponse? Adjudication);

// Voting rule: unanimity is the label; disagreement goes to an adjudicator
// that either resolves with a rationale or stays unresolved. Unresolved is a
// real outcome and is never coerced into a verdict.
public static class ReviewConsensus
{
    public const string Unanimous = "unanimous";
    public const string Adjudicated = "adjudicated";
    public const string Unresolved = "unresolved";

    public static bool IsUnanimous(IReadOnlyList<ReviewResponse> reviews) =>
        reviews.Count > 0 && reviews.All(r => r.Verdict == reviews[0].Verdict);

    public static double MeanConfidence(IReadOnlyList<ReviewResponse> reviews) =>
        reviews.Count == 0 ? 0 : reviews.Average(r => r.Confidence);

    public static ConsensusOutcome Combine(
        IReadOnlyList<ReviewResponse> reviews, AdjudicationResponse? adjudication)
    {
        if (reviews is null || reviews.Count == 0)
            return new ConsensusOutcome(Unresolved, null, null, "no usable reviewer responses",
                Array.Empty<ReviewResponse>(), adjudication);

        if (IsUnanimous(reviews))
        {
            return new ConsensusOutcome(
                Unanimous,
                reviews[0].Verdict,
                Math.Round(MeanConfidence(reviews), 6),
                "all reviewers returned the same verdict",
                reviews,
                adjudication);
        }

        if (adjudication is null)
            return new ConsensusOutcome(Unresolved, null, null,
                "reviewers disagreed and no adjudication was produced", reviews, null);

        if (adjudication.Resolved && adjudication.FinalVerdict is not null)
            return new ConsensusOutcome(Adjudicated, adjudication.FinalVerdict, null,
                adjudication.Rationale, reviews, adjudication);

        return new ConsensusOutcome(Unresolved, null, null, adjudication.Rationale, reviews, adjudication);
    }
}
