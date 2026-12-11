using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

// Deterministic narrative fixtures for the pooling study: unit vectors in a
// small dimension with exact, known cosines (orthogonal by construction).
internal static class Sets
{
    public static double[] Axis(int dim, int index)
    {
        var v = new double[dim];
        v[index] = 1;
        return v;
    }

    // A vector at cosine `c` from Axis(index) inside a second axis.
    public static double[] AtCosine(int dim, int index, int other, double c)
    {
        var v = new double[dim];
        v[index] = c;
        v[other] = Math.Sqrt(Math.Max(0, 1 - c * c));
        return v;
    }

    public static NarrativeCluster Cluster(double[] v, double count = 1, IReadOnlyList<double[]>? members = null) =>
        new(v, count, members);

    public static NarrativeSet Set(string label, params NarrativeCluster[] clusters) =>
        new(label, clusters);
}
