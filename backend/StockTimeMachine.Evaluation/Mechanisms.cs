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

    public static IReadOnlyList<string> Names => All.Select(m => m.Name).ToList();
}
