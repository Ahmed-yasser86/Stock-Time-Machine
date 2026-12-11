using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StockTimeMachine.RealBenchmark;

// Production-compatible Gemini embedding client for the research harness:
// same model, same 1000-character chunking and mean pooling as
// GeminiClient.EmbedTextAsync. Requests are batched through batchEmbedContents
// (same model and vectors, fewer HTTP requests against the free-tier daily
// request quota); if the endpoint is rejected the client falls back to
// embedContent. Every chunk is cached by content hash so reruns and duplicated
// wire copy cost nothing. No production code is referenced or changed.
public sealed class GeminiEmbedder : IDisposable
{
    public const int MaxEmbedChars = 1000;
    private const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/models";
    private const double UsdPerMillionTokens = 0.20;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly string _apiKey;
    private readonly string _model;
    private readonly string _cachePath;
    private readonly ConcurrentDictionary<string, float[]> _cache = new(StringComparer.Ordinal);
    private readonly object _cacheLock = new();
    private readonly object _paceLock = new();
    private readonly int _batchSize;
    private readonly bool _waitForQuota;
    private readonly int _maxChunks;
    private long _nextStartTicks;
    private int _delayMs;
    private long _requests;
    private long _cacheHits;
    private long _chunks;
    private long _tokenMilli;
    private int _quotaWaits;

    public GeminiEmbedder(
        string apiKey, string model, string cachePath,
        int delayMs = 500, int maxChunks = 2500, int batchSize = 16, bool waitForQuota = false)
    {
        _apiKey = apiKey;
        _model = model;
        _cachePath = cachePath;
        _delayMs = delayMs;
        _maxChunks = maxChunks;
        _batchSize = Math.Max(1, batchSize);
        _waitForQuota = waitForQuota;
        LoadCache();
    }

    public string Model => _model;
    public long Requests => Interlocked.Read(ref _requests);
    public long CacheHits => Interlocked.Read(ref _cacheHits);
    public long Chunks => Interlocked.Read(ref _chunks);
    public double EstimatedTokens => Interlocked.Read(ref _tokenMilli) / 1000.0;
    public double EstimatedUsd => EstimatedTokens / 1_000_000 * UsdPerMillionTokens;
    public int CacheEntries => _cache.Count;

    private void LoadCache()
    {
        if (!File.Exists(_cachePath)) return;
        foreach (var line in File.ReadLines(_cachePath))
        {
            if (line.Trim().Length == 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var key = doc.RootElement.GetProperty("k").GetString();
                var model = doc.RootElement.GetProperty("m").GetString();
                var payload = doc.RootElement.GetProperty("v").GetString();
                if (key is null || payload is null || model != _model) continue;
                _cache[key] = Decode(payload);
            }
            catch (JsonException)
            {
                // A truncated tail line is ignored; the cache is append-only.
            }
        }
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        var chunks = Chunk(text).ToList();
        if (chunks.Count == 0) chunks.Add("");
        var vectors = await EmbedChunksAsync(chunks, ct);
        var pooled = new float[vectors[0].Length];
        foreach (var vector in vectors)
        {
            if (vector.Length != pooled.Length)
                throw new InvalidOperationException("Embedding dimensions changed mid-text.");
            for (int i = 0; i < pooled.Length; i++) pooled[i] += vector[i];
        }
        for (int i = 0; i < pooled.Length; i++) pooled[i] /= vectors.Count;
        return pooled;
    }

    private async Task<IReadOnlyList<float[]>> EmbedChunksAsync(IReadOnlyList<string> chunks, CancellationToken ct)
    {
        var result = new float[chunks.Count][];
        var missing = new List<(int Index, string Chunk, string Key)>();
        for (int i = 0; i < chunks.Count; i++)
        {
            var key = Hash(_model + "\n" + chunks[i]);
            if (_cache.TryGetValue(key, out var cached))
            {
                Interlocked.Increment(ref _cacheHits);
                Interlocked.Increment(ref _chunks);
                result[i] = cached;
            }
            else
            {
                missing.Add((i, chunks[i], key));
            }
        }

        for (int start = 0; start < missing.Count; start += _batchSize)
        {
            var batch = missing.Skip(start).Take(_batchSize).ToList();
            var count = Interlocked.Add(ref _chunks, batch.Count);
            if (count > _maxChunks)
                throw new InvalidOperationException($"embedding chunk cap {_maxChunks} exceeded; raise --max-chunks deliberately");
            Interlocked.Add(ref _tokenMilli, (long)(batch.Sum(x => x.Chunk.Length / 4.0) * 1000));
            var vectors = await RequestBatchAsync(batch.Select(x => x.Chunk).ToList(), ct);
            for (int i = 0; i < batch.Count; i++)
            {
                Store(batch[i].Key, vectors[i]);
                result[batch[i].Index] = vectors[i];
            }
        }
        return result;
    }

    private async Task<IReadOnlyList<float[]>> RequestBatchAsync(IReadOnlyList<string> chunks, CancellationToken ct)
    {
        await PaceAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{BaseUrl}/{_model}:batchEmbedContents?key={_apiKey}");
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            requests = chunks.Select(chunk => new
            {
                model = $"models/{_model}",
                content = new { parts = new[] { new { text = chunk } } },
            }).ToArray(),
        }), Encoding.UTF8, "application/json");
        Interlocked.Increment(ref _requests);
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            // Batch endpoint unavailable for this model/key: same vectors,
            // one request per chunk.
            return await RequestSinglesAsync(chunks, ct);
        }
        await EnsureSuccessAsync(response, ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("embeddings").EnumerateArray()
            .Select(e => e.GetProperty("values").EnumerateArray().Select(v => v.GetSingle()).ToArray())
            .ToList();
    }

    private async Task<IReadOnlyList<float[]>> RequestSinglesAsync(IReadOnlyList<string> chunks, CancellationToken ct)
    {
        var vectors = new List<float[]>();
        foreach (var chunk in chunks)
        {
            await PaceAsync(ct);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{BaseUrl}/{_model}:embedContent?key={_apiKey}");
            request.Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = $"models/{_model}",
                content = new { parts = new[] { new { text = chunk } } },
            }), Encoding.UTF8, "application/json");
            Interlocked.Increment(ref _requests);
            using var response = await _http.SendAsync(request, ct);
            await EnsureSuccessAsync(response, ct);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            vectors.Add(doc.RootElement.GetProperty("embedding").GetProperty("values")
                .EnumerateArray().Select(v => v.GetSingle()).ToArray());
        }
        return vectors;
    }

    // A 429 is either a short burst limit (retry seconds) or the free-tier
    // daily cap (retry hours). With --wait-for-quota the client sleeps for the
    // server-stated delay and continues; otherwise it fails loudly with the
    // server's own explanation instead of pretending the run completed.
    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode != HttpStatusCode.TooManyRequests)
            response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(ct);
        var wait = RetryDelay(body) ?? response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30);
        if (!_waitForQuota || _quotaWaits >= 1)
            throw new InvalidOperationException($"Gemini quota exhausted; retry after {wait}. Server said: {body.Trim()}");
        if (wait > TimeSpan.FromHours(13))
            throw new InvalidOperationException($"Gemini quota retry delay {wait} exceeds the 13h cap. Server said: {body.Trim()}");
        _quotaWaits++;
        Console.WriteLine($"  quota exhausted: waiting {wait} until {DateTime.UtcNow + wait:u} (server-stated; one wait per run)");
        await Task.Delay(wait + TimeSpan.FromSeconds(60), ct);
        await EnsureSuccessAsync(await ResendAsync(response.RequestMessage!, ct), ct);
    }

    private async Task<HttpResponseMessage> ResendAsync(HttpRequestMessage original, CancellationToken ct)
    {
        var clone = new HttpRequestMessage(original.Method, original.RequestUri);
        if (original.Content is not null)
        {
            var payload = await original.Content.ReadAsStringAsync(ct);
            clone.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        }
        Interlocked.Increment(ref _requests);
        return await _http.SendAsync(clone, ct);
    }

    public static TimeSpan? RetryDelay(string errorBody)
    {
        var match = Regex.Match(errorBody, "\"retryDelay\"\\s*:\\s*\"(\\d+(?:\\.\\d+)?)s\"");
        if (match.Success) return TimeSpan.FromSeconds(double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        match = Regex.Match(errorBody, @"retry in ((?:\d+h)?(?:\d+m)?(?:[\d.]+s)?)");
        if (!match.Success || match.Groups[1].Value.Length == 0) return null;
        var text = match.Groups[1].Value;
        var hours = Regex.Match(text, @"(\d+)h");
        var minutes = Regex.Match(text, @"(\d+)m");
        var seconds = Regex.Match(text, @"([\d.]+)s");
        return TimeSpan.FromHours(hours.Success ? int.Parse(hours.Groups[1].Value) : 0)
            + TimeSpan.FromMinutes(minutes.Success ? int.Parse(minutes.Groups[1].Value) : 0)
            + TimeSpan.FromSeconds(seconds.Success ? double.Parse(seconds.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0);
    }

    private async Task PaceAsync(CancellationToken ct)
    {
        long waitTicks;
        lock (_paceLock)
        {
            var now = DateTime.UtcNow.Ticks;
            var start = Math.Max(now, _nextStartTicks);
            _nextStartTicks = start + TimeSpan.FromMilliseconds(_delayMs).Ticks;
            waitTicks = start - now;
        }
        if (waitTicks > 0) await Task.Delay(TimeSpan.FromTicks(waitTicks), ct);
    }

    private void Store(string key, float[] vector)
    {
        if (!_cache.TryAdd(key, vector)) return;
        lock (_cacheLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var line = JsonSerializer.Serialize(new { k = key, m = _model, v = Encode(vector) });
            File.AppendAllText(_cachePath, line + "\n");
        }
    }

    private static IEnumerable<string> Chunk(string text)
    {
        if (text.Length <= MaxEmbedChars)
        {
            yield return text;
            yield break;
        }
        for (int i = 0; i < text.Length; i += MaxEmbedChars)
            yield return text.Substring(i, Math.Min(MaxEmbedChars, text.Length - i));
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32].ToLowerInvariant();

    private static string Encode(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    private static float[] Decode(string payload)
    {
        var bytes = Convert.FromBase64String(payload);
        var vector = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
        return vector;
    }

    public void Dispose() => _http.Dispose();
}
