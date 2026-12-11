using System.Text.Json;

namespace StockTimeMachine.Evaluation;

// Reader for the read-only corpus exports used by the scientific audit:
// embeddings.txt lines are `articleId|SYMBOL|[json array of 3072 floats]`.
// Prices and reactions are not needed for the pooling question.
public sealed record CorpusArticle(string Id, string Symbol, float[] Vector);

public static class Corpus
{
    public static IReadOnlyList<CorpusArticle> ReadEmbeddings(string path)
    {
        var articles = new List<CorpusArticle>();
        foreach (var line in File.ReadLines(path))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            var first = trimmed.IndexOf('|');
            var second = trimmed.IndexOf('|', first + 1);
            if (first < 0 || second < 0) continue;
            var id = trimmed[..first];
            var symbol = trimmed[(first + 1)..second];
            var vector = ParseVector(trimmed[(second + 1)..]);
            if (vector.Length > 0) articles.Add(new CorpusArticle(id, symbol, vector));
        }
        return articles;
    }

    private static float[] ParseVector(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var values = new List<float>();
            foreach (var element in document.RootElement.EnumerateArray())
                values.Add((float)element.GetDouble());
            return values.ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<float>();
        }
    }

    // Cluster one company's articles with the production average-linkage
    // clustering, then represent each thread by its normalized centroid and
    // keep the member vectors for embedding-level refinement.
    public static NarrativeSet BuildCompany(string symbol, IReadOnlyList<CorpusArticle> articles)
    {
        var vectors = articles.Select(a => a.Vector).ToList();
        var clusters = EmbeddingClustering.Cluster(vectors);
        var narrativeClusters = new List<NarrativeCluster>();
        foreach (var members in clusters)
        {
            var memberVectors = members.Select(i => Unit(articles[i].Vector)).ToList();
            var centroid = new double[articles[0].Vector.Length];
            foreach (var member in memberVectors)
                for (int k = 0; k < centroid.Length; k++) centroid[k] += member[k];
            narrativeClusters.Add(new NarrativeCluster(centroid, members.Count, memberVectors));
        }
        return new NarrativeSet(symbol, narrativeClusters);
    }

    public static IReadOnlyList<NarrativeSet> BuildCompanies(IReadOnlyList<CorpusArticle> articles) =>
        articles.GroupBy(a => a.Symbol)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => BuildCompany(g.Key, g.ToList()))
            .ToList();

    // Two random halves of the same company: a same-company pair is the weak
    // positive oracle (same material, independently clustered), a cross-company
    // pair the negative. Identity, not narrative sharing, is what it measures.
    public static IReadOnlyList<(NarrativeSet A, NarrativeSet B, bool SameCompany)> BuildHalfPairs(
        IReadOnlyList<CorpusArticle> articles, int splits, ulong seed)
    {
        var pairs = new List<(NarrativeSet, NarrativeSet, bool)>();
        var bySymbol = articles.GroupBy(a => a.Symbol).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        for (int split = 0; split < splits; split++)
        {
            var rng = new Random64(seed + (ulong)split);
            var halves = new Dictionary<string, (List<CorpusArticle> First, List<CorpusArticle> Second)>();
            foreach (var group in bySymbol)
            {
                var shuffled = group.ToList();
                rng.Shuffle(shuffled);
                var cut = shuffled.Count / 2;
                halves[group.Key] = (shuffled.Take(cut).ToList(), shuffled.Skip(cut).ToList());
            }
            // Cluster each half once per split; pairs reuse the cached sets.
            var firstSets = new Dictionary<string, NarrativeSet>();
            var secondSets = new Dictionary<string, NarrativeSet>();
            foreach (var group in bySymbol)
            {
                if (halves[group.Key].First.Count < 2 || halves[group.Key].Second.Count < 2) continue;
                firstSets[group.Key] = BuildCompany(group.Key, halves[group.Key].First);
                secondSets[group.Key] = BuildCompany(group.Key, halves[group.Key].Second);
            }
            foreach (var group in bySymbol)
            {
                if (!firstSets.ContainsKey(group.Key)) continue;
                pairs.Add((firstSets[group.Key], secondSets[group.Key], true));
            }
            for (int i = 0; i < bySymbol.Count; i++)
                for (int j = i + 1; j < bySymbol.Count; j++)
                {
                    var left = bySymbol[i].Key;
                    var right = bySymbol[j].Key;
                    if (!firstSets.ContainsKey(left) || !firstSets.ContainsKey(right)) continue;
                    pairs.Add((firstSets[left], firstSets[right], false));
                }
        }
        return pairs;
    }

    // Remove the shared mean direction and renormalize. The pooling problem is
    // partly this anisotropy: every company's mean points the same way, which
    // inflates raw cosines and makes a rotation null look anti-conservative.
    // Research transformation only -- it is reported, not adopted in production.
    public static IReadOnlyList<CorpusArticle> Center(IReadOnlyList<CorpusArticle> articles)
    {
        if (articles.Count == 0) return articles;
        int dim = articles[0].Vector.Length;
        var mean = new double[dim];
        foreach (var article in articles)
        {
            var unit = Unit(article.Vector);
            for (int k = 0; k < dim; k++) mean[k] += unit[k];
        }
        for (int k = 0; k < dim; k++) mean[k] /= articles.Count;

        var centered = new List<CorpusArticle>(articles.Count);
        foreach (var article in articles)
        {
            var unit = Unit(article.Vector);
            var v = new double[dim];
            for (int k = 0; k < dim; k++) v[k] = unit[k] - mean[k];
            var norm = Math.Sqrt(v.Sum(x => x * x));
            var output = new float[dim];
            if (norm > 0)
                for (int k = 0; k < dim; k++) output[k] = (float)(v[k] / norm);
            centered.Add(new CorpusArticle(article.Id, article.Symbol, output));
        }
        return centered;
    }

    private static double[] Unit(float[] vector)
    {
        double norm = 0;
        for (int i = 0; i < vector.Length; i++) norm += (double)vector[i] * vector[i];
        norm = Math.Sqrt(norm);
        var unit = new double[vector.Length];
        if (norm <= 0) return unit;
        for (int i = 0; i < vector.Length; i++) unit[i] = vector[i] / norm;
        return unit;
    }

    // Cross-company near-duplicates (syndicated wire stories). They are the
    // pairs the production comparison excludes at >= 0.999.
    public static int CountNearDuplicates(IReadOnlyList<CorpusArticle> articles, double threshold = 0.999)
    {
        var units = articles.Select(a => Unit(a.Vector)).ToList();
        int count = 0;
        for (int i = 0; i < units.Count; i++)
            for (int j = i + 1; j < units.Count; j++)
            {
                if (articles[i].Symbol == articles[j].Symbol) continue;
                if (Vectors.Dot(units[i], units[j]) >= threshold) count++;
            }
        return count;
    }
}
