using System.Globalization;
using System.Text;

namespace StockTimeMachine.AttributionStudy;

public static class ReportWriter
{
    public static string Write(
        IReadOnlyList<ArmMetrics> arms,
        IReadOnlyList<ArmResult> results,
        IReadOnlyList<ModelPilotOutcome> pilot,
        FactorEffects effects,
        string preregistrationHash,
        string? modelId,
        bool modelLive,
        string generatedAt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Attribution evaluation - generated tables");
        sb.AppendLine();
        sb.AppendLine($"Generated {generatedAt}. Pre-registration SHA-256 `{preregistrationHash}`.");
        sb.AppendLine($"Model: {(modelId ?? "not configured")} ({(modelLive ? "live pilot ran" : "NEEDS-LIVE")}).");
        sb.AppendLine();

        OriginTable(sb, arms);
        ErrorTable(sb, results);
        StratumTable(sb, arms);
        RelationTable(sb, arms);
        TargetTable(sb, arms, results);
        RiskTable(sb, arms);
        EffectsTable(sb, effects);
        PilotTable(sb, pilot);
        return sb.ToString();
    }

    private static void OriginTable(StringBuilder sb, IReadOnlyList<ArmMetrics> arms)
    {
        sb.AppendLine("## Origin target (all stories)");
        sb.AppendLine();
        sb.AppendLine("| arm | R | Q | M | docs/story | origin claims | coverage [Wilson] | FDR [Wilson] | F1 (knowable) [bootstrap] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var a in arms)
        {
            var all = a.All;
            var knowable = a.Knowable;
            sb.AppendLine(
                $"| {a.ArmId} | {Arms.Short(a.R)} | {Arms.Short(a.Q)} | {Arms.Short(a.M)} | {N(a.MeanDocuments)} | " +
                $"{all.Claims} | {Pct(all.Coverage)} {Ci(all.CoverageWilson)} | {Pct(all.Fdr)} {Ci(all.FdrWilson)} | " +
                $"{N(knowable.F1)} {Ci(knowable.F1Bootstrap)} |");
        }
        sb.AppendLine();
    }

    private static void ErrorTable(StringBuilder sb, IReadOnlyList<ArmResult> results)
    {
        sb.AppendLine("## Origin errors per arm");
        sb.AppendLine();
        sb.AppendLine("One line per story where an origin claim was wrong or the true origin was missed.");
        sb.AppendLine();
        foreach (var result in results)
        {
            var errors = result.Stories
                .Select(e => (Evaluation: e, Counts: Evaluator.OriginCounts(e)))
                .Where(x => x.Counts.FalsePositives > 0 || x.Counts.FalseNegatives > 0)
                .ToList();
            if (errors.Count == 0)
            {
                sb.AppendLine($"- {result.ArmId}: none");
                continue;
            }
            sb.AppendLine($"- {result.ArmId}:");
            foreach (var (evaluation, counts) in errors)
            {
                var claimed = evaluation.Prediction.Origin.Abstained
                    ? "abstain"
                    : string.Join(",", evaluation.Prediction.Origin.DocumentIds);
                var truth = evaluation.Story.Labels.OriginDocumentId ?? "unknowable";
                sb.AppendLine(
                    $"  - {evaluation.Story.Id} [{evaluation.Story.Stratum}] claimed {claimed}, " +
                    $"truth {truth} (FP {counts.FalsePositives}, FN {counts.FalseNegatives})");
            }
        }
        sb.AppendLine();
    }

    private static void StratumTable(StringBuilder sb, IReadOnlyList<ArmMetrics> arms)
    {
        sb.AppendLine("## Knowable vs unknowable strata");
        sb.AppendLine();
        sb.AppendLine("| arm | stratum | stories | claims | coverage | FDR | F1 | Brier | ECE | correct abstentions | false origin on unknowable | available but unclaimed | retrieved away from origin | honest abstentions |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var a in arms)
        {
            Row(sb, a.ArmId, "knowable", a.Knowable);
            Row(sb, a.ArmId, "unknowable", a.Unknowable);
        }
        sb.AppendLine();
    }

    private static void Row(StringBuilder sb, string arm, string stratum, OriginStratum s)
    {
        sb.AppendLine(
            $"| {arm} | {stratum} | {s.Stories} | {s.Claims} | {Pct(s.Coverage)} | {Pct(s.Fdr)} | {N(s.F1)} | " +
            $"{N(s.Brier)} | {N(s.Ece)} | {s.CorrectAbstentions} | {s.FalseOriginClaimsOnUnknowable} | " +
            $"{s.AvailableButUnclaimed} | {s.RetrievedAwayFromOrigin} | {s.HonestAbstentions} |");
    }

    private static void RelationTable(StringBuilder sb, IReadOnlyList<ArmMetrics> arms)
    {
        sb.AppendLine("## Other relations (micro precision / recall / F1)");
        sb.AppendLine();
        sb.AppendLine("| arm | republication | amplification | independence (knowable pairwise) |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var a in arms)
        {
            sb.AppendLine(
                $"| {a.ArmId} | {Prf(a.Republication)} | {Prf(a.Amplification)} | {Prf(a.Independent)} |");
        }
        sb.AppendLine();
    }

    private static void TargetTable(
        StringBuilder sb, IReadOnlyList<ArmMetrics> arms, IReadOnlyList<ArmResult> results)
    {
        sb.AppendLine("## Earliest-observed target and macro F1");
        sb.AppendLine();
        sb.AppendLine("Earliest-observed is scored separately and is never treated as origin. Macro F1 averages per-story F1 over stories with relation activity.");
        sb.AppendLine();
        sb.AppendLine("| arm | earliest observed correct/scored | accuracy | macro origin | macro republication | macro amplification | macro independence |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var a in arms)
        {
            sb.AppendLine(
                $"| {a.ArmId} | {a.EarliestObservedCorrect}/{a.EarliestObservedScored} | {Pct(a.EarliestObservedAccuracy)} | " +
                $"{N(a.MacroOriginF1)} | {N(a.MacroRepublicationF1)} | {N(a.MacroAmplificationF1)} | {N(a.MacroIndependentF1)} |");
        }
        sb.AppendLine();

        var errors = results
            .SelectMany(r => r.Stories
                .Where(e => !Evaluator.EarliestObservedCorrect(e))
                .Select(e => (Arm: r.ArmId, Evaluation: e)))
            .ToList();
        if (errors.Count > 0)
        {
            sb.AppendLine("Earliest-observed mismatches:");
            sb.AppendLine();
            foreach (var (arm, evaluation) in errors)
            {
                var expected = evaluation.Documents
                    .OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal)
                    .FirstOrDefault()?.Id;
                sb.AppendLine(
                    $"- {arm}: {evaluation.Story.Id} claimed {evaluation.Prediction.EarliestObservedDocumentId ?? "null"}, expected {expected}");
            }
            sb.AppendLine();
        }
    }

    private static void RiskTable(StringBuilder sb, IReadOnlyList<ArmMetrics> arms)
    {
        sb.AppendLine("## Risk-coverage (origin claims, risk = error rate among accepted)");
        sb.AppendLine();
        sb.AppendLine("| arm | risk@25% | risk@50% | risk@75% | risk@100% |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var a in arms.Where(a => a.All.Claims > 0))
        {
            var curve = a.All.RiskCoverage;
            sb.AppendLine(
                $"| {a.ArmId} | {Pct(Metrics.RiskAt(curve, 0.25))} | {Pct(Metrics.RiskAt(curve, 0.50))} | " +
                $"{Pct(Metrics.RiskAt(curve, 0.75))} | {Pct(Metrics.RiskAt(curve, 1.0))} |");
        }
        sb.AppendLine();
    }

    private static void EffectsTable(StringBuilder sb, FactorEffects e)
    {
        sb.AppendLine("## Factor effects (origin F1 on knowable stories)");
        sb.AppendLine();
        sb.AppendLine("| quantity | value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| F1 R0+Q1 | {N(e.OriginF1R0Q1)} |");
        sb.AppendLine($"| F1 R3+Q0 | {N(e.OriginF1R3Q0)} |");
        sb.AppendLine($"| F1 R3+Q1 | {N(e.OriginF1R3Q1)} |");
        sb.AppendLine($"| F1 R3+oracle documents | {N(e.OriginF1Oracle)} |");
        sb.AppendLine($"| representation gain (R3 - R0 at Q1) | {N(e.RepresentationGain)} |");
        sb.AppendLine($"| retrieval gain (oracle - R3 at Q1) | {N(e.RetrievalGain)} |");
        sb.AppendLine($"| Q1 over Q0 (R3) | {N(e.Q1OverQ0)} |");
        sb.AppendLine($"| reasoning gain (M1 - M0 at R3+Q1) | {(e.ReasoningGain is null ? "NEEDS-LIVE" : N(e.ReasoningGain.Value))} |");
        sb.AppendLine($"| model vs rules (M1 - rules at R3+Q1) | {(e.ModelVsRules is null ? "NEEDS-LIVE" : N(e.ModelVsRules.Value))} |");
        sb.AppendLine($"| pre-registered verdict | {Analysis.Verdict(e)} |");
        sb.AppendLine();
    }

    private static void PilotTable(StringBuilder sb, IReadOnlyList<ModelPilotOutcome> pilot)
    {
        sb.AppendLine("## Model pilot accounting");
        sb.AppendLine();
        if (pilot.Count == 0)
        {
            sb.AppendLine("No model arm ran (NEEDS-LIVE).");
            sb.AppendLine();
            return;
        }
        sb.AppendLine("| arm | stories scored | API calls | cache hits | prompt chars | response chars | est. input tokens | est. cost USD | parse failures |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var p in pilot)
        {
            sb.AppendLine(
                $"| {p.Arm.ArmId} | {p.Arm.Stories.Count} | {p.Calls} | {p.CacheHits} | {p.PromptChars} | {p.ResponseChars} | " +
                $"{N(p.EstimatedInputTokens)} | {p.EstimatedCostUsd.ToString("0.0000", CultureInfo.InvariantCulture)} | {p.Failures} |");
        }
        var errors = pilot.SelectMany(p => p.Errors.Select(e => p.Arm.ArmId + " " + e)).ToList();
        if (errors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Errors:");
            sb.AppendLine();
            foreach (var error in errors)
                sb.AppendLine($"- {error}");
        }
        sb.AppendLine();
    }

    private static string Prf(RelationCounts c) =>
        $"{N(c.Precision)} / {N(c.Recall)} / {N(c.F1)}";

    private static string N(double value) =>
        double.IsNaN(value) ? "n/a" : value.ToString("0.000", CultureInfo.InvariantCulture);

    private static string Pct(double value) =>
        double.IsNaN(value) ? "n/a" : (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string Ci((double Low, double High) ci) =>
        double.IsNaN(ci.Low) ? "" : $"[{N(ci.Low)}, {N(ci.High)}]";
}
