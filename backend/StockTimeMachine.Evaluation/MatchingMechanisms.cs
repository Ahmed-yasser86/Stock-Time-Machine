namespace StockTimeMachine.Evaluation;

// Matching-level mechanisms: they decide which clusters correspond before
// scoring, so a single narrative cannot be counted many times.

// 5. Bidirectional best match. Each side scores every cluster by its best
// counterpart, then the two directed scores are combined with a harmonic
// mean: a company that is only half covered cannot borrow the other side's
// score. Shared mass is the smaller of the two matched masses.
public sealed class BidirectionalBestMatchMechanism : ISimilarityMechanism
{
    public string Name => "bidirectional-best-match";

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;

        double aSide = 0, bSide = 0, aMatched = 0, bMatched = 0;
        for (int i = 0; i < n; i++)
        {
            double best = 0;
            for (int j = 0; j < m; j++) best = Math.Max(best, cos[i, j]);
            aSide += p[i] * Math.Max(0, best);
            if (best >= PoolingDefaults.MatchThreshold) aMatched += p[i];
        }
        for (int j = 0; j < m; j++)
        {
            double best = 0;
            for (int i = 0; i < n; i++) best = Math.Max(best, cos[i, j]);
            bSide += q[j] * Math.Max(0, best);
            if (best >= PoolingDefaults.MatchThreshold) bMatched += q[j];
        }
        var overall = aSide + bSide <= 0 ? 0 : 2 * aSide * bSide / (aSide + bSide);
        var shared = Math.Min(aMatched, bMatched);
        return ComparisonResult.Split(Math.Clamp(overall, 0, 1), Math.Clamp(shared, 0, 1));
    }
}

// 6. Hybrid: one-to-one cluster matching (Hungarian) followed by an
// embedding-level refinement of each matched pair over its member articles.
// The refinement averages the best half of the cross-article cosines, so one
// stray article cannot carry a matched pair. Mass is the matched min-weight.
public sealed class HybridRefinementMechanism : ISimilarityMechanism
{
    public string Name => "hybrid-refinement";
    public double MatchThreshold { get; init; } = PoolingDefaults.MatchThreshold;

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;
        var cost = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) cost[i, j] = 1 - cos[i, j];
        var assignment = MechanismMath.Assign(cost);

        double shared = 0, matchedMass = 0;
        for (int i = 0; i < n; i++)
        {
            int j = assignment[i];
            if (j < 0 || cos[i, j] < MatchThreshold) continue;
            var mass = Math.Min(p[i], q[j]);
            shared += mass * Refine(a.Clusters[i], b.Clusters[j], cos[i, j]);
            matchedMass += mass;
        }
        return ComparisonResult.Split(
            Math.Clamp(shared, 0, 1), Math.Clamp(matchedMass, 0, 1));
    }

    private static double Refine(NarrativeCluster x, NarrativeCluster y, double centroidCosine)
    {
        var centroid = Math.Clamp(centroidCosine, 0, 1);
        if (x.Members is not { Count: > 0 } xm || y.Members is not { Count: > 0 } ym)
            return centroid;
        var cross = new List<double>(xm.Count * ym.Count);
        foreach (var u in xm)
            foreach (var v in ym)
                cross.Add(Vectors.Dot(u, v));
        cross.Sort((l, r) => r.CompareTo(l));
        int take = Math.Max(1, cross.Count / 2);
        double topHalf = 0;
        for (int i = 0; i < take; i++) topHalf += cross[i];
        topHalf /= take;
        return Math.Clamp(0.5 * centroid + 0.5 * Math.Clamp(topHalf, 0, 1), 0, 1);
    }
}

// 7. Maximum mean discrepancy with the cosine kernel k(x,y)=(1+cos)/2.
// Discrepancy only: it has no natural matched/unmatched split, so those stay
// NaN rather than being invented.
public sealed class MmdCosineMechanism : ISimilarityMechanism
{
    public string Name => "mmd-cosine";

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Undecomposed(0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        int n = a.Clusters.Count, m = b.Clusters.Count;

        double withinA = 0, withinB = 0, cross = 0;
        for (int i = 0; i < n; i++)
            for (int k = 0; k < n; k++)
                withinA += p[i] * p[k] * Kernel(a.Clusters[i].Vector, a.Clusters[k].Vector);
        for (int j = 0; j < m; j++)
            for (int l = 0; l < m; l++)
                withinB += q[j] * q[l] * Kernel(b.Clusters[j].Vector, b.Clusters[l].Vector);
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
                cross += p[i] * q[j] * Kernel(a.Clusters[i].Vector, b.Clusters[j].Vector);
        var mmdSquared = withinA + withinB - 2 * cross;
        return ComparisonResult.Undecomposed(Math.Clamp(1 - mmdSquared, 0, 1));
    }

    // The plain cosine kernel. The affine form (1+cos)/2 is the same kernel up
    // to a constant shift, but that shift leaves a 0.5 discrepancy floor for
    // fully orthogonal narratives (measured), so the unshifted kernel is used.
    private static double Kernel(double[] x, double[] y) => Vectors.Dot(x, y);
}

// 8. Weighted Jaccard over mutual-nearest cluster matches: a pair counts only
// when each is the other's best at or above the threshold. Set overlap, not
// mass averaging, so duplicate or split clusters cannot inflate it.
public sealed class WeightedJaccardMechanism : ISimilarityMechanism
{
    public string Name => "weighted-jaccard";
    public double MatchThreshold { get; init; } = PoolingDefaults.MatchThreshold;

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;

        var bestForA = new int[n];
        for (int i = 0; i < n; i++)
        {
            int best = 0;
            for (int j = 1; j < m; j++) if (cos[i, j] > cos[i, best]) best = j;
            bestForA[i] = best;
        }
        var bestForB = new int[m];
        for (int j = 0; j < m; j++)
        {
            int best = 0;
            for (int i = 1; i < n; i++) if (cos[i, j] > cos[best, j]) best = i;
            bestForB[j] = best;
        }

        double intersection = 0;
        for (int i = 0; i < n; i++)
        {
            int j = bestForA[i];
            if (bestForB[j] == i && cos[i, j] >= MatchThreshold)
                intersection += Math.Min(p[i], q[j]);
        }
        intersection = Math.Clamp(intersection, 0, 1);
        var overall = intersection <= 0 ? 0 : intersection / (2 - intersection);
        return ComparisonResult.Split(overall, intersection);
    }
}

// 9. Chamfer distance: mean of the two directed best-match averages. It is the
// one-sided average without the symmetry requirement, kept as a contrast to
// the bidirectional mechanism.
public sealed class ChamferMechanism : ISimilarityMechanism
{
    public string Name => "chamfer";

    public ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return ComparisonResult.Split(0, 0);
        var p = Vectors.Weights(a, scheme);
        var q = Vectors.Weights(b, scheme);
        var cos = Vectors.Cosines(a, b);
        int n = a.Clusters.Count, m = b.Clusters.Count;

        double aSide = 0, bSide = 0, aMatched = 0, bMatched = 0;
        for (int i = 0; i < n; i++)
        {
            double best = 0;
            for (int j = 0; j < m; j++) best = Math.Max(best, cos[i, j]);
            aSide += p[i] * Math.Max(0, best);
            if (best >= PoolingDefaults.MatchThreshold) aMatched += p[i];
        }
        for (int j = 0; j < m; j++)
        {
            double best = 0;
            for (int i = 0; i < n; i++) best = Math.Max(best, cos[i, j]);
            bSide += q[j] * Math.Max(0, best);
            if (best >= PoolingDefaults.MatchThreshold) bMatched += q[j];
        }
        var matched = (aMatched + bMatched) / 2;
        return ComparisonResult.Split(
            Math.Clamp((aSide + bSide) / 2, 0, 1), Math.Clamp(matched, 0, 1));
    }
}
