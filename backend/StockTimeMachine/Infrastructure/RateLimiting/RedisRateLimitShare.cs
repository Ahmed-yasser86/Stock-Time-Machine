using StackExchange.Redis;

namespace StockTimeMachine;

// Redis-backed IRateLimitShare. Two atomic Lua scripts:
// - spacing: a "next allowed instant" key (PX-expiring, so a dead pod cannot
//   wedge the budget forever);
// - tokens: a refilling bucket in a hash, capped at the per-minute rate.
// Both are idempotent under concurrency: N pods behave like one limiter.
public sealed class RedisRateLimitShare : IRateLimitShare, IDisposable
{
    private const string SpacingScript = @"
local now = tonumber(ARGV[1])
local delay = tonumber(ARGV[2])
local nextAt = tonumber(redis.call('GET', KEYS[1]) or '0')
if now < nextAt then return math.floor(nextAt - now) end
redis.call('SET', KEYS[1], now + delay, 'PX', delay + 5000)
return 0";

    private const string TokenScript = @"
local now = tonumber(ARGV[1])
local want = tonumber(ARGV[2])
local rate = tonumber(ARGV[3])
local state = redis.call('HMGET', KEYS[1], 'tokens', 'at')
local have = tonumber(state[1])
local at = tonumber(state[2])
if have == nil then have = rate; at = now end
have = math.min(rate, have + (now - at) / 60000.0 * rate)
if have < want then
  local wait = (want - have) / rate * 60000.0
  redis.call('HSET', KEYS[1], 'tokens', have, 'at', now)
  redis.call('PEXPIRE', KEYS[1], 120000)
  return math.ceil(wait)
end
redis.call('HSET', KEYS[1], 'tokens', have - want, 'at', now)
redis.call('PEXPIRE', KEYS[1], 120000)
return 0";

    private readonly ConnectionMultiplexer _mux;
    private readonly IDatabase _db;

    public RedisRateLimitShare(string connection)
    {
        _mux = ConnectionMultiplexer.Connect(connection);
        _db = _mux.GetDatabase();
    }

    public async Task<TimeSpan> ReserveSpacingAsync(string scope, int delayMs, CancellationToken ct = default)
    {
        if (delayMs <= 0)
            return TimeSpan.Zero;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var wait = (long)await _db.ScriptEvaluateAsync(
            SpacingScript,
            new RedisKey[] { $"stm:rate:{scope}:next" },
            new RedisValue[] { now, delayMs });
        return TimeSpan.FromMilliseconds(wait);
    }

    public async Task<TimeSpan> ReserveTokensAsync(string scope, double tokens, double tokensPerMinute, CancellationToken ct = default)
    {
        if (tokens <= 0 || tokensPerMinute <= 0)
            return TimeSpan.Zero;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var wait = (long)await _db.ScriptEvaluateAsync(
            TokenScript,
            new RedisKey[] { $"stm:rate:{scope}:budget" },
            new RedisValue[] { now, tokens, tokensPerMinute });
        return TimeSpan.FromMilliseconds(wait);
    }

    public void Dispose() => _mux.Dispose();
}
