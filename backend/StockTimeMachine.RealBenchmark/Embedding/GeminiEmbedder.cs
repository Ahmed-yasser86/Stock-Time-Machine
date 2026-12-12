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
// wire copy cost nothing, and the cache is appended before the next request is
// made, so a restart never re-spends quota on work that already succeeded.
// Pacing, Retry-After handling and exponential backoff live in
// RateLimitPolicy; the spend ceiling lives in CostBudget. No production code
// is referenced or changed.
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
    private readonly RateLimitPolicy _policy;
    private readonly CostBudget? _budget;
    private readonly MinuteTokenWindow _window;
    private readonly DailyRequestBudget _daily;
    private readonly string _retryLogPath;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly int _batchSize;
    private readonly int _maxChunks;
    private long _nextStartTicks;
    private long _requests;
    private long _cacheHits;
    private long _chunks;
    private long _tokenMilli;
    private int _longHintStreak;

    public GeminiEmbedder(
        string apiKey, string model, string cachePath,
        RateLimitPolicy? policy = null, int maxChunks = 2500, int batchSize = 16,
        CostBudget? budget = null)
    {
        _apiKey = apiKey;
        _model = model;
        _cachePath = cachePath;
        _policy = policy ?? new RateLimitPolicy();
        _maxChunks = maxChunks;
        _batchSize = Math.Max(1, batchSize);
        _budget = budget;
        var directory = Path.GetDirectoryName(Path.GetFullPath(cachePath))!;
        _window = new MinuteTokenWindow(_policy.TokensPerMinute);
        _daily = new DailyRequestBudget(_policy.RequestsPerDay, Path.Combine(directory, "embedding-quota.json"));
        _retryLogPath = Path.Combine(directory, "embedding-429-log.jsonl");
        LoadCache();
    }

    public string Model => _model;
    public long Requests => Interlocked.Read(ref _requests);
    public long CacheHits => Interlocked.Read(ref _cacheHits);
    public long Chunks => Interlocked.Read(ref _chunks);
    public double EstimatedTokens => Interlocked.Read(ref _tokenMilli) / 1000.0;
    public double EstimatedUsd => EstimatedTokens / 1_000_000 * UsdPerMillionTokens;
    public int CacheEntries => _cache.Count;
    public TimeSpan WallTime => DateTimeOffset.UtcNow - _startedAt;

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
            var key = CacheKey(_model, chunks[i]);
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
            // Cap and budget are checked against the planned request, but only
            // committed after it succeeds, so a failed attempt is not billed
            // and does not consume the chunk allowance.
            if (Interlocked.Read(ref _chunks) + batch.Count > _maxChunks)
                throw new InvalidOperationException($"embedding chunk cap {_maxChunks} exceeded; raise --max-chunks deliberately");
            var tokens = batch.Sum(x => x.Chunk.Length / 4.0);
            if (_budget is not null && _budget.WouldExceed(tokens))
                throw new CostCapExceededException(
                    $"cost cap ${_budget.CapUsd:F4} reached: spent ${_budget.SpentUsd:F4}, next batch {tokens:F0} tokens");
            var vectors = await RequestBatchAsync(batch.Select(x => x.Chunk).ToList(), ct);
            Interlocked.Add(ref _chunks, batch.Count);
            Interlocked.Add(ref _tokenMilli, (long)(tokens * 1000));
            _budget?.Charge(tokens);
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
        var payload = JsonSerializer.Serialize(new
        {
            requests = chunks.Select(chunk => new
            {
                model = $"models/{_model}",
                content = new { parts = new[] { new { text = chunk } } },
            }).ToArray(),
        });
        using var response = await SendWithRetryAsync(
            () => JsonRequest($"{BaseUrl}/{_model}:batchEmbedContents?key={_apiKey}", payload),
            status => status is HttpStatusCode.BadRequest or HttpStatusCode.NotFound,
            chunks.Sum(c => c.Length / 4.0), ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            // Batch endpoint unavailable for this model/key: same vectors,
            // one request per chunk.
            return await RequestSinglesAsync(chunks, ct);
        }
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
            var payload = JsonSerializer.Serialize(new
            {
                model = $"models/{_model}",
                content = new { parts = new[] { new { text = chunk } } },
            });
            using var response = await SendWithRetryAsync(
                () => JsonRequest($"{BaseUrl}/{_model}:embedContent?key={_apiKey}", payload), null,
                chunk.Length / 4.0, ct);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            vectors.Add(doc.RootElement.GetProperty("embedding").GetProperty("values")
                .EnumerateArray().Select(v => v.GetSingle()).ToArray());
        }
        return vectors;
    }

    private static HttpRequestMessage JsonRequest(string url, string payload) =>
        new(HttpMethod.Post, url) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };

    // One logical request with strict retries. Every attempt passes the quota
    // gate (pacing, 30k tokens/minute, daily request cap), gets a fresh
    // HttpRequestMessage, and on a transient failure waits for the retry
    // ladder. A 429 is never treated as progress: no vector is stored for it.
    // acceptStatus lets the batch path hand a 400/404 back to its fallback.
    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> factory, Func<HttpStatusCode, bool>? acceptStatus,
        double estimatedTokens, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            await QuotaGateAsync(estimatedTokens, ct);
            using var request = factory();
            Interlocked.Increment(ref _requests);
            var response = await _http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return response;
            if (acceptStatus is not null && acceptStatus(response.StatusCode)) return response;

            var body = await response.Content.ReadAsStringAsync(ct);
            var status = (int)response.StatusCode;
            var retryable = IsRetryable(response.StatusCode);
            TimeSpan? serverDelay = null;
            if (response.Headers.RetryAfter is { } header)
                serverDelay = ResolveRetryAfter(header.Delta, header.Date, DateTimeOffset.UtcNow);
            var bodyDelay = RetryDelay(body);
            if (bodyDelay is { } fromBody && (serverDelay is null || fromBody > serverDelay))
                serverDelay = fromBody;
            var delay = _policy.DelayFor(attempt, serverDelay);
            response.Dispose();
            if (!retryable)
                throw new InvalidOperationException($"Gemini request failed with HTTP {status}: {body.Trim()}");

            RetryLog.Append(_retryLogPath, new RetryRecord(
                DateTimeOffset.UtcNow.ToString("o"), attempt, status,
                serverDelay?.TotalSeconds ?? 0, delay.TotalSeconds,
                EstimatedTokens, Requests, RetryLog.ClassifyWindow(serverDelay), Excerpt(body)));
            _longHintStreak = serverDelay is { } hint && hint >= TimeSpan.FromHours(1) ? _longHintStreak + 1 : 0;

            if (attempt > _policy.MaxRetries)
                throw new QuotaExhaustedException(
                    $"Gemini request failed after {attempt} attempts with HTTP {status}; " +
                    $"next retry in {delay}. Server said: {body.Trim()}");
            var max = _policy.MaxRetries == int.MaxValue ? "resume" : _policy.MaxRetries.ToString();
            Console.WriteLine(
                $"  HTTP {status} (attempt {attempt}, max {max}): waiting {delay.TotalSeconds:F0}s" +
                (serverDelay is { } requested ? $" (server requested {requested.TotalSeconds:F0}s)" : "") +
                $", tokens spent {EstimatedTokens:F0}, requests {Requests} ...");

            if (_policy.MaxRetries == int.MaxValue && _longHintStreak >= _policy.AttemptsBeforeDailyWait)
            {
                _longHintStreak = 0;
                await WaitForDailyResetAsync(ct);
                continue;
            }
            await SleepAsync(delay, ct);
        }
    }

    // Only reached after many consecutive multi-hour 429 hints: at that point
    // the daily request quota really is exhausted and the 07:59:59Z reset is the
    // only thing that can unblock the run. Logged loudly, never silent.
    private async Task WaitForDailyResetAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var reset = new DateTimeOffset(now.Year, now.Month, now.Day, 7, 59, 59, TimeSpan.Zero);
        if (reset <= now) reset = reset.AddDays(1);
        var wait = reset - now + TimeSpan.FromSeconds(5);
        Console.WriteLine(
            $"  daily request quota appears exhausted after {_policy.AttemptsBeforeDailyWait} multi-hour 429s; " +
            $"waiting until the 07:59:59Z reset ({reset:u}, {wait.TotalHours:F1}h)");
        await SleepAsync(wait, ct);
    }

    private static string Excerpt(string body) =>
        body.Length <= 400 ? body.Trim() : body[..400].Trim();

    private async Task SleepAsync(TimeSpan delay, CancellationToken ct)
    {
        var remaining = delay;
        while (remaining > TimeSpan.Zero)
        {
            var slice = remaining < _policy.MaxSleepSlice ? remaining : _policy.MaxSleepSlice;
            await Task.Delay(slice, ct);
            remaining -= slice;
        }
    }

    // Retry-After can be a delta or an HTTP date; the longer of the two (and of
    // the body's retryDelay) is the one that must be honoured.
    public static TimeSpan? ResolveRetryAfter(TimeSpan? delta, DateTimeOffset? date, DateTimeOffset now)
    {
        TimeSpan? result = delta;
        if (date is { } when)
        {
            var wait = when - now;
            if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
            if (result is null || wait > result) result = wait;
        }
        return result;
    }

    public static bool IsRetryable(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests
            or HttpStatusCode.RequestTimeout
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    // Content-addressed cache identity: the model is part of the key so a
    // different embedding space never reuses a vector.
    public static string CacheKey(string model, string chunk) => Hash(model + "\n" + chunk);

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

    // Admission control for one request: waits until the request-start spacing,
    // the 30k tokens/minute window and the daily request budget all allow it,
    // then reserves all three atomically so retries or concurrent calls cannot
    // oversubscribe a window.
    private async Task QuotaGateAsync(double tokens, CancellationToken ct)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_paceLock)
            {
                var now = DateTimeOffset.UtcNow;
                var nowTicks = now.UtcTicks;
                var start = Math.Max(nowTicks, _nextStartTicks);
                var paceWait = TimeSpan.FromTicks(start - nowTicks);
                var tokenWait = _window.RequiredWait(now + paceWait, tokens);
                wait = tokenWait > paceWait ? tokenWait : paceWait;
                if (wait <= TimeSpan.Zero)
                {
                    if (!_daily.TryReserve(now))
                        throw new QuotaExhaustedException(
                            $"daily request budget {_daily.Cap} exhausted for quota day {_daily.Day}; " +
                            "wait for the 07:59:59Z reset");
                    _nextStartTicks = nowTicks + _policy.MinInterval.Ticks;
                    _window.Commit(now, tokens);
                    return;
                }
            }
            await SleepAsync(wait < _policy.MaxSleepSlice ? wait : _policy.MaxSleepSlice, ct);
        }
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
