namespace StockTimeMachine;

// Same greedy agglomerative merger as TopicClustering, but over dense
// embedding vectors instead of TF-IDF term weights. Cosine over embeddings
// runs hotter (same-story pairs typically 0.8+), so the threshold is higher
// and lives separately: tuning one must never move the other.
// Deterministic given the same vectors; vectors themselves come from the
// (versioned, non-deterministic) embedding model — hence the AI label.
// Linkage is AVERAGE (mean pairwise cosine), not single linkage (max
// pairwise): single-linkage merging chains distinct narratives through bridge articles (measured:
// a 164-article blob with median pairwise 0.70 and 81% of pairs below the
// threshold). Average linkage keeps the merge bar honest for every member.
//
// Cost: the pairwise matrix is computed once (O(n²·d)); each merge updates
// one row with the exact average-linkage formula (Lance-Williams) instead of
// recomputing every cross-pair cosine. Vectors are expected to share a length.
public static class EmbeddingClustering
{
    public const double SimilarityThreshold = 0.75;

    public static List<List<int>> Cluster(
        IReadOnlyList<float[]> vectors,
        IList<double>? mergeSimilarities = null,
        IList<double>? rejectedTop = null,
        IList<string>? rejectedPairs = null,
        IReadOnlyList<string>? titles = null)
    {
        int n = vectors.Count;
        if (n == 0)
            return new List<List<int>>();

        // Unit-normalize once: cosine is then a plain dot product.
        var unit = new double[n][];
        for (int i = 0; i < n; i++)
        {
            var v = vectors[i];
            double sum = 0;
            for (int k = 0; k < v.Length; k++) sum += (double)v[k] * v[k];
            var norm = Math.Sqrt(sum);
            var u = new double[v.Length];
            if (norm > 0)
                for (int k = 0; k < v.Length; k++) u[k] = v[k] / norm;
            unit[i] = u;
        }

        var sim = new double[n, n];
        for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
                sim[a, b] = sim[b, a] = Dot(unit[a], unit[b]);

        var members = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToList();
        var size = Enumerable.Repeat(1, n).ToArray();
        var alive = Enumerable.Repeat(true, n).ToArray();

        while (true)
        {
            double best = SimilarityThreshold;
            int bestA = -1, bestB = -1;
            for (int a = 0; a < n; a++)
            {
                if (!alive[a]) continue;
                for (int b = a + 1; b < n; b++)
                {
                    if (!alive[b]) continue;
                    if (sim[a, b] > best)
                    {
                        best = sim[a, b];
                        bestA = a;
                        bestB = b;
                    }
                }
            }
            if (bestA < 0)
                break;

            mergeSimilarities?.Add(best);
            // Average linkage update for the merged cluster A∪B:
            // d(k, A∪B) = (|A|·d(k,A) + |B|·d(k,B)) / (|A|+|B|).
            var total = size[bestA] + size[bestB];
            for (int k = 0; k < n; k++)
            {
                if (!alive[k] || k == bestA || k == bestB) continue;
                var merged = (size[bestA] * sim[bestA, k] + size[bestB] * sim[bestB, k]) / total;
                sim[bestA, k] = sim[k, bestA] = merged;
            }
            members[bestA].AddRange(members[bestB]);
            size[bestA] = total;
            alive[bestB] = false;
            members[bestB] = null!;
        }

        var final = Enumerable.Range(0, n).Where(i => alive[i]).ToList();

        // Tuning signal: strongest similarities that still fell below the bar.
        // Logged by callers at Debug; guides threshold changes with evidence.
        if (rejectedTop is not null)
        {
            var near = new List<double>();
            foreach (var s in Pairs(final).Select(p => sim[p.A, p.B]).OrderByDescending(s => s).Take(5))
                rejectedTop.Add(s);
        }
        if (rejectedPairs is not null && titles is not null)
        {
            var near = Pairs(final)
                .Select(p => (Sim: sim[p.A, p.B], Pair: $"{Short(titles[members[p.A][0]])} <> {Short(titles[members[p.B][0]])}"))
                .OrderByDescending(x => x.Sim)
                .Take(5);
            foreach (var (simValue, pair) in near)
                rejectedPairs.Add($"{simValue:F3} | {pair}");
        }

        return final.Select(i => members[i]).OrderByDescending(c => c.Count).ToList();
    }

    private static IEnumerable<(int A, int B)> Pairs(List<int> indexes)
    {
        for (int a = 0; a < indexes.Count; a++)
            for (int b = a + 1; b < indexes.Count; b++)
                yield return (indexes[a], indexes[b]);
    }

    private static double Dot(double[] a, double[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        double dot = 0;
        for (int i = 0; i < n; i++)
            dot += a[i] * b[i];
        return dot;
    }

    private static string Short(string title) =>
        title.Length <= 60 ? title : title.Substring(0, 60);

    public static double Cosine(IReadOnlyList<float> a, IReadOnlyList<float> b)
    {
        double dot = 0, na = 0, nb = 0;
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
        {
            dot += (double)a[i] * b[i];
            na += (double)a[i] * a[i];
            nb += (double)b[i] * b[i];
        }
        return na == 0 || nb == 0 ? 0 : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }
}
