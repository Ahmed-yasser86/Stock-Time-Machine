namespace StockTimeMachine;

// Cross-process share of one provider budget. Replicas reserve spacing and
// token budget atomically so the aggregate rate stays within policy as the
// deployment scales, instead of multiplying it per pod.
public interface IRateLimitShare
{
    // Zero when reserved; otherwise how long to wait before retrying.
    Task<TimeSpan> ReserveSpacingAsync(string scope, int delayMs, CancellationToken ct = default);

    // Zero when reserved; otherwise how long until enough tokens accumulate.
    Task<TimeSpan> ReserveTokensAsync(string scope, double tokens, double tokensPerMinute, CancellationToken ct = default);
}
