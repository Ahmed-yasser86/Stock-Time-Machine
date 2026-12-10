using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// A provider that keeps failing must stop being hammered: once the breaker
// opens, calls fail fast until a cooldown elapses, then a single probe decides
// whether to close again. Time is injected so none of this depends on the wall
// clock.
public class CircuitBreakerTests
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private CircuitBreaker NewBreaker(int threshold = 3, int cooldownSeconds = 30) =>
        new(threshold, TimeSpan.FromSeconds(cooldownSeconds), () => _now);

    [Fact]
    public void Closed_AllowsCalls()
    {
        var breaker = NewBreaker();

        Assert.True(breaker.TryEnter());
        Assert.Equal(CircuitState.Closed, breaker.State);
    }

    [Fact]
    public void OpensAfterThresholdConsecutiveFailures()
    {
        var breaker = NewBreaker(threshold: 3);

        for (var i = 0; i < 2; i++)
        {
            Assert.True(breaker.TryEnter());
            breaker.RecordFailure();
            Assert.Equal(CircuitState.Closed, breaker.State);
        }

        Assert.True(breaker.TryEnter());
        breaker.RecordFailure();

        Assert.Equal(CircuitState.Open, breaker.State);
        Assert.False(breaker.TryEnter());
    }

    [Fact]
    public void SuccessResetsTheFailureCount()
    {
        var breaker = NewBreaker(threshold: 3);

        breaker.TryEnter(); breaker.RecordFailure();
        breaker.TryEnter(); breaker.RecordFailure();
        breaker.TryEnter(); breaker.RecordSuccess();

        // Two more failures would have opened it if the count had not reset.
        breaker.TryEnter(); breaker.RecordFailure();
        breaker.TryEnter(); breaker.RecordFailure();

        Assert.Equal(CircuitState.Closed, breaker.State);
    }

    [Fact]
    public void Open_RejectsUntilCooldownElapses()
    {
        var breaker = Open(NewBreaker(cooldownSeconds: 30));

        _now = _now.AddSeconds(29);
        Assert.False(breaker.TryEnter());

        _now = _now.AddSeconds(2);
        Assert.True(breaker.TryEnter());
        Assert.Equal(CircuitState.HalfOpen, breaker.State);
    }

    [Fact]
    public void HalfOpen_AllowsOnlyOneProbe()
    {
        var breaker = Open(NewBreaker(cooldownSeconds: 30));
        _now = _now.AddSeconds(31);

        Assert.True(breaker.TryEnter());
        Assert.False(breaker.TryEnter());
    }

    [Fact]
    public void ProbeSuccess_ClosesTheBreaker()
    {
        var breaker = Open(NewBreaker(cooldownSeconds: 30));
        _now = _now.AddSeconds(31);
        breaker.TryEnter();

        breaker.RecordSuccess();

        Assert.Equal(CircuitState.Closed, breaker.State);
        Assert.True(breaker.TryEnter());
    }

    [Fact]
    public void ProbeFailure_ReopensForAnotherCooldown()
    {
        var breaker = Open(NewBreaker(cooldownSeconds: 30));
        _now = _now.AddSeconds(31);
        breaker.TryEnter();

        breaker.RecordFailure();

        Assert.Equal(CircuitState.Open, breaker.State);
        Assert.False(breaker.TryEnter());
        _now = _now.AddSeconds(31);
        Assert.True(breaker.TryEnter());
    }

    private CircuitBreaker Open(CircuitBreaker breaker)
    {
        // Drive it open without relying on the threshold value.
        while (breaker.TryEnter())
            breaker.RecordFailure();
        Assert.Equal(CircuitState.Open, breaker.State);
        return breaker;
    }
}
