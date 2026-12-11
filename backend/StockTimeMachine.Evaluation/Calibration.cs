namespace StockTimeMachine.Evaluation;

// Score null for one pair: how surprising is the observed score if the two
// companies' narratives were unrelated? The null applies a random orthogonal
// transform (Householder reflections) to the second company. That preserves
// its internal geometry exactly -- cluster count, sizes, pairwise similarities
// -- and only destroys alignment with the first. It is a permutation of
// directions, not a repartition of the pooled clusters: repartitioning was
// measured to manufacture similarity (both halves contain a mix of both
// companies), giving nulls above the observed score even for true matches.
public sealed record CalibrationResult(
    double Observed,
    double NullMedian,
    double NullScale,
    double ZScore,
    double PValue,
    double AnalyticPValue,
    int Permutations,
    bool Degenerate);

public static class NullCalibration
{
    public static NarrativeSet Rotate(NarrativeSet set, Random64 rng, int rounds = 4)
    {
        if (set.IsEmpty) return set;
        int dim = set.Clusters[0].Vector.Length;
        var rotation = new RandomRotation(rng, dim, rounds);

        var clusters = set.Clusters
            .Select(c => new NarrativeCluster(
                rotation.Apply(c.Vector), c.Count,
                c.Members?.Select(member => rotation.Apply(member)).ToList()))
            .ToList();
        return new NarrativeSet(set.Label, clusters);
    }

    // A random orthogonal transform built from rounds of random coordinate
    // pairings and angles. Unlike a few Householder reflections it mixes the
    // whole space (a reflection fixes a d-1 subspace), while staying O(d) per
    // vector and exactly norm- and geometry-preserving.
    private sealed class RandomRotation
    {
        private readonly List<(int I, int J, double Cos, double Sin)>[] _rounds;

        public RandomRotation(Random64 rng, int dim, int rounds)
        {
            _rounds = new List<(int, int, double, double)>[rounds];
            for (int r = 0; r < rounds; r++)
            {
                var order = Enumerable.Range(0, dim).ToArray();
                rng.Shuffle(order);
                var pairs = new List<(int, int, double, double)>();
                for (int k = 0; k + 1 < dim; k += 2)
                {
                    var angle = rng.NextDouble() * 2 * Math.PI;
                    pairs.Add((order[k], order[k + 1], Math.Cos(angle), Math.Sin(angle)));
                }
                _rounds[r] = pairs;
            }
        }

        public double[] Apply(double[] vector)
        {
            var result = vector.ToArray();
            foreach (var round in _rounds)
                foreach (var (i, j, cos, sin) in round)
                {
                    var x = result[i];
                    var y = result[j];
                    result[i] = cos * x - sin * y;
                    result[j] = sin * x + cos * y;
                }
            return result;
        }
    }

    // The null company set for every permutation, built once and shared by all
    // mechanisms evaluated on the same pair.
    public static IReadOnlyList<NarrativeSet> Rotations(
        NarrativeSet set, int count, ulong seed, int rounds = 4)
    {
        var rng = new Random64(seed);
        var result = new List<NarrativeSet>(count);
        for (int r = 0; r < count; r++) result.Add(Rotate(set, rng, rounds));
        return result;
    }

    public static CalibrationResult FromScores(double observed, IReadOnlyList<double> nulls)
    {
        if (nulls.Count == 0)
            return new CalibrationResult(observed, 0, 0, 0, 1, 0.5, 0, true);
        var median = Stats.Median(nulls);
        var mad = Stats.Mad(nulls);
        double scale = mad;
        if (scale <= 1e-12)
        {
            var mean = Stats.Mean(nulls);
            double variance = 0;
            foreach (var value in nulls) variance += (value - mean) * (value - mean);
            scale = Math.Sqrt(variance / Math.Max(1, nulls.Count));
        }
        var degenerate = scale <= 1e-12;
        var z = degenerate ? 0 : (observed - median) / scale;
        int atLeast = nulls.Count(value => value >= observed - 1e-12);
        var pValue = (1.0 + atLeast) / (nulls.Count + 1.0);
        // Fitted-normal tail: no 1/(B+1) resolution floor, so BH over a large
        // pair family can still reject. Assumes the null is normal on the
        // score scale, which the KS check on these very p-values audits.
        var analytic = 1 - Stats.NormalCdf(z);
        return new CalibrationResult(observed, median, scale, z, pValue, analytic, nulls.Count, degenerate);
    }

    public static CalibrationResult Run(
        ISimilarityMechanism mechanism, NarrativeSet a, NarrativeSet b,
        WeightScheme scheme, int permutations, ulong seed)
    {
        if (a.IsEmpty || b.IsEmpty)
            return new CalibrationResult(0, 0, 0, 0, 1, 0.5, permutations, true);
        var observed = mechanism.Compare(a, b, scheme).Overall;
        var nulls = Rotations(b, permutations, seed)
            .Select(rotated => mechanism.Compare(a, rotated, scheme).Overall)
            .ToList();
        return FromScores(observed, nulls);
    }
}
