using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class SentimentCalibrationTests
{
    private static SentimentObservation Obs(double confidence, double score, double nextReturn) =>
        new(confidence, score, nextReturn);

    [Fact]
    public void Evaluate_Empty_ReportsNothing()
    {
        var result = SentimentCalibration.Evaluate(Array.Empty<SentimentObservation>());

        Assert.Equal(0, result.N);
        Assert.Empty(result.Bins);
    }

    [Fact]
    public void Evaluate_AlwaysLabelsDirectionAsAPriceProxy()
    {
        var result = SentimentCalibration.Evaluate(new[] { Obs(0.9, 0.5, 1.0) });

        // Never a claim of sentiment accuracy: the only label available is
        // next-day price direction.
        Assert.Contains("price proxy", result.LabelNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not sentiment ground truth", result.LabelNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_PerfectDirectionalCalls_BrierZero()
    {
        // score +1 -> p(up)=1 with an up day; score -1 -> p(up)=0 with a down day.
        var result = SentimentCalibration.Evaluate(new[]
        {
            Obs(0.9, 1.0, 2.0), Obs(0.9, 1.0, 1.0),
            Obs(0.9, -1.0, -1.0), Obs(0.9, -1.0, -2.0),
        });

        Assert.Equal(0.0, result.Brier, 10);
    }

    [Fact]
    public void Evaluate_Brier_MatchesHandComputation()
    {
        // p(up) = (score+1)/2. Two observations: (0.5, up) and (0.5, down)
        // -> ((0.5-1)^2 + (0.5-0)^2)/2 = (0.25 + 0.25)/2 = 0.25.
        var result = SentimentCalibration.Evaluate(new[]
        {
            Obs(0.8, 0.0, 1.0), Obs(0.8, 0.0, -1.0),
        });

        Assert.Equal(0.25, result.Brier, 10);
    }

    [Fact]
    public void Evaluate_SkipsBinsBelowMinimumCount_ButKeepsTheirN()
    {
        // One confidence bin gets 3 observations (below the 10 floor).
        var result = SentimentCalibration.Evaluate(new[]
        {
            Obs(0.05, 0.4, 1.0), Obs(0.05, 0.2, -1.0), Obs(0.05, 0.1, 1.0),
        });

        var thin = Assert.Single(result.Bins);
        Assert.Equal(3, thin.N);
        Assert.False(thin.Reported);
        Assert.Null(thin.ObservedUpRate);
    }

    [Fact]
    public void Evaluate_ReportsReliabilityForBinsAtTheFloor()
    {
        var observations = Enumerable.Range(0, 10)
            .Select(i => Obs(0.95, 0.6, i < 7 ? 1.0 : -1.0))
            .ToList();

        var result = SentimentCalibration.Evaluate(observations);

        var bin = Assert.Single(result.Bins);
        Assert.True(bin.Reported);
        Assert.Equal(10, bin.N);
        Assert.Equal(0.7, bin.ObservedUpRate!.Value, 10);
        Assert.Equal(0.8, bin.MeanPredictedUp!.Value, 10);
    }
}
