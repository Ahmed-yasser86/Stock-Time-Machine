using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

public class RelevanceEvaluationTests
{
    private static RelevanceLabel Label(
        string id, string source, string machine, string user) =>
        new(id, "TSLA", source, machine, user);

    [Fact]
    public void Evaluate_BelowMinimumN_ReportsCountButNoMetric()
    {
        var labels = Enumerable.Range(0, 5).Select(i =>
            Label($"a{i}", RelevanceSources.Ai, RelevanceDecisions.Relevant, RelevanceDecisions.UserApproved));

        var result = RelevanceEvaluation.Evaluate(labels);

        var ai = Assert.Single(result.BySource);
        Assert.Equal(5, ai.N);
        Assert.Null(ai.Precision);
        Assert.Null(ai.Recall);
        Assert.Contains("n<20", ai.Note);
    }

    [Fact]
    public void Evaluate_PerfectAgreement_YieldsPrecisionAndRecallOne()
    {
        var labels = Enumerable.Range(0, 20).Select(i =>
            Label($"a{i}", RelevanceSources.Ai,
                i % 2 == 0 ? RelevanceDecisions.Relevant : RelevanceDecisions.Irrelevant,
                i % 2 == 0 ? RelevanceDecisions.UserApproved : RelevanceDecisions.Irrelevant));

        var result = RelevanceEvaluation.Evaluate(labels);

        var ai = Assert.Single(result.BySource);
        Assert.Equal(20, ai.N);
        Assert.Equal(1.0, ai.Precision!.Value, 10);
        Assert.Equal(1.0, ai.Recall!.Value, 10);
        Assert.Equal(10, ai.TruePositive);
        Assert.Equal(10, ai.TrueNegative);
    }

    [Fact]
    public void Evaluate_MixedVerdicts_ComputesConfusionExactly()
    {
        // 12 user-approved: 9 machine-relevant (TP), 3 machine-irrelevant (FN).
        // 8 user-rejected: 5 machine-relevant (FP), 3 machine-irrelevant (TN).
        var labels = new List<RelevanceLabel>();
        labels.AddRange(Enumerable.Range(0, 9).Select(i =>
            Label($"tp{i}", RelevanceSources.Ai, RelevanceDecisions.Relevant, RelevanceDecisions.UserApproved)));
        labels.AddRange(Enumerable.Range(0, 3).Select(i =>
            Label($"fn{i}", RelevanceSources.Ai, RelevanceDecisions.Irrelevant, RelevanceDecisions.UserApproved)));
        labels.AddRange(Enumerable.Range(0, 5).Select(i =>
            Label($"fp{i}", RelevanceSources.Ai, RelevanceDecisions.Relevant, RelevanceDecisions.Irrelevant)));
        labels.AddRange(Enumerable.Range(0, 3).Select(i =>
            Label($"tn{i}", RelevanceSources.Ai, RelevanceDecisions.Irrelevant, RelevanceDecisions.Irrelevant)));

        var ai = Assert.Single(RelevanceEvaluation.Evaluate(labels).BySource);

        Assert.Equal(9, ai.TruePositive);
        Assert.Equal(5, ai.FalsePositive);
        Assert.Equal(3, ai.FalseNegative);
        Assert.Equal(3, ai.TrueNegative);
        Assert.Equal(9.0 / 14.0, ai.Precision!.Value, 10);
        Assert.Equal(9.0 / 12.0, ai.Recall!.Value, 10);
    }

    [Fact]
    public void Evaluate_UncertainMachineVerdict_CountsButStaysOutOfTheConfusion()
    {
        var labels = new List<RelevanceLabel>();
        labels.AddRange(Enumerable.Range(0, 20).Select(i =>
            Label($"a{i}", RelevanceSources.Ai, RelevanceDecisions.Relevant, RelevanceDecisions.UserApproved)));
        labels.Add(Label("u1", RelevanceSources.Ai, RelevanceDecisions.Uncertain, RelevanceDecisions.UserApproved));

        var ai = Assert.Single(RelevanceEvaluation.Evaluate(labels).BySource);

        Assert.Equal(21, ai.N);
        Assert.Equal(1, ai.Uncertain);
        Assert.Equal(20, ai.TruePositive);
        Assert.Equal(1.0, ai.Precision!.Value, 10);
    }

    [Fact]
    public void Evaluate_SeparatesSources_AndIgnoresNonUserDecisions()
    {
        var labels = new List<RelevanceLabel>();
        labels.AddRange(Enumerable.Range(0, 20).Select(i =>
            Label($"ai{i}", RelevanceSources.Ai, RelevanceDecisions.Relevant, RelevanceDecisions.UserApproved)));
        labels.AddRange(Enumerable.Range(0, 20).Select(i =>
            Label($"rule{i}", RelevanceSources.Rule, RelevanceDecisions.Irrelevant, RelevanceDecisions.UserApproved)));
        labels.Add(Label("x", RelevanceSources.Ai, RelevanceDecisions.Relevant, RelevanceDecisions.Uncertain));

        var result = RelevanceEvaluation.Evaluate(labels);

        Assert.Equal(2, result.BySource.Count);
        Assert.Equal(20, result.BySource.Single(s => s.Source == RelevanceSources.Ai).N);
        Assert.Equal(0.0, result.BySource.Single(s => s.Source == RelevanceSources.Rule).Recall!.Value, 10);
    }

    [Fact]
    public void Evaluate_AlwaysStatesSelectionBias()
    {
        var result = RelevanceEvaluation.Evaluate(Array.Empty<RelevanceLabel>());

        Assert.Contains("surfaced", result.SelectionBiasNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a random sample", result.SelectionBiasNote, StringComparison.OrdinalIgnoreCase);
    }
}
