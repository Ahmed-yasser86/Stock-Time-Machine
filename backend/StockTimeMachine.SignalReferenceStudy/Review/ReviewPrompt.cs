using System.Text;
using System.Text.Json;

namespace StockTimeMachine.SignalReferenceStudy;

// Study-owned prompts. Nothing here is imported from the product's prompt
// builders; the only shared input is the already-frozen event package.
public static class ReviewPrompt
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string BuildReviewer(EventPackage package, ReviewerLens lens)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Rubric.Text);
        sb.AppendLine();
        sb.AppendLine(lens.Instruction);
        sb.AppendLine();
        sb.AppendLine("RESPONSE SCHEMA (JSON only)");
        sb.AppendLine(Rubric.ReviewSchema);
        sb.AppendLine();
        sb.AppendLine("EVENT PACKAGE");
        sb.AppendLine(package.ToPromptText());
        return sb.ToString().TrimEnd();
    }

    public static string BuildAdjudicator(EventPackage package, IReadOnlyList<ReviewResponse> reviews)
    {
        var reports = reviews.Select(r => new
        {
            verdict = Verdicts.ToWire(r.Verdict),
            criteria = new
            {
                real_dated_event = new { met = r.RealDatedEvent.Met, note = r.RealDatedEvent.Note },
                temporal_validity = new { met = r.TemporalValidity.Met, note = r.TemporalValidity.Note },
                trigger_supported = new { met = r.TriggerSupported.Met, note = r.TriggerSupported.Note },
            },
            evidence_quotes = r.EvidenceQuotes.Select(q => new { source = q.Source, date = q.Date, quote = q.Quote }),
            confidence = r.Confidence,
            uncertainty = r.Uncertainty,
        });

        var sb = new StringBuilder();
        sb.AppendLine("ROLE");
        sb.AppendLine("You are the adjudicator in a reference-labeling study. Three independent");
        sb.AppendLine("reviewers judged one event and did not agree. You see their verdicts and");
        sb.AppendLine("evidence, plus the same event package they saw. You never see the");
        sb.AppendLine("detector's internal output.");
        sb.AppendLine();
        sb.AppendLine("TASK");
        sb.AppendLine("Either resolve the disagreement with a final verdict and a rationale, or");
        sb.AppendLine("declare it unresolved. Do NOT force a verdict: if the evidence cannot");
        sb.AppendLine("settle it, choose unresolved. Weigh only quoted, dated pre-event evidence.");
        sb.AppendLine();
        sb.AppendLine("RESPONSE SCHEMA (JSON only)");
        sb.AppendLine(Rubric.AdjudicationSchema);
        sb.AppendLine();
        sb.AppendLine("EVENT PACKAGE");
        sb.AppendLine(package.ToPromptText());
        sb.AppendLine();
        sb.AppendLine("THREE REVIEWER REPORTS");
        sb.AppendLine(JsonSerializer.Serialize(reports, Json));
        return sb.ToString().TrimEnd();
    }
}
