using StockTimeMachine.Evaluation;

namespace StockTimeMachine.RealBenchmark;

// Turns articles into the weighted-centroid NarrativeSet the production
// mechanisms consume, using the production average-linkage clustering.
public static class SetBuilder
{
    public static NarrativeSet Build(string label, IReadOnlyList<string> articleIds, ArticleEmbeddingStore store)
    {
        var vectors = articleIds
            .Where(store.Contains)
            .Select(id => store[id])
            .ToList();
        if (vectors.Count == 0) return new NarrativeSet(label, Array.Empty<NarrativeCluster>());
        var clusters = EmbeddingClustering.Cluster(vectors);
        var narrative = new List<NarrativeCluster>();
        foreach (var members in clusters)
        {
            var unitMembers = members.Select(i => Unit(vectors[i])).ToList();
            var centroid = new double[vectors[0].Length];
            foreach (var member in unitMembers)
                for (int k = 0; k < centroid.Length; k++)
                    centroid[k] += member[k];
            narrative.Add(new NarrativeCluster(centroid, members.Count, unitMembers));
        }
        return new NarrativeSet(label, narrative);
    }

    public static double[] Unit(float[] vector)
    {
        double norm = 0;
        for (int i = 0; i < vector.Length; i++) norm += (double)vector[i] * vector[i];
        norm = Math.Sqrt(norm);
        var unit = new double[vector.Length];
        if (norm <= 0) return unit;
        for (int i = 0; i < vector.Length; i++) unit[i] = vector[i] / norm;
        return unit;
    }
}
