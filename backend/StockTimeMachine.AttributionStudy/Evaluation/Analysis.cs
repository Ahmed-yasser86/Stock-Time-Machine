namespace StockTimeMachine.AttributionStudy;

public sealed record FactorEffects(
    double OriginF1R0Q1,
    double OriginF1R3Q0,
    double OriginF1R3Q1,
    double OriginF1Oracle,
    double RepresentationGain,
    double RetrievalGain,
    double Q1OverQ0,
    double? ReasoningGain,
    double? ModelVsRules,
    bool ModelArmsRan);

public static class Analysis
{
    public const double Epsilon = 0.05;

    public static FactorEffects Compute(IReadOnlyDictionary<string, ArmMetrics> arms)
    {
        double F1(string id) => arms.TryGetValue(id, out var metrics) ? metrics.Knowable.F1 : double.NaN;

        var modelArmsRan = arms.ContainsKey("m0-R3-Q1") && arms.ContainsKey("m1-R3-Q1");
        var r0q1 = F1("det-R0-Q1");
        var r3q0 = F1("det-R3-Q0");
        var r3q1 = F1("det-R3-Q1");
        var oracle = F1("det-R3-oracle");

        return new FactorEffects(
            r0q1,
            r3q0,
            r3q1,
            oracle,
            RepresentationGain: r3q1 - r0q1,
            RetrievalGain: oracle - r3q1,
            Q1OverQ0: r3q1 - r3q0,
            ReasoningGain: modelArmsRan ? F1("m1-R3-Q1") - F1("m0-R3-Q1") : null,
            ModelVsRules: modelArmsRan ? F1("m1-R3-Q1") - r3q1 : null,
            ModelArmsRan: modelArmsRan);
    }

    // Decision rule frozen in PREREGISTRATION.md.
    public static string Verdict(FactorEffects effects)
    {
        var factors = new List<string>();
        if (effects.RetrievalGain > Epsilon)
            factors.Add("retrieval");
        if (effects.RepresentationGain > Epsilon)
            factors.Add("representation");

        if (effects.ModelArmsRan)
        {
            if ((effects.ReasoningGain ?? 0) <= Epsilon && (effects.ModelVsRules ?? 0) <= Epsilon)
                factors.Add("reasoning/rubric");
        }

        if (factors.Count > 0)
            return string.Join(" + ", factors);
        return effects.ModelArmsRan
            ? "no factor separates the arms at the pre-registered threshold"
            : "no retrieval or representation gain; reasoning not tested (model arms NEEDS-LIVE)";
    }
}
