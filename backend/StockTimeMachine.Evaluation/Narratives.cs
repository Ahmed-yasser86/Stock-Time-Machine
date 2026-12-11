namespace StockTimeMachine.Evaluation;

// A company's narrative representation for the pooling study: a weighted set
// of cluster centroids. Weight is the cluster's article count (or a transform
// of it); every mechanism decides how to use it. Vectors are unit-normalized
// on construction so cosine is a plain dot product and cost matrices are
// comparable across mechanisms.
public sealed class NarrativeCluster
{
    public double[] Vector { get; }
    public double Count { get; }
    // Optional article-level members (unit vectors) for embedding-level
    // refinement. Null when the corpus only provides cluster centroids.
    public IReadOnlyList<double[]>? Members { get; }

    public NarrativeCluster(double[] vector, double count, IReadOnlyList<double[]>? members = null)
    {
        Vector = Vectors.Unit(vector);
        Count = Math.Max(count, 0);
        Members = members;
    }

    public double Weight(WeightScheme scheme) => scheme switch
    {
        WeightScheme.Equal => 1,
        WeightScheme.SqrtArticles => Math.Sqrt(Count),
        _ => Count,
    };
}

public enum WeightScheme
{
    Articles,
    SqrtArticles,
    Equal,
}

public sealed class NarrativeSet
{
    public string Label { get; }
    public IReadOnlyList<NarrativeCluster> Clusters { get; }

    public NarrativeSet(string label, IReadOnlyList<NarrativeCluster> clusters)
    {
        Label = label;
        Clusters = clusters;
    }

    public bool IsEmpty => Clusters.Count == 0;

    public NarrativeSet WithClusters(IReadOnlyList<NarrativeCluster> clusters) => new(Label, clusters);
}

// One mechanism's answer. Overall is the ranking score. Shared is the
// matched-narrative similarity mass and Specific is the company-specific
// (unmatched) mass; Decomposed=false means the mechanism cannot separate them
// (mean pooling), and Shared/Specific are NaN rather than a guessed split.
public sealed record ComparisonResult(double Overall, double Shared, double Specific, bool Decomposed)
{
    public static ComparisonResult Undecomposed(double overall) =>
        new(overall, double.NaN, double.NaN, false);

    public static ComparisonResult Split(double overall, double shared) =>
        new(overall, shared, 1 - shared, true);
}

public interface ISimilarityMechanism
{
    string Name { get; }
    ComparisonResult Compare(NarrativeSet a, NarrativeSet b, WeightScheme scheme);
}

internal static class Vectors
{
    public static double[] Unit(ReadOnlySpan<double> v)
    {
        double norm = 0;
        for (int i = 0; i < v.Length; i++) norm += v[i] * v[i];
        norm = Math.Sqrt(norm);
        var unit = new double[v.Length];
        if (norm <= 0) return unit;
        for (int i = 0; i < v.Length; i++) unit[i] = v[i] / norm;
        return unit;
    }

    public static double Dot(double[] a, double[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        double dot = 0;
        for (int i = 0; i < n; i++) dot += a[i] * b[i];
        return dot;
    }

    // Weight vector from a company's clusters. All-zero counts fall back to
    // equal weights so an unweighted corpus still has a distribution.
    public static double[] Weights(NarrativeSet set, WeightScheme scheme)
    {
        var w = new double[set.Clusters.Count];
        double total = 0;
        for (int i = 0; i < w.Length; i++)
        {
            w[i] = set.Clusters[i].Weight(scheme);
            total += w[i];
        }
        if (total <= 0)
        {
            for (int i = 0; i < w.Length; i++) w[i] = w.Length == 0 ? 0 : 1.0 / w.Length;
            return w;
        }
        for (int i = 0; i < w.Length; i++) w[i] /= total;
        return w;
    }

    // Pairwise cosine matrix between two cluster sets.
    public static double[,] Cosines(NarrativeSet a, NarrativeSet b)
    {
        var m = new double[a.Clusters.Count, b.Clusters.Count];
        for (int i = 0; i < a.Clusters.Count; i++)
            for (int j = 0; j < b.Clusters.Count; j++)
                m[i, j] = Dot(a.Clusters[i].Vector, b.Clusters[j].Vector);
        return m;
    }
}
