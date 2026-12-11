namespace StockTimeMachine.SignalReferenceStudy;

public sealed record StudyOptions(
    int Seed = 20261211,
    int MaxEvents = 30,
    int ReviewerCount = 3,
    int MaxRepairAttempts = 1,
    int MaxTransportRetries = 2,
    int TransportRetryDelayMs = 2000)
{
    public const int HardEventCap = 30;
}

public sealed record UnitResult(
    StudyUnit Unit,
    EventPackage Package,
    IReadOnlyList<ReviewResponse> Reviews,
    IReadOnlyList<string> ReviewErrors,
    AdjudicationResponse? Adjudication,
    ConsensusOutcome Outcome);

public sealed record StudyRun(
    IReadOnlyList<UnitResult> Units,
    UsageSummary Usage,
    string RubricVersion);

// Orchestrates the three independent reviews per event, then a single
// adjudicator only when they disagree. Every model call goes through one
// counted path so the pilot cap and the cost estimate stay honest.
public sealed class StudyRunner
{
    private readonly IStudyModel _model;
    private readonly StudyOptions _options;

    public StudyRunner(IStudyModel model, StudyOptions options)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (_options.MaxEvents < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEvents must be non-negative");
    }

    public async Task<StudyRun> RunAsync(IReadOnlyList<StudyUnit> units, CancellationToken ct = default)
    {
        if (units is null)
            throw new ArgumentNullException(nameof(units));

        var selected = units.Take(Math.Min(_options.MaxEvents, StudyOptions.HardEventCap)).ToList();
        var calls = 0;
        var cacheHits = 0;
        long promptChars = 0;
        long responseChars = 0;

        async Task<ModelReply> CallAsync(string prompt)
        {
            var reply = await _model.GenerateAsync(prompt, ct);
            calls++;
            if (reply.FromCache)
                cacheHits++;
            promptChars += reply.PromptChars;
            responseChars += reply.ResponseChars;
            return reply;
        }

        var reviewerLenses = Rubric.Lenses
            .Take(Math.Clamp(_options.ReviewerCount, 1, Rubric.Lenses.Count))
            .ToList();

        var results = new List<UnitResult>(selected.Count);
        foreach (var unit in selected)
        {
            var package = EventPackageBuilder.Build(unit);
            var reviews = new List<ReviewResponse>();
            var errors = new List<string>();

            foreach (var lens in reviewerLenses)
            {
                var prompt = ReviewPrompt.BuildReviewer(package, lens);
                var review = await AskAsync(
                    prompt, ParseReview, CallAsync, errors, "reviewer " + lens.Id, ct);
                if (review is not null)
                    reviews.Add(review);
            }

            AdjudicationResponse? adjudication = null;
            if (reviews.Count >= 2 && !ReviewConsensus.IsUnanimous(reviews))
            {
                var prompt = ReviewPrompt.BuildAdjudicator(package, reviews);
                adjudication = await AskAsync(
                    prompt, ParseAdjudication, CallAsync, errors, "adjudicator", ct);
            }

            results.Add(new UnitResult(
                unit, package, reviews, errors, adjudication, ReviewConsensus.Combine(reviews, adjudication)));
        }

        return new StudyRun(
            results,
            UsageSummary.FromChars(calls, cacheHits, promptChars, responseChars),
            Rubric.Version);
    }

    private async Task<T?> AskAsync<T>(
        string basePrompt,
        Func<string?, (T? Value, string Error)> parse,
        Func<string, Task<ModelReply>> call,
        List<string> errors,
        string who,
        CancellationToken ct) where T : class
    {
        ct.ThrowIfCancellationRequested();
        string? lastError = null;
        var repairs = 0;
        var transportRetries = 0;
        var prompt = basePrompt;
        while (true)
        {
            var reply = await call(prompt);
            var (value, error) = parse(reply.Text);
            if (value is not null)
                return value;
            lastError = string.IsNullOrWhiteSpace(error) ? "unparseable response" : error;

            // An empty reply is a transport/content failure, not a rubric
            // answer: retry the same prompt rather than asking for a repair.
            if (string.IsNullOrWhiteSpace(reply.Text) && transportRetries < _options.MaxTransportRetries)
            {
                transportRetries++;
                if (_options.TransportRetryDelayMs > 0)
                    await Task.Delay(_options.TransportRetryDelayMs, ct);
                continue;
            }

            if (repairs >= _options.MaxRepairAttempts)
                break;
            repairs++;
            prompt = basePrompt +
                     "\n\nYour previous answer was REJECTED: " + lastError +
                     "\nReturn ONLY one JSON object matching the schema.";
        }
        errors.Add(who + ": " + lastError);
        return null;
    }

    private static (ReviewResponse? Value, string Error) ParseReview(string? text) =>
        ReviewResponseParser.TryParse(text, out var response, out var error) ? (response, "") : (null, error);

    private static (AdjudicationResponse? Value, string Error) ParseAdjudication(string? text) =>
        AdjudicationResponseParser.TryParse(text, out var response, out var error) ? (response, "") : (null, error);
}
