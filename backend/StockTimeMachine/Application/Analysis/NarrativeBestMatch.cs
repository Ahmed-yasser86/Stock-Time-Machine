namespace StockTimeMachine;

// One narrative in a company's narrative set: a unit vector (a thread pool or
// cluster centroid) and its weight (how much of the company it represents).
// Weights need not be normalized; Compare normalizes them to one.
// Key optionally names the underlying item (for example a cached article id).
// Two units with the same non-null key are the same item seen from both sides
// and never match each other: an item cannot be its own counterpart.
public readonly record struct NarrativeUnit(double[] Vector, double Weight = 1, string? Key = null);

// Bidirectional best match answer. Overall is the symmetric score; Shared is
// the matched narrative mass (the smaller of the two sides' matched masses) and
// Specific is the mass that did not find a counterpart. MatchedMassA/B keep the
// directed masses so an asymmetric comparison stays auditable.
public sealed record NarrativeMatch(
    double Overall,
    double Shared,
    double Specific,
    double MatchedMassA,
    double MatchedMassB)
{
    public static NarrativeMatch Empty { get; } = new(0, 0, 1, 0, 0);
}

// Company-level narrative similarity by bidirectional best match (BBM).
//
// A company's narrative is a weighted set of narrative vectors, not one pooled
// vector. Mean pooling averages every narrative into a single direction, so a
// broad narrative reads as identical to several distinct ones and one heavy
// outlier can drag the whole company vector away. BBM instead lets each side
// score every one of its narratives by its best counterpart on the other side:
//
//   sideA = sum_i p_i * max(0, max_j cos(a_i, b_j))
//   sideB = sum_j q_j * max(0, max_i cos(a_i, b_j))
//   overall = harmonicMean(sideA, sideB)
//
// The harmonic mean is the key bound: a company that is only half covered
// cannot borrow the other side's score (a one-sided average could). Shared mass
// is the smaller matched mass at or above MatchThreshold; Specific is the rest.
// This mirrors the reviewed evaluation mechanism
// (StockTimeMachine.Evaluation.BidirectionalBestMatchMechanism) without a
// project reference: production owns its copy.
public static class NarrativeBestMatch
{
    // A pair counts as matched when its cosine reaches this bar. Chosen on the
    // cosine scale in the pooling evaluation: same-thread pairs sit near 0.8,
    // cross-company content near 0.6, so 0.5 is a deliberately lenient
    // "meaningfully aligned" bar that does not flatter unmatched mass.
    public const double MatchThreshold = 0.5;

    public static NarrativeMatch Compare(
        IReadOnlyList<NarrativeUnit> a, IReadOnlyList<NarrativeUnit> b)
    {
        if (a is null || b is null || a.Count == 0 || b.Count == 0)
            return NarrativeMatch.Empty;

        var (av, ap, ak) = Prepare(a);
        var (bv, bq, bk) = Prepare(b);
        if (av.Length == 0 || bv.Length == 0)
            return NarrativeMatch.Empty;

        double aSide = 0, bSide = 0, aMatched = 0, bMatched = 0;
        for (int i = 0; i < av.Length; i++)
        {
            double best = 0;
            for (int j = 0; j < bv.Length; j++)
                best = Math.Max(best, SameItem(ak[i], bk[j]) ? 0 : Dot(av[i], bv[j]));
            aSide += ap[i] * Math.Max(0, best);
            if (best >= MatchThreshold) aMatched += ap[i];
        }
        for (int j = 0; j < bv.Length; j++)
        {
            double best = 0;
            for (int i = 0; i < av.Length; i++)
                best = Math.Max(best, SameItem(ak[i], bk[j]) ? 0 : Dot(av[i], bv[j]));
            bSide += bq[j] * Math.Max(0, best);
            if (best >= MatchThreshold) bMatched += bq[j];
        }

        var overall = aSide + bSide <= 0 ? 0 : 2 * aSide * bSide / (aSide + bSide);
        var shared = Math.Min(aMatched, bMatched);
        return new NarrativeMatch(
            Math.Clamp(overall, 0, 1),
            Math.Clamp(shared, 0, 1),
            Math.Clamp(1 - shared, 0, 1),
            Math.Clamp(aMatched, 0, 1),
            Math.Clamp(bMatched, 0, 1));
    }

    // Convenience for embedding lists: every vector is one equally weighted
    // narrative. Callers that know narrative sizes should pass NarrativeUnits
    // with explicit weights instead.
    public static IReadOnlyList<NarrativeUnit> Units(IEnumerable<IReadOnlyList<float>> vectors) =>
        vectors.Where(v => v is { Count: > 0 })
            .Select(v => new NarrativeUnit(v.Select(x => (double)x).ToArray()))
            .ToList();

    // Unit-normalizes every vector and normalizes weights to sum one. Empty and
    // zero vectors are dropped; all-zero weights fall back to equal weights so
    // an unweighted set still has a distribution. Keys stay aligned with the
    // kept vectors.
    private static (double[][] Vectors, double[] Weights, string?[] Keys) Prepare(
        IReadOnlyList<NarrativeUnit> units)
    {
        var vectors = new List<double[]>(units.Count);
        var weights = new List<double>(units.Count);
        var keys = new List<string?>(units.Count);
        foreach (var unit in units)
        {
            if (unit.Vector is not { Length: > 0 }) continue;
            var unitVector = Normalize(unit.Vector);
            if (unitVector.All(x => x == 0)) continue;
            vectors.Add(unitVector);
            weights.Add(Math.Max(unit.Weight, 0));
            keys.Add(unit.Key);
        }
        if (vectors.Count == 0)
            return (Array.Empty<double[]>(), Array.Empty<double>(), Array.Empty<string?>());

        var total = weights.Sum();
        if (total <= 0)
            for (int i = 0; i < weights.Count; i++)
                weights[i] = 1.0 / weights.Count;
        else
            for (int i = 0; i < weights.Count; i++)
                weights[i] /= total;
        return (vectors.ToArray(), weights.ToArray(), keys.ToArray());
    }

    // Same non-null key means the same underlying item on both sides.
    private static bool SameItem(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.Ordinal);

    private static double[] Normalize(double[] v)
    {
        double norm = 0;
        for (int i = 0; i < v.Length; i++) norm += v[i] * v[i];
        norm = Math.Sqrt(norm);
        var unit = new double[v.Length];
        if (norm <= 0) return unit;
        for (int i = 0; i < v.Length; i++) unit[i] = v[i] / norm;
        return unit;
    }

    private static double Dot(double[] a, double[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        double dot = 0;
        for (int i = 0; i < n; i++) dot += a[i] * b[i];
        return dot;
    }
}
