namespace StockTimeMachine;

// One labeled comparison between a machine gate verdict and an explicit
// user verdict for the same article/symbol. The machine verdict must be
// captured BEFORE a user override replaces it: the stored row keeps only
// the final decision, so the evaluator takes the pair as input rather than
// re-reading a row that no longer carries both.
public sealed record RelevanceLabel(
    string ArticleId,
    string Symbol,
    string MachineSource,
    string MachineDecision,
    string UserDecision);

public sealed record RelevanceSourceMetrics(
    string Source,
    int N,
    int TruePositive,
    int FalsePositive,
    int FalseNegative,
    int TrueNegative,
    int Uncertain,
    double? Precision,
    double? Recall,
    string Note)
{
    public int PositiveLabels => TruePositive + FalseNegative;
    public int NegativeLabels => FalsePositive + TrueNegative;
}

public sealed record RelevanceEvaluationResult(
    int LabeledPairs,
    int MinimumN,
    IReadOnlyList<RelevanceSourceMetrics> BySource,
    string SelectionBiasNote);

// Precision/recall of AI and RULE verdicts against stored USER verdicts.
// Pure: no verdict is read, changed or re-judged here.
public static class RelevanceEvaluation
{
    public const int MinimumN = 20;

    public const string SelectionBiasNote =
        "Users review only items the gate surfaced (uncertain candidates), so these " +
        "labels are not a random sample of articles: precision/recall describe the " +
        "reviewed band, not the gate overall.";

    public static RelevanceEvaluationResult Evaluate(IEnumerable<RelevanceLabel> labels)
    {
        var rows = (labels ?? Enumerable.Empty<RelevanceLabel>())
            .Where(l => l is not null && IsUserVerdict(l.UserDecision))
            .ToList();
        var bySource = rows
            .GroupBy(l => string.IsNullOrWhiteSpace(l.MachineSource)
                ? "UNKNOWN" : l.MachineSource, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => Score(g.Key, g.ToList()))
            .ToList();
        return new RelevanceEvaluationResult(rows.Count, MinimumN, bySource, SelectionBiasNote);
    }

    private static bool IsUserVerdict(string decision) =>
        decision == RelevanceDecisions.UserApproved ||
        decision == RelevanceDecisions.Irrelevant;

    private static RelevanceSourceMetrics Score(string source, List<RelevanceLabel> rows)
    {
        int truePositive = 0, falsePositive = 0, falseNegative = 0, trueNegative = 0, uncertain = 0;
        foreach (var row in rows)
        {
            var userPositive = row.UserDecision == RelevanceDecisions.UserApproved;
            if (row.MachineDecision == RelevanceDecisions.Uncertain)
            {
                uncertain++;
                continue;
            }
            var machinePositive = row.MachineDecision == RelevanceDecisions.Relevant ||
                                  row.MachineDecision == RelevanceDecisions.UserApproved;
            if (machinePositive && userPositive) truePositive++;
            else if (machinePositive) falsePositive++;
            else if (userPositive) falseNegative++;
            else trueNegative++;
        }
        var n = rows.Count;
        double? precision = truePositive + falsePositive > 0
            ? (double)truePositive / (truePositive + falsePositive) : null;
        double? recall = truePositive + falseNegative > 0
            ? (double)truePositive / (truePositive + falseNegative) : null;
        string note;
        if (n < MinimumN)
        {
            precision = null;
            recall = null;
            note = $"n<{MinimumN} ({n} labeled): count reported, no metric.";
        }
        else
        {
            note = uncertain > 0
                ? $"{uncertain} uncertain machine verdict(s) excluded from the confusion."
                : "";
        }
        return new RelevanceSourceMetrics(
            source, n, truePositive, falsePositive, falseNegative, trueNegative,
            uncertain, precision, recall, note);
    }
}
