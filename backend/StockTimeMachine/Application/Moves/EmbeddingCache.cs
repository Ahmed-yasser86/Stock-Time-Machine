using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Read-through vector cache: repeat views reuse stored vectors instead of
// re-spending provider quota. Keyed by article id + embedding model, so a
// model change cleanly misses instead of mixing vector spaces. A corrupt
// cached row or a failed cache read is treated as a miss, never fatal.
public sealed class EmbeddingCache
{
    private readonly IAiCacheRepository _cache;
    private readonly IGeminiClient _gemini;
    private readonly ILogger<EmbeddingCache> _logger;

    public EmbeddingCache(IAiCacheRepository cache, IGeminiClient gemini, ILogger<EmbeddingCache> logger)
    {
        _cache = cache;
        _gemini = gemini;
        _logger = logger;
    }

    public async Task<IReadOnlyList<float[]>> GetOrEmbedAsync(
        IReadOnlyList<NewsArticle> docs, Action<int, int>? onProgress, CancellationToken ct)
    {
        var model = _gemini.EmbeddingModel;
        var vectors = new float[docs.Count][];
        var missingIdx = new List<int>();
        int done = 0;
        // One key-set read for the whole document set (was one round-trip each).
        IReadOnlyDictionary<string, ArticleEmbedding> cached;
        try
        {
            cached = await _cache.GetEmbeddings(docs.Select(d => d.Id), model, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Embedding cache read failed; treating the set as uncached");
            cached = new Dictionary<string, ArticleEmbedding>(StringComparer.Ordinal);
        }
        for (int i = 0; i < docs.Count; i++)
        {
            float[]? hit = null;
            if (cached.TryGetValue(docs[i].Id, out var row))
            {
                try
                {
                    hit = JsonSerializer.Deserialize<float[]>(row.VectorJson);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Cached embedding unreadable for {Article}; re-embedding", docs[i].Id);
                }
            }
            if (hit is { Length: > 0 })
            {
                vectors[i] = hit;
                onProgress?.Invoke(++done, docs.Count);
            }
            else
            {
                missingIdx.Add(i);
            }
        }
        if (missingIdx.Count > 0)
        {
            var fresh = await _gemini.EmbedAsync(
                missingIdx.Select(i => $"{docs[i].Title} {docs[i].Description}").ToList(), ct);
            onProgress?.Invoke(docs.Count, docs.Count);
            for (int k = 0; k < missingIdx.Count; k++)
                vectors[missingIdx[k]] = fresh[k];
            try
            {
                await _cache.StoreEmbeddings(missingIdx.Select((idx, k) => new ArticleEmbedding
                {
                    ArticleId = docs[idx].Id,
                    Model = model,
                    VectorJson = JsonSerializer.Serialize(fresh[k]),
                    CachedAt = DateTime.UtcNow,
                }), ct);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Embedding cache store failed for the fresh batch");
            }
            _logger.LogInformation("Embedded {Fresh}/{Total} articles ({Model}); rest served from cache",
                missingIdx.Count, docs.Count, model);
        }
        return vectors;
    }
}
