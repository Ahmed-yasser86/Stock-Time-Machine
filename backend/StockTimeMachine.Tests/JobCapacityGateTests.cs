using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Background investigations must be bounded: an unbounded number of detached
// jobs would exhaust threads, memory and provider quota.
public class JobCapacityGateTests
{
    [Fact]
    public void TryEnter_BeyondCapacity_IsRejectedUntilAJobExits()
    {
        using var gate = new JobCapacityGate(1);

        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());

        gate.Exit();
        Assert.True(gate.TryEnter());
    }

    [Fact]
    public void Constructor_NonPositiveCapacity_ClampsToOne()
    {
        using var gate = new JobCapacityGate(0);
        Assert.Equal(1, gate.Capacity);
    }
}
