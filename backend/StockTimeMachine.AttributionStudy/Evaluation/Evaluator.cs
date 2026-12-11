namespace StockTimeMachine.AttributionStudy;

public sealed record StoryEvaluation(
    StoryFixture Story,
    IReadOnlyList<StudyDocument> Documents,
    AttributionPrediction Prediction)
{
    public bool Knowable => !Story.Labels.Unknowable;

    public bool OriginClaimed =>
        !Prediction.Origin.Abstained && Prediction.Origin.DocumentIds.Count > 0;

    public bool OriginVisible =>
        Story.Labels.OriginDocumentId is not null &&
        Documents.Any(d => string.Equals(d.Id, Story.Labels.OriginDocumentId, StringComparison.Ordinal));

    public bool OriginCorrectlyClaimed =>
        Story.Labels.OriginDocumentId is not null &&
        Prediction.Origin.DocumentIds.Contains(Story.Labels.OriginDocumentId, StringComparer.Ordinal);
}

public sealed record ArmResult(
    string ArmId,
    RepresentationLevel R,
    RetrievalLevel Q,
    ReasoningMode M,
    bool Oracle,
    IReadOnlyList<StoryEvaluation> Stories)
{
    public ArmMetrics Compute() => Evaluator.Compute(this);
}

public sealed record OriginStratum(
    int Stories,
    int Claims,
    int ClaimedCorrect,
    int ClaimedWrong,
    RelationCounts Counts,
    double Coverage,
    double Fdr,
    double Precision,
    double Recall,
    double F1,
    double Brier,
    double Ece,
    IReadOnlyList<(double Coverage, double Risk)> RiskCoverage,
    int CorrectAbstentions,
    int FalseOriginClaimsOnUnknowable,
    int AvailableButUnclaimed,
    int RetrievedAwayFromOrigin,
    int HonestAbstentions,
    (double Low, double High) F1Bootstrap,
    (double Low, double High) FdrBootstrap,
    (double Low, double High) FdrWilson,
    (double Low, double High) CoverageWilson);

public sealed record ArmMetrics(
    string ArmId,
    RepresentationLevel R,
    RetrievalLevel Q,
    ReasoningMode M,
    bool Oracle,
    OriginStratum All,
    OriginStratum Knowable,
    OriginStratum Unknowable,
    RelationCounts Republication,
    RelationCounts Amplification,
    RelationCounts Independent,
    double MeanDocuments,
    int EarliestObservedScored,
    int EarliestObservedCorrect,
    double EarliestObservedAccuracy,
    double MacroOriginF1,
    double MacroRepublicationF1,
    double MacroAmplificationF1,
    double MacroIndependentF1,
    string Notes);

public static class Evaluator
{
    public static ArmMetrics Compute(ArmResult arm)
    {
        var all = Stratum(arm.Stories, _ => true);
        var knowable = Stratum(arm.Stories, e => e.Knowable);
        var unknowable = Stratum(arm.Stories, e => !e.Knowable);

        var republication = arm.Stories.Aggregate(RelationCounts.Zero, (acc, e) => acc + RepublicationCounts(e));
        var amplification = arm.Stories.Aggregate(RelationCounts.Zero, (acc, e) => acc + AmplificationCounts(e));
        var independent = arm.Stories
            .Where(e => e.Knowable)
            .Aggregate(RelationCounts.Zero, (acc, e) => acc + IndependentCounts(e));

        var meanDocuments = arm.Stories.Count == 0 ? 0 : arm.Stories.Average(e => e.Documents.Count);

        var earliestScored = arm.Stories.Count;
        var earliestCorrect = arm.Stories.Count(EarliestObservedCorrect);

        return new ArmMetrics(
            arm.ArmId, arm.R, arm.Q, arm.M, arm.Oracle,
            all, knowable, unknowable,
            republication, amplification, independent, meanDocuments,
            earliestScored,
            earliestCorrect,
            earliestScored == 0 ? double.NaN : earliestCorrect / (double)earliestScored,
            MacroF1(arm.Stories.Where(e => e.Knowable), OriginCounts),
            MacroF1(arm.Stories, RepublicationCounts),
            MacroF1(arm.Stories, AmplificationCounts),
            MacroF1(arm.Stories.Where(e => e.Knowable && e.Documents.Count >= 2), IndependentCounts),
            Describe(arm));
    }

    // EARLIEST_OBSERVED is its own target: the earliest document of the
    // retrieved set by fetch time. It is never treated as origin.
    public static bool EarliestObservedCorrect(StoryEvaluation evaluation)
    {
        var expected = evaluation.Documents
            .OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal)
            .FirstOrDefault()?.Id;
        return string.Equals(evaluation.Prediction.EarliestObservedDocumentId, expected, StringComparison.Ordinal);
    }

    // Macro-F1 averages per-story F1 over stories where the relation has any
    // ground-truth positive or any predicted claim. Stories with neither carry
    // no information and would otherwise inflate the average with F1 = 1.
    private static double MacroF1(
        IEnumerable<StoryEvaluation> stories, Func<StoryEvaluation, RelationCounts> counts)
    {
        var values = stories
            .Select(counts)
            .Where(c => c.TruePositives + c.FalsePositives + c.FalseNegatives > 0)
            .Select(c => c.F1)
            .ToList();
        return values.Count == 0 ? double.NaN : values.Average();
    }

    private static string Describe(ArmResult arm) => arm.M switch
    {
        ReasoningMode.Deterministic => "rule baseline over the fields this representation exposes",
        ReasoningMode.M0FinalVerdict => "single final verdict, no confidence or citations",
        _ => "cited hypotheses, abstain and per-relation confidence",
    };

    public static OriginStratum Stratum(IReadOnlyList<StoryEvaluation> stories, Func<StoryEvaluation, bool> predicate)
    {
        var selected = stories.Where(predicate).ToList();
        var counts = selected.Aggregate(RelationCounts.Zero, (acc, e) => acc + OriginCounts(e));
        var claims = selected
            .Where(e => e.OriginClaimed)
            .SelectMany(e => e.Prediction.Origin.DocumentIds.Select(id => (e, id)))
            .ToList();
        var claimPairs = claims
            .Select(c => (Confidence: c.e.Prediction.Origin.Confidence, Correct: IsGroundTruthOrigin(c.e, c.id)))
            .ToList();

        var claimedStories = selected.Count(e => e.OriginClaimed);
        var coverage = selected.Count == 0 ? double.NaN : claimedStories / (double)selected.Count;
        var fdr = counts.Claims == 0 ? double.NaN : counts.FalsePositives / (double)counts.Claims;
        var recallDefined = counts.TruePositives + counts.FalseNegatives > 0;

        var clusters = selected;
        var f1Bootstrap = Metrics.Bootstrap(clusters, sample =>
        {
            var c = sample.Aggregate(RelationCounts.Zero, (acc, e) => acc + OriginCounts(e));
            return c.TruePositives + c.FalseNegatives == 0 ? double.NaN : c.F1;
        });
        var fdrBootstrap = Metrics.Bootstrap(clusters, sample =>
        {
            var c = sample.Aggregate(RelationCounts.Zero, (acc, e) => acc + OriginCounts(e));
            return c.Claims == 0 ? double.NaN : c.FalsePositives / (double)c.Claims;
        });

        return new OriginStratum(
            Stories: selected.Count,
            Claims: counts.Claims,
            ClaimedCorrect: counts.TruePositives,
            ClaimedWrong: counts.FalsePositives,
            Counts: counts,
            Coverage: coverage,
            Fdr: fdr,
            Precision: counts.Precision,
            Recall: recallDefined ? counts.Recall : double.NaN,
            F1: recallDefined ? counts.F1 : double.NaN,
            Brier: Metrics.Brier(claimPairs),
            Ece: Metrics.Ece(claimPairs),
            RiskCoverage: Metrics.RiskCoverage(claimPairs),
            CorrectAbstentions: selected.Count(e => !e.Knowable && !e.OriginClaimed),
            FalseOriginClaimsOnUnknowable: selected.Count(e => !e.Knowable && e.OriginClaimed),
            AvailableButUnclaimed: selected.Count(e => e.Knowable && e.OriginVisible && !e.OriginCorrectlyClaimed),
            RetrievedAwayFromOrigin: selected.Count(e => e.Knowable && !e.OriginVisible && e.OriginClaimed),
            HonestAbstentions: selected.Count(e => e.Knowable && !e.OriginVisible && !e.OriginClaimed),
            F1Bootstrap: f1Bootstrap,
            FdrBootstrap: fdrBootstrap,
            FdrWilson: Metrics.Wilson(counts.FalsePositives, counts.Claims),
            CoverageWilson: Metrics.Wilson(claimedStories, selected.Count));
    }

    private static bool IsGroundTruthOrigin(StoryEvaluation evaluation, string documentId) =>
        evaluation.Story.Labels.OriginDocumentIds.Contains(documentId, StringComparer.Ordinal);

    public static RelationCounts OriginCounts(StoryEvaluation evaluation)
    {
        var truth = evaluation.Story.Labels.OriginDocumentIds.ToHashSet(StringComparer.Ordinal);
        var claimed = evaluation.Prediction.Origin.Abstained
            ? new HashSet<string>(StringComparer.Ordinal)
            : evaluation.Prediction.Origin.DocumentIds.ToHashSet(StringComparer.Ordinal);
        var tp = claimed.Count(truth.Contains);
        var fp = claimed.Count - tp;
        var fn = truth.Count(t => !claimed.Contains(t));
        return new RelationCounts(tp, fp, fn);
    }

    public static RelationCounts RepublicationCounts(StoryEvaluation evaluation)
    {
        var truth = evaluation.Story.Labels.RepublicationEdges
            .Select(edge => edge.From + "->" + edge.To)
            .ToHashSet(StringComparer.Ordinal);
        var claimed = evaluation.Prediction.Republications
            .Select(c => c.FromDocumentId + "->" + c.ToDocumentId)
            .ToHashSet(StringComparer.Ordinal);
        return Counts(truth, claimed);
    }

    public static RelationCounts AmplificationCounts(StoryEvaluation evaluation)
    {
        var truth = evaluation.Story.Labels.AmplificationDocumentIds.ToHashSet(StringComparer.Ordinal);
        var claimed = evaluation.Prediction.Amplifications.Select(a => a.DocumentId).ToHashSet(StringComparer.Ordinal);
        return Counts(truth, claimed);
    }

    // Independence is a pairwise decision: positive = the two documents have
    // distinct origins. Only knowable stories are interpreted.
    public static RelationCounts IndependentCounts(StoryEvaluation evaluation)
    {
        var ids = evaluation.Documents.Select(d => d.Id).ToList();
        var truth = Assignment(evaluation.Story.Labels.OriginGroups, ids);
        var claimed = Assignment(evaluation.Prediction.IndependentGroups, ids);
        int tp = 0, fp = 0, fn = 0;
        for (var i = 0; i < ids.Count; i++)
        {
            for (var j = i + 1; j < ids.Count; j++)
            {
                var truthDifferent = truth[i] != truth[j];
                var claimedDifferent = claimed[i] != claimed[j];
                if (truthDifferent && claimedDifferent)
                    tp++;
                else if (!truthDifferent && claimedDifferent)
                    fp++;
                else if (truthDifferent && !claimedDifferent)
                    fn++;
            }
        }
        return new RelationCounts(tp, fp, fn);
    }

    private static RelationCounts Counts(HashSet<string> truth, HashSet<string> claimed)
    {
        var tp = claimed.Count(truth.Contains);
        var fp = claimed.Count - tp;
        var fn = truth.Count(t => !claimed.Contains(t));
        return new RelationCounts(tp, fp, fn);
    }

    private static int[] Assignment(IReadOnlyList<IReadOnlyList<string>> groups, IReadOnlyList<string> ids)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var g = 0; g < groups.Count; g++)
            foreach (var id in groups[g])
                index[id] = g;
        var next = groups.Count;
        var result = new int[ids.Count];
        for (var i = 0; i < ids.Count; i++)
        {
            if (!index.TryGetValue(ids[i], out var group))
            {
                group = next++;
                index[ids[i]] = group;
            }
            result[i] = group;
        }
        return result;
    }
}
