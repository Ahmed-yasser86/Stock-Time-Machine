namespace StockTimeMachine;

// Feature flags for the event/contract layer. All default to false: with the
// defaults the existing company-thread, BBM and raw-retrieval behavior is
// byte-identical, and an operator can turn each layer on (or off again)
// without a deploy.
//
//   PerDimensionContract  attach the dimension vector to each thread pair
//   SymbolicEventLayer    extract closed event families and score event identity
//   EventRerank           reorder displayed pairs by event identity (needs both)
public sealed class SimilarityOptions
{
    public const string SectionName = "Similarity";

    public bool PerDimensionContract { get; set; }
    public bool SymbolicEventLayer { get; set; }
    public bool EventRerank { get; set; }

    public bool ContractEnabled => PerDimensionContract;
    public bool EventEnabled => SymbolicEventLayer;
    public bool RerankEnabled => PerDimensionContract && SymbolicEventLayer && EventRerank;
}
