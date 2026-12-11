using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The typed options keep the runner's historical defaults and its
// "non-positive means default" contract.
public class JobsOptionsTests
{
    [Fact]
    public void Defaults_MatchTheRunnerDefaults()
    {
        var options = new JobsOptions();

        Assert.Equal(TimeSpan.FromMinutes(60), options.Timeout);
        Assert.Equal(2, options.EffectiveMaxConcurrent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositiveValues_FallBackToDefaults(double value)
    {
        var options = new JobsOptions { TimeoutMinutes = value, MaxConcurrent = (int)value };

        Assert.Equal(TimeSpan.FromMinutes(60), options.Timeout);
        Assert.Equal(2, options.EffectiveMaxConcurrent);
    }

    [Fact]
    public void PositiveValues_AreUsed()
    {
        var options = new JobsOptions { TimeoutMinutes = 0.5, MaxConcurrent = 5 };

        Assert.Equal(TimeSpan.FromSeconds(30), options.Timeout);
        Assert.Equal(5, options.EffectiveMaxConcurrent);
    }
}
