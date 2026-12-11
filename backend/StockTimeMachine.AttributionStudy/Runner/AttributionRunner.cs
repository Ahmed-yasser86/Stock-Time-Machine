namespace StockTimeMachine.AttributionStudy;

public sealed class CallBudget
{
    private readonly int _max;

    public CallBudget(int max) => _max = Math.Max(0, max);

    public int Used { get; private set; }

    public int Max => _max;

    public bool Exhausted => Used >= _max;

    public void Consume() => Used++;
}

public sealed record ModelPilotOutcome(
    ArmResult Arm,
    int Calls,
    int CacheHits,
    long PromptChars,
    long ResponseChars,
    int Failures,
    IReadOnlyList<string> Errors)
{
    // Rough token estimate (4 characters per token) at the study model's
    // published prices: $0.30 / 1M input, $2.50 / 1M output.
    public double EstimatedInputTokens => PromptChars / 4.0;
    public double EstimatedOutputTokens => ResponseChars / 4.0;

    public double EstimatedCostUsd =>
        EstimatedInputTokens / 1_000_000 * 0.30 + EstimatedOutputTokens / 1_000_000 * 2.50;
}

public sealed class AttributionRunner
{
    private readonly RuleAttributor _rules = new();

    public ArmResult RunDeterministic(
        ArmDefinition arm, IReadOnlyList<StoryFixture> corpus, RuleAttributor? rules = null)
    {
        var attributor = rules ?? _rules;
        var stories = corpus.Select(story =>
        {
            var documents = arm.Oracle ? Retrieval.Oracle(story) : Retrieval.Select(story, arm.Q);
            var prediction = attributor.Attribute(story, documents, arm.R);
            return new StoryEvaluation(story, documents, prediction);
        }).ToList();
        return new ArmResult(arm.Id, arm.R, arm.Q, arm.M, arm.Oracle, stories);
    }

    public async Task<ModelPilotOutcome> RunModelAsync(
        ArmDefinition arm,
        IReadOnlyList<StoryFixture> stories,
        IAttributionModel model,
        CallBudget budget,
        CancellationToken ct = default)
    {
        var evaluations = new List<StoryEvaluation>();
        var errors = new List<string>();
        var startUsed = budget.Used;
        int cacheHits = 0, failures = 0;
        long promptChars = 0, responseChars = 0;

        foreach (var story in stories)
        {
            if (budget.Exhausted)
            {
                errors.Add($"{story.Id}: call budget exhausted");
                break;
            }

            var documents = Retrieval.Select(story, arm.Q);
            var prompt = PromptBuilder.Build(story, documents, arm.R, arm.M);
            var reply = await model.GenerateAsync(prompt, ct);
            if (reply.FromCache)
                cacheHits++;
            else
                budget.Consume();
            promptChars += reply.PromptChars;
            responseChars += reply.ResponseChars;

            var parsed = ModelPredictionParser.TryParse(
                reply.Text, arm.M, story, documents, out var prediction, out var error);

            if (!parsed && !budget.Exhausted)
            {
                var repair = prompt +
                             "\n\nYour previous answer was REJECTED: " + error +
                             "\nReturn ONLY one JSON object matching the schema.";
                reply = await model.GenerateAsync(repair, ct);
                if (reply.FromCache)
                    cacheHits++;
                else
                    budget.Consume();
                promptChars += reply.PromptChars;
                responseChars += reply.ResponseChars;
                parsed = ModelPredictionParser.TryParse(
                    reply.Text, arm.M, story, documents, out prediction, out error);
            }

            if (parsed && prediction is not null)
                evaluations.Add(new StoryEvaluation(story, documents, prediction));
            else
            {
                failures++;
                errors.Add($"{story.Id}: {error}");
            }
        }

        return new ModelPilotOutcome(
            new ArmResult(arm.Id, arm.R, arm.Q, arm.M, arm.Oracle, evaluations),
            budget.Used - startUsed,
            cacheHits,
            promptChars,
            responseChars,
            failures,
            errors);
    }
}

public static class PilotSelection
{
    // Deterministic, stratified: one story per stratum in round-robin order,
    // then the next story of each stratum, until the count is reached.
    public static IReadOnlyList<StoryFixture> Select(IReadOnlyList<StoryFixture> corpus, int count)
    {
        var byStratum = corpus
            .GroupBy(s => s.Stratum)
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(s => s.Id, StringComparer.Ordinal).ToList())
            .ToList();
        var picked = new List<StoryFixture>();
        var round = 0;
        while (picked.Count < count)
        {
            var added = false;
            foreach (var group in byStratum)
            {
                if (round < group.Count && picked.Count < count)
                {
                    picked.Add(group[round]);
                    added = true;
                }
            }
            if (!added)
                break;
            round++;
        }
        return picked.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
    }
}
