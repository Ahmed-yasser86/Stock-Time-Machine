using System.Text.Json;
using StockTimeMachine.SignalReferenceStudy;
using Xunit;

namespace StockTimeMachine.Tests;

// Reference-labeling study harness: pure study logic, exercised without any
// network call. The harness is an offline tool and is deliberately independent
// of the production signal evaluator.
public class ReferenceLabelStudyTests
{
    private const string CaseJson =
        """
        {
          "companySymbol":"AAA",
          "peakDate":"2026-01-05",
          "dailyReturnPct":-6.5,
          "flags":["plunge","high-volume"],
          "sentimentDirection":"disagree",
          "prePeakThreads":[
            {"labelTerms":["a"],"representativeTitle":"Pre thread","articleIds":["a1","a2","a3"],
             "articleDates":{"a1":"2026-01-02","a2":"2026-01-09"},
             "topCategory":"FINANCIAL","categoryBasis":"rule","relevanceRate":0.5}
          ],
          "regimePath":{"2026-01-02":"tense","2026-01-05":"tense","2026-01-09":"calm"},
          "evidence":{"newsCount":2,"filingCount":2,"socialCount":0,"unavailableLayers":["social"],
            "news":[
              {"title":"Pre news","description":"","source":"s1","publishedAt":"2026-01-03T00:00:00Z","url":"u1"},
              {"title":"Post news","description":"","source":"s2","publishedAt":"2026-01-09T00:00:00Z","url":"u2"}
            ],
            "filings":[
              {"formType":"8-K","filedAt":"2026-01-04T00:00:00"},
              {"formType":"10-Q","filedAt":"2026-01-09T00:00:00"}
            ]},
          "reaction":[{"date":"2026-01-06","close":123.45}],
          "completenessByArea":{"threads":"full","evidence":"full","sentiment":"missing"}
        }
        """;

    private static CorpusEvent Event(string id = "AAA:2026-01-05", params string[] signals) => new(
        id,
        "AAA",
        new DateOnly(2026, 1, 5),
        new DateOnly(2026, 1, 10),
        "gdelt",
        -6.5,
        new[] { "plunge", "high-volume" },
        "full",
        signals.Length == 0 ? new[] { "sentiment-split" } : signals,
        CaseJson);

    private static StudyUnit Unit() => new("AAA:2026-01-05#sentiment-split", Event(), "sentiment-split");

    // ---------- corpus ----------

    [Fact]
    public void CorpusLoader_ReadsTheExportedSnapshotShape()
    {
        var rows = new[]
        {
            new
            {
                Id = "AAA:2026-01-05",
                Symbol = "AAA",
                PeakDate = "2026-01-05",
                DecisionDate = "2026-01-10",
                NewsSource = "gdelt",
                DailyReturnPct = -6.5,
                FlagsCsv = "plunge;high-volume",
                Completeness = "full",
                SignalsJson = "[{\"SignalId\":\"sentiment-split\"},{\"SignalId\":\"regulatory-overhang\"}]",
                CaseJson,
            },
        };

        var corpus = CorpusLoader.Load(JsonSerializer.Serialize(rows));

        var one = Assert.Single(corpus);
        Assert.Equal("AAA:2026-01-05", one.Id);
        Assert.Equal(new DateOnly(2026, 1, 5), one.PeakDate);
        Assert.Equal(new[] { "plunge", "high-volume" }, one.Flags);
        Assert.Equal(new[] { "regulatory-overhang", "sentiment-split" }, one.Signals.OrderBy(s => s));
        Assert.Equal(CaseJson, one.CaseJson);
    }

    [Fact]
    public void CorpusLoader_RejectsRowsWithoutACaseSnapshot()
    {
        const string json =
            "[{\"Id\":\"AAA:2026-01-05\",\"Symbol\":\"AAA\",\"PeakDate\":\"2026-01-05\"," +
            "\"DecisionDate\":\"2026-01-10\",\"DailyReturnPct\":-1,\"FlagsCsv\":\"\"," +
            "\"Completeness\":\"full\",\"SignalsJson\":\"[]\",\"CaseJson\":\"\"}]";

        var ex = Assert.Throws<CorpusFormatException>(() => CorpusLoader.Load(json));
        Assert.Contains("CaseJson", ex.Message);
    }

    // ---------- deterministic selection ----------

    [Fact]
    public void EventSelector_IsDeterministicAndIndependentOfInputOrder()
    {
        var events = Enumerable.Range(0, 40)
            .Select(i => Event($"SYM{i:00}:2026-01-05", i % 2 == 0 ? "sentiment-split" : "regulatory-overhang"))
            .ToList();
        var shuffled = events.OrderByDescending(e => e.Id).ToList();

        var first = EventSelector.Select(events, 12, seed: 7).Select(u => u.UnitId).ToList();
        var second = EventSelector.Select(shuffled, 12, seed: 7).Select(u => u.UnitId).ToList();

        Assert.Equal(12, first.Count);
        Assert.Equal(first, second);
        Assert.Equal(first.OrderBy(s => s, StringComparer.Ordinal), first);
    }

    [Fact]
    public void EventSelector_DifferentSeedsSelectDifferentUnits()
    {
        var events = Enumerable.Range(0, 60)
            .Select(i => Event($"SYM{i:00}:2026-01-05", "sentiment-split"))
            .ToList();

        var a = EventSelector.Select(events, 10, seed: 1).Select(u => u.UnitId).ToList();
        var b = EventSelector.Select(events, 10, seed: 2).Select(u => u.UnitId).ToList();

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void EventSelector_ExpandsOneUnitPerFiredSignal()
    {
        var events = new[] { Event("AAA:2026-01-05", "sentiment-split", "regulatory-overhang") };

        var units = EventSelector.Select(events, 10, seed: 1);

        Assert.Equal(2, units.Count);
        Assert.All(units, u => Assert.StartsWith("AAA:2026-01-05#", u.UnitId));
    }

    // ---------- event package / temporal validity ----------

    [Fact]
    public void EventPackage_ExcludesEverythingDatedAfterThePeak()
    {
        var package = EventPackageBuilder.Build(Unit());
        var text = package.ToPromptText();

        Assert.Contains("Pre news", text);
        Assert.DoesNotContain("Post news", text);
        Assert.Contains("8-K", text);
        Assert.DoesNotContain("10-Q", text);
        // Post-peak reaction prices are never part of the package.
        Assert.DoesNotContain("123.45", text);
        // Regime days after the peak are dropped.
        Assert.Contains("2026-01-02", text);
        Assert.DoesNotContain("2026-01-09", text);
    }

    [Fact]
    public void EventPackage_CountsWithheldPostEventAndUndatedItems()
    {
        var package = EventPackageBuilder.Build(Unit());

        // a2 (thread article) + Post news + 10-Q filing.
        Assert.Equal(3, package.WithheldPostEvent);
        // a3 has no article date.
        Assert.Equal(1, package.WithheldUndated);
    }

    [Fact]
    public void EventPackage_StatedClaimComesFromTheStudyCatalog()
    {
        var package = EventPackageBuilder.Build(Unit());

        Assert.Equal("sentiment-split", package.StatedSignalId);
        Assert.Equal(SignalClaims.Describe("sentiment-split"), package.StatedClaim);
        Assert.False(string.IsNullOrWhiteSpace(package.StatedClaim));
    }

    // ---------- rubric parsing ----------

    [Fact]
    public void ReviewParser_AcceptsAValidResponse()
    {
        var ok = ReviewResponseParser.TryParse(ReviewJson("supported", 0.8), out var parsed, out var error);

        Assert.True(ok, error);
        Assert.NotNull(parsed);
        Assert.Equal(Verdict.Supported, parsed!.Verdict);
        Assert.Equal(0.8, parsed.Confidence);
        Assert.Single(parsed.EvidenceQuotes);
    }

    [Fact]
    public void ReviewParser_ExtractsJsonFromACodeFence()
    {
        var text = "```json\n" + ReviewJson("partially-supported", 0.5) + "\n```";

        Assert.True(ReviewResponseParser.TryParse(text, out var parsed, out var error), error);
        Assert.Equal(Verdict.PartiallySupported, parsed!.Verdict);
    }

    [Fact]
    public void ReviewParser_RejectsAnUnknownVerdict()
    {
        var ok = ReviewResponseParser.TryParse(ReviewJson("probably-fine", 0.5), out var parsed, out var error);

        Assert.False(ok);
        Assert.Null(parsed);
        Assert.Contains("verdict", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReviewParser_ClampsConfidenceIntoTheUnitInterval()
    {
        Assert.True(ReviewResponseParser.TryParse(ReviewJson("supported", 7.5), out var high, out _));
        Assert.Equal(1.0, high!.Confidence);
        Assert.True(ReviewResponseParser.TryParse(ReviewJson("supported", -2), out var low, out _));
        Assert.Equal(0.0, low!.Confidence);
    }

    [Fact]
    public void ReviewParser_RejectsResponsesWithoutAnUncertaintyNote()
    {
        var json = ReviewJson("supported", 0.5).Replace("\"uncertainty\":\"u\"", "\"uncertainty\":\"\"");

        Assert.False(ReviewResponseParser.TryParse(json, out _, out var error));
        Assert.Contains("uncertainty", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdjudicationParser_ResolvedRequiresAFinalVerdict()
    {
        Assert.False(AdjudicationResponseParser.TryParse(
            "{\"resolution\":\"resolved\",\"rationale\":\"r\"}", out _, out var error));
        Assert.Contains("final_verdict", error, StringComparison.OrdinalIgnoreCase);

        Assert.True(AdjudicationResponseParser.TryParse(
            "{\"resolution\":\"resolved\",\"final_verdict\":\"supported\",\"rationale\":\"r\"}",
            out var parsed, out _));
        Assert.True(parsed!.Resolved);
        Assert.Equal(Verdict.Supported, parsed.FinalVerdict);
    }

    [Fact]
    public void AdjudicationParser_UnresolvedNeverCarriesAVerdict()
    {
        var ok = AdjudicationResponseParser.TryParse(
            "{\"resolution\":\"unresolved\",\"final_verdict\":\"supported\",\"rationale\":\"cannot decide\"}",
            out var parsed, out var error);

        Assert.True(ok, error);
        Assert.False(parsed!.Resolved);
        Assert.Null(parsed.FinalVerdict);
    }

    // ---------- voting / adjudication ----------

    [Fact]
    public void Consensus_UnanimousUsesThatLabelAndTheMeanConfidence()
    {
        var reviews = new[] { Review("supported", 0.6), Review("supported", 0.9), Review("supported", 0.75) };

        var outcome = ReviewConsensus.Combine(reviews, adjudication: null);

        Assert.Equal("unanimous", outcome.Status);
        Assert.Equal(Verdict.Supported, outcome.FinalVerdict);
        Assert.Equal(0.75, outcome.Confidence!.Value, 6);
    }

    [Fact]
    public void Consensus_DisagreementWithoutAnAdjudicationStaysUnresolved()
    {
        var reviews = new[] { Review("supported", 0.6), Review("unsupported", 0.9), Review("supported", 0.7) };

        var outcome = ReviewConsensus.Combine(reviews, adjudication: null);

        Assert.Equal("unresolved", outcome.Status);
        Assert.Null(outcome.FinalVerdict);
    }

    [Fact]
    public void Consensus_ResolvedAdjudicationCarriesItsRationale()
    {
        var reviews = new[] { Review("supported", 0.6), Review("unsupported", 0.9), Review("partially-supported", 0.7) };
        var adjudication = new AdjudicationResponse(true, Verdict.PartiallySupported, "the middle verdict is justified");

        var outcome = ReviewConsensus.Combine(reviews, adjudication);

        Assert.Equal("adjudicated", outcome.Status);
        Assert.Equal(Verdict.PartiallySupported, outcome.FinalVerdict);
        Assert.Equal("the middle verdict is justified", outcome.Rationale);
    }

    [Fact]
    public void Consensus_UnresolvedAdjudicationIsNeverCoerced()
    {
        var reviews = new[] { Review("supported", 0.6), Review("unsupported", 0.9), Review("insufficient-evidence", 0.7) };
        var adjudication = new AdjudicationResponse(false, null, "the evidence cannot settle it");

        var outcome = ReviewConsensus.Combine(reviews, adjudication);

        Assert.Equal("unresolved", outcome.Status);
        Assert.Null(outcome.FinalVerdict);
        Assert.Equal("the evidence cannot settle it", outcome.Rationale);
    }

    // ---------- reliability ----------

    [Fact]
    public void KrippendorffAlpha_MatchesAHandComputedNominalFixture()
    {
        // 4 units x 3 reviewers. Coincidence counts: o_AA=4, o_BB=4, o_AB=2, o_BA=2.
        // D_o = 4 observed disagreements, expected = 72/11 -> alpha = 1 - 44/72.
        var labels = Labels(
            new[] { "A", "A", "B" },
            new[] { "A", "B", "B" },
            new[] { "A", "A", "A" },
            new[] { "B", "B", "B" });

        Assert.Equal(1.0 - 44.0 / 72.0, AgreementMetrics.KrippendorffAlphaNominal(labels), 9);
    }

    [Fact]
    public void KrippendorffAlpha_IsOneForPerfectAgreement()
    {
        var labels = Labels(
            new[] { "A", "A", "A" },
            new[] { "B", "B", "B" });

        Assert.Equal(1.0, AgreementMetrics.KrippendorffAlphaNominal(labels), 9);
    }

    [Fact]
    public void KrippendorffAlpha_ToleratesMissingLabels()
    {
        // A unit with two labels is still a unit; the third reviewer is absent.
        var labels = Labels(
            new[] { "A", "A" },
            new[] { "B", "B", "B" });

        var alpha = AgreementMetrics.KrippendorffAlphaNominal(labels);
        Assert.True(double.IsFinite(alpha));
        Assert.Equal(1.0, alpha, 9);
    }

    [Fact]
    public void FleissKappa_MatchesAHandComputedFixture()
    {
        var labels = Labels(
            new[] { "A", "A", "B" },
            new[] { "A", "B", "B" },
            new[] { "A", "A", "A" },
            new[] { "B", "B", "B" });

        Assert.Equal(1.0 / 3.0, AgreementMetrics.FleissKappa(labels), 9);
    }

    [Fact]
    public void ObservedAgreement_IsTheMeanWithinUnitPairwiseRate()
    {
        var labels = Labels(
            new[] { "A", "A", "B" },   // 1 of 3 pairs agree
            new[] { "A", "A", "A" });  // 3 of 3

        Assert.Equal((1.0 / 3.0 + 1.0) / 2.0, AgreementMetrics.ObservedAgreement(labels), 9);
    }

    // ---------- cache determinism ----------

    [Fact]
    public async Task Cache_RepeatedPromptCallsTheModelOnce()
    {
        using var dir = new TempDirectory();
        var inner = new CountingModel("answer");
        var cache = new CachingStudyModel(inner, dir.Path);

        var first = await cache.GenerateAsync("same prompt");
        var second = await cache.GenerateAsync("same prompt");

        Assert.Equal("answer", first.Text);
        Assert.Equal("answer", second.Text);
        Assert.True(second.FromCache);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Cache_NewPromptCallsTheModelAgain()
    {
        using var dir = new TempDirectory();
        var inner = new CountingModel("answer");
        var cache = new CachingStudyModel(inner, dir.Path);

        await cache.GenerateAsync("one");
        await cache.GenerateAsync("two");

        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task Cache_PersistsAcrossInstances()
    {
        using var dir = new TempDirectory();
        var first = new CachingStudyModel(new CountingModel("answer"), dir.Path);
        await first.GenerateAsync("prompt");

        var inner = new CountingModel("different");
        var second = new CachingStudyModel(inner, dir.Path);
        var reply = await second.GenerateAsync("prompt");

        Assert.Equal("answer", reply.Text);
        Assert.True(reply.FromCache);
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task Cache_NeverStoresEmptyResponses()
    {
        using var dir = new TempDirectory();
        var inner = new CountingModel(null);
        var cache = new CachingStudyModel(inner, dir.Path);

        await cache.GenerateAsync("prompt");
        await cache.GenerateAsync("prompt");

        Assert.Equal(2, inner.Calls);
    }

    // ---------- runner ----------

    [Fact]
    public async Task Runner_RepairsOneInvalidResponseThenRecordsTheReview()
    {
        var invalid = "not json";
        var model = new ScriptedModel(prompt =>
            prompt.Contains("REJECTED", StringComparison.Ordinal)
                ? ReviewJson("supported", 0.8)
                : invalid);
        var runner = new StudyRunner(model, new StudyOptions(MaxEvents: 1, ReviewerCount: 1));

        var run = await runner.RunAsync(new[] { Unit() });

        var unit = Assert.Single(run.Units);
        Assert.Single(unit.Reviews);
        Assert.Empty(unit.ReviewErrors);
        Assert.Equal("unanimous", unit.Outcome.Status);
    }

    [Fact]
    public async Task Runner_RetriesATransportFailureWithTheSamePrompt()
    {
        var replies = new Queue<string?>(new[] { null, null, ReviewJson("supported", 0.8) });
        var model = new ScriptedModel(_ => replies.Count > 0 ? replies.Dequeue() : null);
        var runner = new StudyRunner(model, new StudyOptions(
            MaxEvents: 1, ReviewerCount: 1, MaxTransportRetries: 2, TransportRetryDelayMs: 0));

        var run = await runner.RunAsync(new[] { Unit() });

        var unit = Assert.Single(run.Units);
        Assert.Single(unit.Reviews);
        Assert.Empty(unit.ReviewErrors);
        Assert.Equal(3, model.Calls);
    }

    [Fact]
    public async Task Runner_AdjudicatesOnlyWhenReviewersDisagree()
    {
        // Two reviewer calls agree, the third does not; the fourth call is the
        // adjudicator and resolves to the majority label.
        var replies = new Queue<string>(new[]
        {
            ReviewJson("supported", 0.6),
            ReviewJson("supported", 0.7),
            ReviewJson("unsupported", 0.8),
            "{\"resolution\":\"resolved\",\"final_verdict\":\"supported\",\"rationale\":\"majority evidence\"}",
        });
        var model = new ScriptedModel(_ => replies.Count > 0 ? replies.Dequeue() : ReviewJson("supported", 0.5));
        var runner = new StudyRunner(model, new StudyOptions(MaxEvents: 1));

        var run = await runner.RunAsync(new[] { Unit() });

        var unit = Assert.Single(run.Units);
        Assert.Equal(4, model.Calls);
        Assert.Equal("adjudicated", unit.Outcome.Status);
        Assert.Equal(Verdict.Supported, unit.Outcome.FinalVerdict);
    }

    [Fact]
    public async Task Runner_NeverRunsMoreThanTheConfiguredEventCap()
    {
        var model = new ScriptedModel(_ => ReviewJson("supported", 0.8));
        var runner = new StudyRunner(model, new StudyOptions(MaxEvents: 2));
        var units = Enumerable.Range(0, 5).Select(i => Unit() with { UnitId = $"u{i}" }).ToList();

        var run = await runner.RunAsync(units);

        Assert.Equal(2, run.Units.Count);
    }

    [Fact]
    public void TokenEstimator_UsesAFourCharacterHeuristic()
    {
        Assert.Equal(1, TokenEstimator.Estimate("abcd"));
        Assert.Equal(2, TokenEstimator.Estimate("abcde"));
        Assert.Equal(0, TokenEstimator.Estimate(""));
    }

    [Fact]
    public void Pricing_TurnsEstimatedTokensIntoDollars()
    {
        var usage = UsageSummary.FromCounters(
            calls: 1, cacheHits: 0, promptTokens: 1_000_000, responseTokens: 1_000_000);

        Assert.Equal(2.80m, usage.EstimatedCostUsd);
    }

    // ---------- helpers ----------

    private static string ReviewJson(string verdict, double confidence) =>
        "{\"verdict\":\"" + verdict + "\"," +
        "\"criteria\":{" +
        "\"real_dated_event\":{\"met\":\"yes\",\"note\":\"n\"}," +
        "\"temporal_validity\":{\"met\":\"yes\",\"note\":\"n\"}," +
        "\"trigger_supported\":{\"met\":\"partial\",\"note\":\"n\"}}," +
        "\"evidence_quotes\":[{\"source\":\"src\",\"date\":\"2026-01-02\",\"quote\":\"q\"}]," +
        "\"confidence\":" + confidence.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," +
        "\"uncertainty\":\"u\"}";

    private static ReviewResponse Review(string verdict, double confidence)
    {
        Assert.True(ReviewResponseParser.TryParse(ReviewJson(verdict, confidence), out var parsed, out var error), error);
        return parsed!;
    }

    private static IReadOnlyList<IReadOnlyList<string?>> Labels(params string?[][] rows) =>
        rows.Select(r => (IReadOnlyList<string?>)r).ToList();

    private sealed class CountingModel : IStudyModel
    {
        private readonly string? _reply;
        public CountingModel(string? reply) => _reply = reply;
        public int Calls { get; private set; }
        public string ModelId => "counting-model";
        public Task<ModelReply> GenerateAsync(string prompt, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new ModelReply(_reply, false, prompt.Length, _reply?.Length ?? 0));
        }
    }

    private sealed class ScriptedModel : IStudyModel
    {
        private readonly Func<string, string?> _reply;
        public ScriptedModel(Func<string, string?> reply) => _reply = reply;
        public int Calls { get; private set; }
        public string ModelId => "scripted-model";
        public Task<ModelReply> GenerateAsync(string prompt, CancellationToken ct = default)
        {
            var text = _reply(prompt);
            Calls++;
            return Task.FromResult(new ModelReply(text, false, prompt.Length, text?.Length ?? 0));
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stm-study-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
        }
    }
}
