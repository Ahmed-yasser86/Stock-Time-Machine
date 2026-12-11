namespace StockTimeMachine.Evaluation;

// Distribution-level mechanisms: they treat a company as a weighted
// distribution over cluster centroids and compare the distributions.
// Threshold for calling a transported pair a match. Chosen on the cosine
// scale: real same-thread pairs sit near 0.8, cross-company content near 0.6;
// 0.5 is a deliberately lenient "meaningfully aligned" bar so the unmatched
// mass is not flattered.
public static class PoolingDefaults
{
    public const double MatchThreshold = 0.5;
}

// 1. Baseline: weighted mean of cluster centroids, L2-normalized, cosine.
// This is the representation the production case vector uses.
public sealed class MeanPoolMechanism : ISimilarityMechanism
{
    public string Name => "mean-pool";

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Undecomposed(0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var ma = new double[a.Clusters[0].Vector.Length];
        for (int i = 0; i < a.Clusters.Count; i++)
            for (int k = 0; k < ma.Length; k++) ma[k] += p[i] * a.Clusters[i].Vector[k];
        var mb = new double[b.Clusters[0].Vector.Length];
        for (int j = 0; j < b.Clusters.Count; j++)
            for (int k = 0; k < mb.Length; k++) mb[k] += q[j] * b.Clusters[j].Vector[k];
        ma = Vectors.Unit(ma);
        mb = Vectors.Unit(mb);
        return ComparisonResult.Undecomposed(Math.Clamp(Vectors.Dot(ma, mb), -1, 1));
    }
}

// 2. Balanced entropic Sinkhorn OT. Every unit of mass must move, which is why
// its score compresses toward 0.5 for unrelated companies: the plan has to
// match the unmatched too. Shared/unmatched split uses the match threshold.
public sealed class SinkhornMechanism : ISimilarityMechanism
{
    public string Name => "sinkhorn";
    public double Epsilon { get; init; } = 0.05;
    public int MaxIterations { get; init; } = 500;

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;
        var cost = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) cost[i, j] = (1 - cos[i, j]) / 2;
        var plan = MechanismMath.Sinkhorn(cost, p, q, Epsilon, MaxIterations);
        double transportCost = 0, shared = 0, matchedMass = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
            {
                double t = plan[i, j];
                transportCost += t * cost[i, j];
                if (cos[i, j] >= PoolingDefaults.MatchThreshold)
                {
                    matchedMass += t;
                    shared += t * Math.Max(0, cos[i, j]);
                }
            }
        var overall = Math.Clamp(1 - transportCost, 0, 1);
        return new ComparisonResult(overall, Math.Clamp(shared, 0, 1), Math.Clamp(1 - matchedMass, 0, 1), true);
    }
}

// 3. Partial OT: transport exactly a fraction of the mass through a dummy-node
// construction, leaving the rest unmatched. Overall is the mean cosine over
// the transported mass, which can look high when only a fraction matched;
// Specific is what exposes that, so read both.
public sealed class PartialOtMechanism : ISimilarityMechanism
{
    public string Name => "partial-ot";
    public double TransportedMass { get; init; } = 0.5;
    // Must sit inside the real cost range (0..1) or the dummy is never chosen
    // and partial OT collapses to balanced Sinkhorn -- measured, not assumed.
    public double UnmatchedPenalty { get; init; } = 0.3;
    public double Epsilon { get; init; } = 0.05;
    public int MaxIterations { get; init; } = 500;

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;
        double mass = Math.Clamp(TransportedMass, 0, 1);

        int size = n + m + 1;
        var source = new double[size];
        var sink = new double[size];
        for (int i = 0; i < n; i++) source[i] = mass * p[i];
        source[n + m] = 1 - mass;
        for (int j = 0; j < m; j++) sink[n + j] = mass * q[j];
        sink[n + m] = 1 - mass;
        var cost = new double[size, size];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) cost[i, n + j] = (1 - cos[i, j]) / 2;
        for (int i = 0; i < n; i++) cost[i, n + m] = UnmatchedPenalty;
        for (int j = 0; j < m; j++) cost[n + m, n + j] = UnmatchedPenalty;
        cost[n + m, n + m] = 0;

        var plan = MechanismMath.Sinkhorn(cost, source, sink, Epsilon, MaxIterations);
        double transported = 0, weightedCos = 0, shared = 0, matchedMass = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
            {
                double t = plan[i, n + j];
                transported += t;
                weightedCos += t * cos[i, j];
                if (cos[i, j] >= PoolingDefaults.MatchThreshold)
                {
                    matchedMass += t;
                    shared += t * Math.Max(0, cos[i, j]);
                }
            }
        if (transported <= 1e-12) return ComparisonResult.Split(0, 0);
        var overall = Math.Clamp(weightedCos / transported, 0, 1);
        var sharedNormalized = Math.Clamp(shared / transported, 0, 1);
        return new ComparisonResult(overall, sharedNormalized, Math.Clamp(1 - matchedMass, 0, 1), true);
    }
}

// 4. Unbalanced OT with KL-relaxed marginals: mass is not forced to move, so
// unrelated narratives can stay unmatched instead of being paired at high
// cost. Overall is the matched similarity mass, Specific the untransported
// share.
public sealed class UnbalancedOtMechanism : ISimilarityMechanism
{
    public string Name => "unbalanced-ot";
    public double Epsilon { get; init; } = 0.05;
    public double Penalty { get; init; } = 0.1;
    public int MaxIterations { get; init; } = 1000;

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;
        var cost = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) cost[i, j] = (1 - cos[i, j]) / 2;
        var plan = MechanismMath.UnbalancedSinkhorn(cost, p, q, Epsilon, Penalty, MaxIterations);
        double weightedCos = 0, shared = 0, matchedMass = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
            {
                double t = plan[i, j];
                weightedCos += t * cos[i, j];
                if (cos[i, j] >= PoolingDefaults.MatchThreshold)
                {
                    matchedMass += t;
                    shared += t * Math.Max(0, cos[i, j]);
                }
            }
        return new ComparisonResult(
            Math.Clamp(weightedCos, 0, 1),
            Math.Clamp(shared, 0, 1),
            Math.Clamp(1 - matchedMass, 0, 1),
            true);
    }
}
