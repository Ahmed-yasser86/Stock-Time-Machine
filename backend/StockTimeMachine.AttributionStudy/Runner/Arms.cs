namespace StockTimeMachine.AttributionStudy;

public sealed record ArmDefinition(
    string Id,
    RepresentationLevel R,
    RetrievalLevel Q,
    ReasoningMode M,
    bool Oracle = false);

public static class Arms
{
    public static readonly RepresentationLevel[] Representations =
    {
        RepresentationLevel.R0CurrentPackage,
        RepresentationLevel.R1DescriptionsUrlsDomains,
        RepresentationLevel.R2AuthorCanonicalWire,
        RepresentationLevel.R3FullVersionChain,
    };

    public static readonly RetrievalLevel[] Retrievals =
    {
        RetrievalLevel.Q0CurrentFetch,
        RetrievalLevel.Q1FullCandidateSet,
    };

    public static string Short(RepresentationLevel level) => level switch
    {
        RepresentationLevel.R0CurrentPackage => "R0",
        RepresentationLevel.R1DescriptionsUrlsDomains => "R1",
        RepresentationLevel.R2AuthorCanonicalWire => "R2",
        _ => "R3",
    };

    public static string Short(RetrievalLevel level) =>
        level == RetrievalLevel.Q0CurrentFetch ? "Q0" : "Q1";

    public static string Short(ReasoningMode mode) => mode switch
    {
        ReasoningMode.Deterministic => "rules",
        ReasoningMode.M0FinalVerdict => "M0",
        _ => "M1",
    };

    public static IReadOnlyList<ArmDefinition> Deterministic()
    {
        var arms = new List<ArmDefinition>();
        foreach (var r in Representations)
        foreach (var q in Retrievals)
            arms.Add(new ArmDefinition($"det-{Short(r)}-{Short(q)}", r, q, ReasoningMode.Deterministic));
        arms.Add(new ArmDefinition("det-R3-oracle", RepresentationLevel.R3FullVersionChain,
            RetrievalLevel.Q1FullCandidateSet, ReasoningMode.Deterministic, Oracle: true));
        return arms;
    }

    // The pilot answers M0 vs M1 at full evidence, plus the current system
    // (R0/Q0) as the reference point.
    public static IReadOnlyList<ArmDefinition> Model() => new[]
    {
        new ArmDefinition("m0-R3-Q1", RepresentationLevel.R3FullVersionChain, RetrievalLevel.Q1FullCandidateSet, ReasoningMode.M0FinalVerdict),
        new ArmDefinition("m1-R3-Q1", RepresentationLevel.R3FullVersionChain, RetrievalLevel.Q1FullCandidateSet, ReasoningMode.M1CitedHypotheses),
        new ArmDefinition("m1-R0-Q0", RepresentationLevel.R0CurrentPackage, RetrievalLevel.Q0CurrentFetch, ReasoningMode.M1CitedHypotheses),
    };
}
