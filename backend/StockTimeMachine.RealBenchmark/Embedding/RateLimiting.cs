using System.Globalization;
using System.Text.Json;

namespace StockTimeMachine.RealBenchmark;

// Strict pacing and retry policy for the embedding resume loop.
// - MinInterval spaces request starts.
// - TokensPerMinute mirrors the production `gemini-embed` rate policy
//   (backend/StockTimeMachine ... RateLimits:gemini-embed:TokensPerMinute =
//   30000) and is enforced by MinuteTokenWindow.
// - RequestsPerDay mirrors the free-tier daily request cap.
// - Backoff is a ladder (default 90s -> 120s -> 180s). A server Retry-After is
//   honoured only up to MaxHonoredRetryAfter: the 30k TPM window recycles about
//   every minute, so sleeping for a multi-hour hint wastes the whole window.
// The policy is a pure value object so the arithmetic is unit-testable.
public sealed record RateLimitPolicy
{
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    public int MaxRetries { get; init; }
    public TimeSpan MaxHonoredRetryAfter { get; init; } = TimeSpan.FromSeconds(90);
    public IReadOnlyList<TimeSpan> RetryLadder { get; init; } = new[]
    {
        TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(180),
    };
    // Consecutive 429s with a multi-hour hint before the daily reset is assumed.
    public int AttemptsBeforeDailyWait { get; init; } = 20;
    public double TokensPerMinute { get; init; } = 30_000;
    public int RequestsPerDay { get; init; } = 1_000;
    public TimeSpan MaxSleepSlice { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan LadderFor(int attempt) =>
        RetryLadder[Math.Clamp(attempt - 1, 0, RetryLadder.Count - 1)];

    public TimeSpan DelayFor(int attempt, TimeSpan? serverRetryAfter)
    {
        var ladder = LadderFor(attempt);
        if (serverRetryAfter is not { } server) return ladder;
        var honored = server > MaxHonoredRetryAfter ? MaxHonoredRetryAfter : server;
        return honored > ladder ? honored : ladder;
    }

    // --rate is requests per minute; the minimum interval is its reciprocal.
    public static TimeSpan IntervalForRate(int requestsPerMinute) =>
        requestsPerMinute <= 0
            ? throw new ArgumentOutOfRangeException(nameof(requestsPerMinute), "rate must be positive")
            : TimeSpan.FromSeconds(60.0 / requestsPerMinute);
}

// Sliding one-minute token budget. Estimated tokens are text length / 4 (the
// production client chunks at 1000 characters, and ~4 characters per token is
// the same estimate the embedder reports for cost). A request is reserved
// before it is sent, so concurrent or retried requests can never oversubscribe
// the minute.
public sealed class MinuteTokenWindow
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly double _tokensPerMinute;
    private readonly Queue<(DateTimeOffset At, double Tokens)> _entries = new();

    public MinuteTokenWindow(double tokensPerMinute)
    {
        if (tokensPerMinute <= 0) throw new ArgumentOutOfRangeException(nameof(tokensPerMinute));
        _tokensPerMinute = tokensPerMinute;
    }

    public double TokensPerMinute => _tokensPerMinute;

    public TimeSpan RequiredWait(DateTimeOffset now, double tokens)
    {
        if (tokens > _tokensPerMinute)
            throw new ArgumentOutOfRangeException(nameof(tokens),
                $"a single request of {tokens:F0} tokens exceeds the {_tokensPerMinute:F0} tokens/minute budget");
        Evict(now);
        var used = _entries.Sum(e => e.Tokens);
        if (used + tokens <= _tokensPerMinute) return TimeSpan.Zero;
        var need = used + tokens - _tokensPerMinute;
        double freed = 0;
        foreach (var entry in _entries)
        {
            freed += entry.Tokens;
            if (freed < need) continue;
            var wait = entry.At + Window - now;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        return TimeSpan.Zero;
    }

    public void Commit(DateTimeOffset now, double tokens)
    {
        Evict(now);
        _entries.Enqueue((now, tokens));
    }

    private void Evict(DateTimeOffset now)
    {
        while (_entries.Count > 0 && now - _entries.Peek().At >= Window) _entries.Dequeue();
    }
}

// Persisted per-quota-day request counter. The Gemini free tier resets at
// 07:59:59Z, so the quota day is the UTC date shifted by eight hours (the day
// rolls at 08:00Z). The counter is shared across restarts by a small JSON file
// beside the embedding cache.
public sealed class DailyRequestBudget
{
    private readonly int _cap;
    private readonly string? _path;
    private readonly object _lock = new();
    private string _day = "";
    private int _used;

    public DailyRequestBudget(int cap, string? statePath = null)
    {
        if (cap <= 0) throw new ArgumentOutOfRangeException(nameof(cap));
        _cap = cap;
        _path = statePath;
        Load();
    }

    public int Cap => _cap;
    public string Day { get { lock (_lock) return _day; } }
    public int Used { get { lock (_lock) return _used; } }

    public bool TryReserve(DateTimeOffset now)
    {
        lock (_lock)
        {
            var day = QuotaDay(now);
            if (_day != day) { _day = day; _used = 0; }
            if (_used >= _cap) { Save(); return false; }
            _used++;
            Save();
            return true;
        }
    }

    public static string QuotaDay(DateTimeOffset now) =>
        now.ToUniversalTime().AddHours(-8).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void Load()
    {
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            _day = document.RootElement.GetProperty("day").GetString() ?? "";
            _used = document.RootElement.GetProperty("requests").GetInt32();
        }
        catch (JsonException)
        {
            // A corrupt counter is treated as absent; the cap is re-checked per request.
        }
    }

    private void Save()
    {
        if (_path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(new { day = _day, requests = _used }));
    }
}

// One machine-readable 429 record. requestedWaitSeconds is what the server
// asked for; honoredWaitSeconds is what was actually slept; window classifies
// which budget the hint points at.
public sealed record RetryRecord(
    string AtUtc,
    int Attempt,
    int HttpStatus,
    double RequestedWaitSeconds,
    double HonoredWaitSeconds,
    double TokensSpent,
    long RequestsMade,
    string Window,
    string Error);

public static class RetryLog
{
    public static string ClassifyWindow(TimeSpan? requested) =>
        requested is { } wait && wait >= TimeSpan.FromHours(1)
            ? "daily-request-quota-suspected"
            : "tokens-per-minute-or-burst";

    public static void Append(string path, RetryRecord record)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        lock (typeof(RetryLog))
            File.AppendAllText(path, JsonSerializer.Serialize(record, Persistence.Options) + "\n");
    }
}

// Hard spend ceiling for one run. Tokens are charged only after a request
// succeeds, so a failed attempt is never billed. The price is the published
// per-million-token list price; the run itself may be on the free tier.
public sealed class CostBudget
{
    private readonly double _capUsd;
    private readonly double _usdPerMillionTokens;
    private double _tokens;

    public CostBudget(double capUsd, double usdPerMillionTokens)
    {
        if (capUsd <= 0) throw new ArgumentOutOfRangeException(nameof(capUsd));
        _capUsd = capUsd;
        _usdPerMillionTokens = usdPerMillionTokens;
    }

    public double CapUsd => _capUsd;
    public double Tokens => _tokens;
    public double SpentUsd => _tokens / 1_000_000 * _usdPerMillionTokens;
    public double RemainingUsd => _capUsd - SpentUsd;

    public bool WouldExceed(double tokens) =>
        (_tokens + tokens) / 1_000_000 * _usdPerMillionTokens > _capUsd;

    public void Charge(double tokens)
    {
        if (WouldExceed(tokens))
            throw new CostCapExceededException(
                $"cost cap ${_capUsd:F4} would be exceeded: spent ${SpentUsd:F4} + {tokens:F0} tokens " +
                $"(${tokens / 1_000_000 * _usdPerMillionTokens:F4})");
        _tokens += tokens;
    }
}

public sealed class CostCapExceededException : Exception
{
    public CostCapExceededException(string message) : base(message) { }
}

public sealed class QuotaExhaustedException : Exception
{
    public QuotaExhaustedException(string message) : base(message) { }
}
