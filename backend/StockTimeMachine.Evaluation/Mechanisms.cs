namespace StockTimeMachine.Evaluation;

// Registry of every pooling mechanism under study. Each entry is independent:
// no mechanism calls another's scoring path, so a result can be attributed to
// exactly one design.
public static class MechanismCatalog
{
    public static IReadOnlyList<ISimilarityMechanism> All => new ISimilarityMechanism[]
    {
        new MeanPoolMechanism(),
        new SinkhornMechanism(),
        new PartialOtMechanism(),
        new UnbalancedOtMechanism(),
        new BidirectionalBestMatchMechanism(),
        new HybridRefinementMechanism(),
        new MmdCosineMechanism(),
        new WeightedJaccardMechanism(),
        new ChamferMechanism(),
    };

    // Ranking-only foil used by edge-case tests: one perfect pair can drive it
    // to 1.0 regardless of how much of the two companies it represents.
    public static ISimilarityMechanism MaxPair => new MaxPairMechanism();

    public static IReadOnlyList<string> Names => All.Select(m => m.Name).ToList();
}

// Foil: strongest single pair. Any one shared narrative reaches 1.0.
public sealed class MaxPairMechanism : ISimilarityMechanism
{
    public string Name => "max-pair";

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Undecomposed(0);
        var cos = Vectors.Cosines(a, b);
        double best = 0;
        for (int i = 0; i < a.Clusters.Count; i++)
            for (int j = 0; j < b.Clusters.Count; j++)
                best = Math.Max(best, cos[i, j]);
        return ComparisonResult.Undecomposed(Math.Clamp(best, 0, 1));
    }
}
