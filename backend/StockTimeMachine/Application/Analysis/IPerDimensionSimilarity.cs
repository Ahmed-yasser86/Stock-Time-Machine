namespace StockTimeMachine;

// One cached article as the contract sees it. Description is included because
// the lexical event normalizer reads the same title+description text the
// clustering already tokenizes.
public sealed record ThreadMember(string Id, string Title, string Description);

// Everything the contract needs about one thread pair, captured where the
// vectors and documents are still in scope. CrossCosines are the distinct-id
// article-pair cosines; ThreadBbm is the already-computed BBM overall over the
// thread member sets' RAW embedding vectors - thread-level, not event-unit.
public sealed record ThreadSimilarityInput(
    string ASymbol,
    string BSymbol,
    IReadOnlyList<ThreadMember> A,
    IReadOnlyList<ThreadMember> B,
    IReadOnlyList<double> CrossCosines,
    double ThreadBbm);

// Computes the dimension vector for a batch of thread pairs. Batching exists
// for the null percentile: it is a rank inside the comparison's own score
// distribution, so the whole population must be scored before any pair can be
// placed. Pure and deterministic given its inputs.
public interface IPerDimensionSimilarity
{
    IReadOnlyList<SimilarityContract> Build(
        IReadOnlyList<ThreadSimilarityInput> pairs, bool includeEventLayer);
}
