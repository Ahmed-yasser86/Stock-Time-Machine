namespace StockTimeMachine;

public enum CircuitState
{
    Closed,
    Open,
    HalfOpen,
}

// Fail-fast guard for a repeatedly failing dependency. Closed admits calls and
// counts consecutive failures; at the threshold it opens and rejects calls for
// a cooldown. When the cooldown elapses, exactly one probe is admitted
// (HalfOpen): success closes the breaker, failure reopens it for another
// cooldown. The clock is injected so the behavior is deterministic in tests.
public sealed class CircuitBreaker
{
    private readonly object _gate = new();
    private readonly int _failureThreshold;
    private readonly TimeSpan _cooldown;
    private readonly Func<DateTimeOffset> _clock;
    private int _failures;
    private DateTimeOffset _openedAt;
    private CircuitState _state = CircuitState.Closed;

    public CircuitBreaker(int failureThreshold, TimeSpan cooldown, Func<DateTimeOffset>? clock = null)
    {
        if (failureThreshold < 1)
            throw new ArgumentOutOfRangeException(nameof(failureThreshold));
        _failureThreshold = failureThreshold;
        _cooldown = cooldown;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public CircuitState State
    {
        get { lock (_gate) return _state; }
    }

    public bool TryEnter()
    {
        lock (_gate)
        {
            if (_state == CircuitState.Closed)
                return true;
            if (_state == CircuitState.Open && _clock() - _openedAt >= _cooldown)
            {
                _state = CircuitState.HalfOpen;
                return true;
            }
            return false;
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _failures = 0;
            _state = CircuitState.Closed;
        }
    }

    public void RecordFailure()
    {
        lock (_gate)
        {
            if (_state == CircuitState.HalfOpen)
            {
                Trip();
                return;
            }
            _failures++;
            if (_failures >= _failureThreshold)
                Trip();
        }
    }

    private void Trip()
    {
        _state = CircuitState.Open;
        _openedAt = _clock();
    }
}
