namespace StockTimeMachine.RealBenchmark;

// Clustering agreement and a deterministic average-linkage cutter used to ask
// whether a mechanism's geometry preserves the human event groups.
public static class ClusteringMetrics
{
    public static double NormalizedMutualInformation(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count || a.Count == 0) return 0;
        int n = a.Count;
        var ca = Counts(a);
        var cb = Counts(b);
        var joint = new Dictionary<(int, int), int>();
        for (int i = 0; i < n; i++)
        {
            var key = (a[i], b[i]);
            joint[key] = joint.TryGetValue(key, out var c) ? c + 1 : 1;
        }
        double H(int[] counts)
        {
            double h = 0;
            foreach (var c in counts)
            {
                if (c == 0) continue;
                var p = c / (double)n;
                h -= p * Math.Log(p);
            }
            return h;
        }
        var ha = H(ca.Values.ToArray());
        var hb = H(cb.Values.ToArray());
        double mutual = 0;
        foreach (var ((x, y), c) in joint)
        {
            var pxy = c / (double)n;
            var px = ca[x] / (double)n;
            var py = cb[y] / (double)n;
            mutual += pxy * Math.Log(pxy / (px * py));
        }
        var denominator = (ha + hb) / 2;
        return denominator <= 0 ? 0 : mutual / denominator;
    }

    private static Dictionary<int, int> Counts(IReadOnlyList<int> labels)
    {
        var counts = new Dictionary<int, int>();
        foreach (var label in labels) counts[label] = counts.TryGetValue(label, out var c) ? c + 1 : 1;
        return counts;
    }

    // Average-linkage agglomeration over a similarity matrix, cut at k.
    // Deterministic: ties break on the lowest cluster index.
    public static IReadOnlyList<int> AverageLinkageToK(double[,] similarity, int k)
    {
        int n = similarity.GetLength(0);
        if (n == 0) return Array.Empty<int>();
        k = Math.Clamp(k, 1, n);
        var clusters = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToList();
        while (clusters.Count > k)
        {
            int bestA = 0, bestB = 1;
            double best = double.NegativeInfinity;
            for (int a = 0; a < clusters.Count; a++)
                for (int b = a + 1; b < clusters.Count; b++)
                {
                    double sum = 0;
                    foreach (var x in clusters[a])
                        foreach (var y in clusters[b])
                            sum += similarity[x, y];
                    var average = sum / (clusters[a].Count * clusters[b].Count);
                    if (average > best)
                    {
                        best = average;
                        bestA = a;
                        bestB = b;
                    }
                }
            clusters[bestA].AddRange(clusters[bestB]);
            clusters.RemoveAt(bestB);
        }
        var labels = new int[n];
        for (int c = 0; c < clusters.Count; c++)
            foreach (var index in clusters[c]) labels[index] = c;
        return labels;
    }
}
