using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StockTimeMachine.SignalReferenceStudy;

public static class TokenEstimator
{
    // A documented heuristic, not a tokenizer: roughly four characters per
    // token. The Gemini client does not surface usage metadata, so every
    // token and cost number in the report is an estimate.
    public static long Estimate(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : (long)Math.Ceiling(text.Length / 4.0);
}

public sealed record UsageSummary(
    int Calls,
    int CacheHits,
    long PromptTokens,
    long ResponseTokens,
    decimal EstimatedCostUsd)
{
    // Published list price for gemini-3.5-flash-lite (Google API, Nov 2026).
    public const decimal InputPerMillionUsd = 0.30m;
    public const decimal OutputPerMillionUsd = 2.50m;

    public static UsageSummary FromCounters(int calls, int cacheHits, long promptTokens, long responseTokens) =>
        new(calls, cacheHits, promptTokens, responseTokens,
            promptTokens / 1_000_000m * InputPerMillionUsd +
            responseTokens / 1_000_000m * OutputPerMillionUsd);

    public static UsageSummary FromChars(int calls, int cacheHits, long promptChars, long responseChars) =>
        FromCounters(
            calls,
            cacheHits,
            (long)Math.Ceiling(promptChars / 4.0),
            (long)Math.Ceiling(responseChars / 4.0));
}

public sealed record PilotAnalysis(
    string RubricVersion,
    int Units,
    int UnitsWithThreeReviews,
    int ReviewerLabels,
    int DistinctReviewerVerdicts,
    double KrippendorffAlpha,
    double FleissKappa,
    double ObservedAgreement,
    int Unanimous,
    int Adjudicated,
    int Unresolved,
    double UnresolvedShare,
    IReadOnlyDictionary<string, int> ReviewerVerdictCounts,
    IReadOnlyDictionary<string, int> FinalVerdictCounts,
    double MeanReviewerConfidence,
    int Calls,
    int CacheHits,
    long PromptTokens,
    long ResponseTokens,
    decimal EstimatedCostUsd,
    bool GatePassed)
{
    public const double GateThreshold = 0.6;
}

public static class PilotAnalysisCalculator
{
    public static PilotAnalysis Compute(StudyRun run)
    {
        if (run is null)
            throw new ArgumentNullException(nameof(run));

        var labels = run.Units
            .Select(u => (IReadOnlyList<string?>)u.Reviews
                .Select(r => (string?)Verdicts.ToWire(r.Verdict))
                .ToList())
            .ToList();

        var alpha = AgreementMetrics.KrippendorffAlphaNominal(labels);
        var reviews = run.Units.SelectMany(u => u.Reviews).ToList();
        var reviewerCounts = Verdicts.WireValues
            .ToDictionary(v => v, v => reviews.Count(r => Verdicts.ToWire(r.Verdict) == v), StringComparer.Ordinal);
        var finalCounts = Verdicts.WireValues
            .ToDictionary(v => v, v => run.Units.Count(u =>
                u.Outcome.FinalVerdict is not null && Verdicts.ToWire(u.Outcome.FinalVerdict.Value) == v),
                StringComparer.Ordinal);
        finalCounts[ReviewConsensus.Unresolved] = run.Units.Count(u => u.Outcome.FinalVerdict is null);
        var unresolved = run.Units.Count(u => u.Outcome.FinalVerdict is null);

        return new PilotAnalysis(
            run.RubricVersion,
            run.Units.Count,
            run.Units.Count(u => u.Reviews.Count == 3),
            reviews.Count,
            reviewerCounts.Count(kv => kv.Value > 0),
            alpha,
            AgreementMetrics.FleissKappa(labels),
            AgreementMetrics.ObservedAgreement(labels),
            run.Units.Count(u => u.Outcome.Status == ReviewConsensus.Unanimous),
            run.Units.Count(u => u.Outcome.Status == ReviewConsensus.Adjudicated),
            unresolved,
            run.Units.Count == 0 ? 0 : unresolved / (double)run.Units.Count,
            reviewerCounts,
            finalCounts,
            reviews.Count == 0 ? 0 : reviews.Average(r => r.Confidence),
            run.Usage.Calls,
            run.Usage.CacheHits,
            run.Usage.PromptTokens,
            run.Usage.ResponseTokens,
            run.Usage.EstimatedCostUsd,
            double.IsFinite(alpha) && alpha >= PilotAnalysis.GateThreshold);
    }
}

public sealed record ReviewLine(string Verdict, double Confidence, string Uncertainty, IReadOnlyList<string> Quotes);

public sealed record AdjudicationLine(bool Resolved, string? FinalVerdict, string Rationale);

public sealed record OutcomeLine(string Status, string? FinalVerdict, double? Confidence, string Rationale);

public sealed record UnitLine(
    string UnitId,
    string Symbol,
    string PeakDate,
    string SignalId,
    string Claim,
    IReadOnlyList<ReviewLine> Reviews,
    AdjudicationLine? Adjudication,
    OutcomeLine Outcome);

public static class PilotReport
{
    public static IReadOnlyList<UnitLine> UnitLines(StudyRun run) =>
        run.Units.Select(u => new UnitLine(
            u.Unit.UnitId,
            u.Unit.Event.Symbol,
            u.Unit.Event.PeakDate.ToString("yyyy-MM-dd"),
            u.Unit.SignalId,
            u.Package.StatedClaim,
            u.Reviews.Select(r => new ReviewLine(
                Verdicts.ToWire(r.Verdict),
                r.Confidence,
                r.Uncertainty,
                r.EvidenceQuotes.Select(q => q.Quote).ToList())).ToList(),
            u.Adjudication is null
                ? null
                : new AdjudicationLine(
                    u.Adjudication.Resolved,
                    u.Adjudication.FinalVerdict is null ? null : Verdicts.ToWire(u.Adjudication.FinalVerdict.Value),
                    u.Adjudication.Rationale),
            new OutcomeLine(
                u.Outcome.Status,
                u.Outcome.FinalVerdict is null ? null : Verdicts.ToWire(u.Outcome.FinalVerdict.Value),
                u.Outcome.Confidence,
                u.Outcome.Rationale)))
        .ToList();

    public static string UnitsJsonLines(StudyRun run) =>
        string.Join(Environment.NewLine, UnitLines(run).Select(l => JsonSerializer.Serialize(l)));

    public static string Render(PilotAnalysis a, StudyRun run, int seed, int requestedEvents, string modelId)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# Reference-label pilot: LLM-assisted event/signal evaluation");
        sb.AppendLine();
        sb.AppendLine("Offline reference-label study. The harness never touches the production");
        sb.AppendLine("signal evaluator, its thresholds or its outputs.");
        sb.AppendLine();
        sb.AppendLine("## Reliability gate");
        sb.AppendLine();
        sb.AppendLine($"- Gate metric: Krippendorff's alpha (nominal), threshold {PilotAnalysis.GateThreshold.ToString("0.0", inv)}.");
        sb.AppendLine($"- Measured alpha: **{Format(a.KrippendorffAlpha)}** -> **{(a.GatePassed ? "PASS" : "FAIL")}**.");
        sb.AppendLine();
        sb.AppendLine("## Agreement");
        sb.AppendLine();
        sb.AppendLine("| Metric | Value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| Krippendorff alpha (nominal) | {Format(a.KrippendorffAlpha)} |");
        sb.AppendLine($"| Fleiss kappa | {Format(a.FleissKappa)} |");
        sb.AppendLine($"| Observed pairwise agreement | {Format(a.ObservedAgreement)} |");
        sb.AppendLine($"| Units (requested {requestedEvents}, seed {seed}) | {a.Units} |");
        sb.AppendLine($"| Units with three reviews | {a.UnitsWithThreeReviews} |");
        sb.AppendLine($"| Reviewer labels | {a.ReviewerLabels} |");
        sb.AppendLine($"| Distinct reviewer verdicts | {a.DistinctReviewerVerdicts} |");
        sb.AppendLine($"| Mean reviewer confidence | {Format(a.MeanReviewerConfidence)} |");
        sb.AppendLine();
        sb.AppendLine("## Outcome and verdicts");
        sb.AppendLine();
        sb.AppendLine("| Outcome | Count |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| Unanimous | {a.Unanimous} |");
        sb.AppendLine($"| Adjudicated | {a.Adjudicated} |");
        sb.AppendLine($"| Unresolved | {a.Unresolved} ({Format(a.UnresolvedShare * 100)}%) |");
        sb.AppendLine();
        sb.AppendLine("| Verdict | Reviewer labels | Final unit labels |");
        sb.AppendLine("|---|---|---|");
        foreach (var verdict in Verdicts.WireValues)
            sb.AppendLine($"| {verdict} | {a.ReviewerVerdictCounts.GetValueOrDefault(verdict)} | {a.FinalVerdictCounts.GetValueOrDefault(verdict)} |");
        sb.AppendLine($"| unresolved | - | {a.FinalVerdictCounts.GetValueOrDefault(ReviewConsensus.Unresolved)} |");
        sb.AppendLine();
        sb.AppendLine("## Cost (estimated)");
        sb.AppendLine();
        sb.AppendLine("The Gemini client does not surface usage metadata, so tokens are estimated");
        sb.AppendLine("at four characters per token and cost uses the published list price");
        sb.AppendLine($"(${UsageSummary.InputPerMillionUsd.ToString(inv)}/1M input, ${UsageSummary.OutputPerMillionUsd.ToString(inv)}/1M output).");
        sb.AppendLine();
        sb.AppendLine("| Item | Value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| Model calls | {a.Calls} |");
        sb.AppendLine($"| Cache hits | {a.CacheHits} |");
        sb.AppendLine($"| Estimated prompt tokens | {a.PromptTokens} |");
        sb.AppendLine($"| Estimated response tokens | {a.ResponseTokens} |");
        sb.AppendLine($"| Estimated cost | ${a.EstimatedCostUsd.ToString("0.0000", inv)} |");
        sb.AppendLine();
        sb.AppendLine("## Validity limits");
        sb.AppendLine();
        sb.AppendLine("- Agreement is not correctness. All reviewers share one model family, so high");
        sb.AppendLine("  alpha may reflect shared bias rather than correct labels.");
        sb.AppendLine("- There is no external ground-truth anchor: no human labels, no market outcome");
        sb.AppendLine("  label. Alpha measures inter-agent reliability only, not label validity.");
        sb.AppendLine("- Reviewer independence is approximated by three lenses over the same model and");
        sb.AppendLine("  the same rubric; it is not three different models or three humans.");
        sb.AppendLine("- One event can contribute several units (one per fired signal), so units are");
        sb.AppendLine("  not fully independent.");
        sb.AppendLine("- The package only shows items dated on or before the event date; withheld");
        sb.AppendLine("  counts are reported but their content is never shown.");
        sb.AppendLine();
        sb.AppendLine($"Rubric: {a.RubricVersion}. Model: {modelId}. Temperature: 0.");
        return sb.ToString().TrimEnd();
    }

    private static string Format(double value) =>
        double.IsFinite(value) ? value.ToString("0.0000", CultureInfo.InvariantCulture) : "undefined";
}
