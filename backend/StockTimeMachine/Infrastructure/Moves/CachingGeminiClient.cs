using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Brief caching decorator: a brief for identical (model, prompt) inputs is
// deterministic, so a repeat request must not re-spend model tokens. Failures
// and empty briefs are never cached. The prompt version in the key is the only
// invalidation mechanism: bump it when prompt wording or rules change.
public sealed class CachingGeminiClient : IGeminiClient, IDisposable
{
    // Part of every key: changing a brief prompt's shape or rules changes the
    // version here, and every previously cached brief becomes a miss.
    public const string PromptVersion = "brief-v1";

    // Dedicated cache is bounded by entry count, not bytes: one brief is one
    // unit, and the oldest entries are evicted past the limit.
    public const int MaxCachedBriefs = 256;

    private static readonly TimeSpan Ttl = TimeSpan.FromHours(1);

    private readonly IGeminiClient _inner;
    private readonly IMemoryCache _cache;
    private readonly ILogger<CachingGeminiClient> _logger;

    public CachingGeminiClient(IGeminiClient inner, ILogger<CachingGeminiClient> logger)
    {
        _inner = inner;
        _logger = logger;
        // A dedicated instance: the shared IMemoryCache has no SizeLimit, and
        // setting a per-entry Size on it would throw.
        _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = MaxCachedBriefs });
    }

    public bool IsEnabled => _inner.IsEnabled;
    public string SummaryModel => _inner.SummaryModel;
    public string EmbeddingModel => _inner.EmbeddingModel;

    // The prompt is the canonical serialization of every input the model sees,
    // so hashing it (with the model id and prompt version) covers inputs too.
    public static string CacheKey(string model, string promptVersion, string prompt)
    {
        var material = $"{model}\n{promptVersion}\n{prompt}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }

    public async Task<ClusterBrief?> SummarizeClusterAsync(string prompt, CancellationToken ct = default)
    {
        var key = CacheKey(_inner.SummaryModel, PromptVersion, prompt);
        if (_cache.TryGetValue(key, out ClusterBrief? cached) && cached is not null)
        {
            _logger.LogInformation("Gemini brief cache hit ({Key})", key[..12]);
            return Copy(cached);
        }
        var brief = await _inner.SummarizeClusterAsync(prompt, ct);
        if (IsCacheable(brief))
            _cache.Set(key, Copy(brief!), new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = Ttl,
                Size = 1,
            });
        return brief;
    }

    private static bool IsCacheable(ClusterBrief? brief) =>
        brief is not null &&
        (!string.IsNullOrWhiteSpace(brief.Summary) || brief.KeyPoints.Count > 0);

    // Callers decorate the returned brief (a gist appends to Model), so cache
    // entries are never handed out by reference.
    private static ClusterBrief Copy(ClusterBrief brief) => new()
    {
        Summary = brief.Summary,
        KeyPoints = new List<string>(brief.KeyPoints),
        Model = brief.Model,
    };

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default) =>
        _inner.EmbedAsync(texts, ct);

    public Task<IReadOnlyList<NoteIssue>> ReviewNoteAsync(string prompt, CancellationToken ct = default) =>
        _inner.ReviewNoteAsync(prompt, ct);

    public Task<IReadOnlyList<RelevanceVerdict>> ClassifyRelevanceAsync(string prompt, CancellationToken ct = default) =>
        _inner.ClassifyRelevanceAsync(prompt, ct);

    public Task<string?> GenerateJsonAsync(string prompt, CancellationToken ct = default) =>
        _inner.GenerateJsonAsync(prompt, ct);

    public void Dispose() => (_cache as IDisposable)?.Dispose();
}
