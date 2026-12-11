using System.Text.Json;
using StockTimeMachine.AttributionStudy;
using Xunit;

namespace StockTimeMachine.Tests;

// Guards for the isolated attribution evaluation: target separation, fixture
// ground truth, retrieval and representation axes, metrics, parser strictness
// and the caching model. No production behaviour is exercised.
public class AttributionStudyTests
{
    private static StoryFixture Story(string id) => FixtureCorpus.All.First(s => s.Id == id);

    private static IReadOnlyList<IReadOnlyList<string>> Groups(params string[][] groups) =>
        groups.Select(g => (IReadOnlyList<string>)g).ToList();

    private static readonly IReadOnlyList<IReadOnlyList<string>> NoGroups =
        Array.Empty<IReadOnlyList<string>>();

    // ------------------------------------------------------------ target separation

    [Fact]
    public void Targets_AreSeparateOutputs_EarliestObservedIsNotReportedAsOrigin()
    {
        var story = Story("attr-18-aapl-crawl-lag");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var prediction = new RuleAttributor().Attribute(story, documents, RepresentationLevel.R2AuthorCanonicalWire);

        // The copy was fetched first; the original has the earlier publication
        // timestamp and the canonical target. Both targets are reported, apart.
        Assert.Equal("d2", prediction.EarliestObservedDocumentId);
        Assert.Equal(new[] { "d1" }, prediction.Origin.DocumentIds);
        Assert.NotEqual(prediction.EarliestObservedDocumentId, prediction.Origin.DocumentIds.Single());
        Assert.False(prediction.Unknowable);
    }

    [Fact]
    public void FixtureGroundTruth_ComesFromDefinition_NotEarliestObserved()
    {
        var story = Story("attr-18-aapl-crawl-lag");
        var earliest = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet)
            .OrderBy(d => d.FetchedAt).First();

        Assert.Equal("d2", earliest.Id);
        Assert.Equal("d1", story.Labels.OriginDocumentId);
    }

    [Fact]
    public void FixtureCorpus_GroundTruthIsAValidPartition()
    {
        foreach (var story in FixtureCorpus.All)
        {
            var ids = story.Documents.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
            var grouped = story.Labels.OriginGroups.SelectMany(g => g).ToList();
            Assert.Equal(ids.OrderBy(i => i), grouped.OrderBy(i => i));
            Assert.Equal(grouped.Count, grouped.Distinct(StringComparer.Ordinal).Count());

            if (story.Labels.OriginDocumentId is not null)
            {
                Assert.Contains(story.Labels.OriginDocumentId, ids);
                Assert.Contains(story.Labels.OriginGroups, g => g.Contains(story.Labels.OriginDocumentId));
            }
            foreach (var edge in story.Labels.RepublicationEdges)
            {
                Assert.Contains(edge.From, ids);
                Assert.Contains(edge.To, ids);
            }
            foreach (var id in story.Labels.AmplificationDocumentIds)
                Assert.Contains(id, ids);
        }
    }

    // ------------------------------------------------------------ retrieval axis

    [Fact]
    public void CurrentFetch_HidesCrossSymbolDocuments_FullSetDoesNot()
    {
        var story = Story("attr-02-cross-symbol");
        var q0 = Retrieval.Select(story, RetrievalLevel.Q0CurrentFetch).Select(d => d.Id).ToList();
        var q1 = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet).Select(d => d.Id).ToList();

        Assert.DoesNotContain("d1", q0); // owned by another symbol
        Assert.Contains("d1", q1);
    }

    [Fact]
    public void CurrentFetch_RespectsTheEightDayWindow()
    {
        var story = Story("attr-24-intc-same-day");
        var q0 = Retrieval.Select(story, RetrievalLevel.Q0CurrentFetch).Select(d => d.Id).ToList();
        var q1 = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet).Select(d => d.Id).ToList();

        Assert.DoesNotContain("d0", q0); // fetched ten days before the query
        Assert.Contains("d0", q1);
    }

    [Fact]
    public void OracleRetrieval_IsScopedToTheQueryNarrative()
    {
        var story = Story("attr-09-aapl-two-stories");
        var oracle = Retrieval.Oracle(story).Select(d => d.Id).ToList();
        var q1 = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet).Select(d => d.Id).ToList();

        Assert.Contains("d1", oracle);
        Assert.DoesNotContain("d2", oracle);
        Assert.Contains("d2", q1);
    }

    // ------------------------------------------------------------ representation axis

    [Fact]
    public void Representation_IsMonotoneInWhatItExposes()
    {
        var story = Story("attr-01-wire-chain");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var r0 = Representation.Render(story, documents, RepresentationLevel.R0CurrentPackage);
        var r1 = Representation.Render(story, documents, RepresentationLevel.R1DescriptionsUrlsDomains);
        var r2 = Representation.Render(story, documents, RepresentationLevel.R2AuthorCanonicalWire);
        var r3 = Representation.Render(story, documents, RepresentationLevel.R3FullVersionChain);

        Assert.DoesNotContain("reuters.com", r0, StringComparison.Ordinal);
        Assert.DoesNotContain("url=", r0, StringComparison.Ordinal);
        Assert.DoesNotContain("author=", r0, StringComparison.Ordinal);

        Assert.Contains("reuters.com", r1, StringComparison.Ordinal);
        Assert.Contains("url=", r1, StringComparison.Ordinal);
        Assert.DoesNotContain("author=", r1, StringComparison.Ordinal);

        Assert.Contains("author=", r2, StringComparison.Ordinal);
        Assert.Contains("canonical=", r2, StringComparison.Ordinal);
        Assert.Contains("wire=", r2, StringComparison.Ordinal);

        Assert.Contains("body=", r3, StringComparison.Ordinal);
        Assert.Contains("fetched=", r3, StringComparison.Ordinal);
    }

    [Fact]
    public void Representation_NeverLeaksFixtureGroundTruth()
    {
        foreach (var story in FixtureCorpus.All)
        {
            var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
            foreach (var level in Arms.Representations)
            {
                var text = Representation.Render(story, documents, level);
                Assert.DoesNotContain(":q", text, StringComparison.Ordinal);
                Assert.DoesNotContain(":other", text, StringComparison.Ordinal);
                Assert.DoesNotContain("NarrativeKey", text, StringComparison.Ordinal);
                Assert.DoesNotContain("ground truth", text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // ------------------------------------------------------------ rule baseline

    [Fact]
    public void RuleAttributor_AbstainsOnUnknowableFixture()
    {
        var story = Story("attr-21-berkshire-undated");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var prediction = new RuleAttributor().Attribute(story, documents, RepresentationLevel.R3FullVersionChain);

        Assert.True(prediction.Origin.Abstained);
        Assert.True(prediction.Unknowable);
        Assert.Empty(prediction.Origin.DocumentIds);
        Assert.NotNull(prediction.Origin.Reason);
    }

    [Fact]
    public void RuleAttributor_FullEvidence_IdentifiesTheChainOrigin()
    {
        var story = Story("attr-01-wire-chain");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var prediction = new RuleAttributor().Attribute(story, documents, RepresentationLevel.R3FullVersionChain);

        Assert.Equal(new[] { "d1" }, prediction.Origin.DocumentIds);
        Assert.Contains(prediction.Republications, r => r.FromDocumentId == "d1" && r.ToDocumentId == "d2");
        Assert.Contains(prediction.Amplifications, a => a.DocumentId == "d4");
    }

    [Fact]
    public void RuleAttributor_TitleCollision_MergesVersionsAtLowRepresentationButNotAtFullEvidence()
    {
        var story = Story("attr-15-amzn-title-collision");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var attributor = new RuleAttributor();

        var r0 = attributor.Attribute(story, documents, RepresentationLevel.R0CurrentPackage);
        var r3 = attributor.Attribute(story, documents, RepresentationLevel.R3FullVersionChain);

        // R0 sees only the title, so two genuinely different stories collapse
        // into one identity group; R3's body fingerprints separate them.
        Assert.Single(r0.IndependentGroups);
        Assert.Equal(2, r3.IndependentGroups.Count);
    }

    [Fact]
    public void RuleAttributor_DoesNotReadFetchTimeBelowR3()
    {
        var attributor = new RuleAttributor();
        foreach (var storyId in new[] { "attr-01-wire-chain", "attr-09-aapl-two-stories", "attr-18-aapl-crawl-lag" })
        {
            var story = Story(storyId);
            var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
            var shuffled = ShuffleFetchTimes(documents);
            foreach (var level in new[]
                     {
                         RepresentationLevel.R0CurrentPackage,
                         RepresentationLevel.R1DescriptionsUrlsDomains,
                         RepresentationLevel.R2AuthorCanonicalWire,
                     })
            {
                var original = attributor.Attribute(story, documents, level);
                var perturbed = attributor.Attribute(story, shuffled, level);

                Assert.Equal(original.Origin.DocumentIds, perturbed.Origin.DocumentIds);
                Assert.Equal(original.Origin.Abstained, perturbed.Origin.Abstained);
                Assert.Equal(
                    original.Republications.Select(r => (r.FromDocumentId, r.ToDocumentId)),
                    perturbed.Republications.Select(r => (r.FromDocumentId, r.ToDocumentId)));
                Assert.Equal(
                    original.Amplifications.Select(a => a.DocumentId),
                    perturbed.Amplifications.Select(a => a.DocumentId));
                Assert.Equal(
                    original.IndependentGroups.Select(g => string.Join(",", g)),
                    perturbed.IndependentGroups.Select(g => string.Join(",", g)));
            }
        }
    }

    // Reassigns the fetch instants across documents. EARLIEST_OBSERVED is
    // allowed to change; every other target must not, because fetch time is
    // hidden below R3.
    private static IReadOnlyList<StudyDocument> ShuffleFetchTimes(IReadOnlyList<StudyDocument> documents)
    {
        var times = documents.Select(d => d.FetchedAt).OrderByDescending(t => t).ToList();
        return documents
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .Select((d, i) => d with { FetchedAt = times[i] })
            .ToList();
    }

    // ------------------------------------------------------------ metrics

    [Fact]
    public void Metrics_RelationCounts()
    {
        var counts = new RelationCounts(2, 1, 2);
        Assert.Equal(2.0 / 3.0, counts.Precision, 9);
        Assert.Equal(0.5, counts.Recall, 9);
        Assert.Equal(4.0 / 7.0, counts.F1, 9);
    }

    [Fact]
    public void Metrics_Wilson()
    {
        var (low, high) = Metrics.Wilson(5, 10);
        Assert.Equal(0.2366, low, 3);
        Assert.Equal(0.7634, high, 3);
        Assert.True(double.IsNaN(Metrics.Wilson(0, 0).Low));
    }

    [Fact]
    public void Metrics_BrierAndEce()
    {
        var pairs = new List<(double Confidence, bool Correct)>
        {
            (0.9, true), (0.8, true), (0.3, false), (0.1, false),
        };
        Assert.Equal(0.0375, Metrics.Brier(pairs), 9);
        Assert.Equal(0.175, Metrics.Ece(pairs), 9);
    }

    [Fact]
    public void Metrics_RiskCoverage()
    {
        var curve = Metrics.RiskCoverage(new List<(double Confidence, bool Correct)>
        {
            (0.9, true), (0.8, false), (0.5, true),
        });
        Assert.Equal(3, curve.Count);
        Assert.Equal(0.0, curve[0].Risk, 9);
        Assert.Equal(0.5, curve[1].Risk, 9);
        Assert.Equal(1.0 / 3.0, curve[2].Risk, 9);
    }

    [Fact]
    public void Metrics_BootstrapIsDeterministicAndBracketsTheStatistic()
    {
        var clusters = new[] { 1.0, 2.0, 3.0, 4.0, 5.0 };
        var first = Metrics.Bootstrap(clusters, sample => sample.Average(), resamples: 500, seed: 7);
        var second = Metrics.Bootstrap(clusters, sample => sample.Average(), resamples: 500, seed: 7);

        Assert.Equal(first, second);
        Assert.True(first.Low <= 3.0 && 3.0 <= first.High);
    }

    [Fact]
    public void Evaluator_OriginCounts_CountsWrongClaimsAsFalsePositives()
    {
        var story = Story("attr-01-wire-chain");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var wrong = new AttributionPrediction(
            story.Id, OriginClaim.Of("d2", 0.8), "d2",
            Array.Empty<RepublicationClaim>(), Array.Empty<AmplificationClaim>(), NoGroups, false,
            Array.Empty<string>(), null);
        var counts = Evaluator.OriginCounts(new StoryEvaluation(story, documents, wrong));

        Assert.Equal(0, counts.TruePositives);
        Assert.Equal(1, counts.FalsePositives);
        Assert.Equal(1, counts.FalseNegatives);
    }

    [Fact]
    public void Evaluator_Independence_IsPairwiseAgainstGroundTruthGroups()
    {
        var story = Story("attr-06-amd-independent");
        var documents = story.Documents;

        AttributionPrediction Prediction(IReadOnlyList<IReadOnlyList<string>> groups) =>
            new(story.Id, OriginClaim.Of("d1", 0.9), "d1",
                Array.Empty<RepublicationClaim>(), Array.Empty<AmplificationClaim>(), groups, false,
                Array.Empty<string>(), null);

        var correct = Evaluator.IndependentCounts(
            new StoryEvaluation(story, documents, Prediction(Groups(new[] { "d1" }, new[] { "d2" }))));
        var merged = Evaluator.IndependentCounts(
            new StoryEvaluation(story, documents, Prediction(Groups(new[] { "d1", "d2" }))));

        Assert.Equal(1, correct.TruePositives);
        Assert.Equal(0, correct.FalsePositives);
        Assert.Equal(0, correct.FalseNegatives);

        Assert.Equal(0, merged.TruePositives);
        Assert.Equal(1, merged.FalseNegatives);
    }

    [Fact]
    public void Evaluator_ScoresEarliestObservedAsItsOwnTarget()
    {
        var story = Story("attr-18-aapl-crawl-lag");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        var earliest = documents.OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal).First().Id;

        Assert.True(Evaluator.EarliestObservedCorrect(
            new StoryEvaluation(story, documents, Prediction(story, new[] { "d1" }, earliest))));
        Assert.False(Evaluator.EarliestObservedCorrect(
            new StoryEvaluation(story, documents, Prediction(story, new[] { "d1" }, "d1"))));
        Assert.NotEqual("d1", earliest);
    }

    [Fact]
    public void Evaluator_ReportsMacroF1AlongsideMicroF1()
    {
        var a = Story("attr-01-wire-chain");
        var b = Story("attr-09-aapl-two-stories");
        var docsA = Retrieval.Select(a, RetrievalLevel.Q1FullCandidateSet);
        var docsB = Retrieval.Select(b, RetrievalLevel.Q1FullCandidateSet);

        var arm = new ArmResult(
            "macro-test",
            RepresentationLevel.R3FullVersionChain,
            RetrievalLevel.Q1FullCandidateSet,
            ReasoningMode.Deterministic,
            false,
            new[]
            {
                // Origin correct: per-story F1 = 1.
                new StoryEvaluation(a, docsA, Prediction(a, new[] { "d1" })),
                // Two wrong origin documents: per-story F1 = 0.
                new StoryEvaluation(b, docsB, Prediction(b, new[] { "d2", "d3" })),
            });

        var metrics = arm.Compute();
        Assert.Equal(0.5, metrics.MacroOriginF1, 9);
        // Micro is pulled down differently: tp=1, fp=2, fn=1 -> F1 = 0.4.
        Assert.Equal(0.4, metrics.Knowable.F1, 9);
    }

    private static AttributionPrediction Prediction(
        StoryFixture story,
        IReadOnlyList<string> originDocuments,
        string? earliestObserved = null,
        IReadOnlyList<IReadOnlyList<string>>? groups = null,
        bool abstained = false,
        double confidence = 0.8) =>
        new(
            story.Id,
            abstained || originDocuments.Count == 0
                ? OriginClaim.Abstain("test abstain", confidence)
                : new OriginClaim(originDocuments, confidence, false, null),
            earliestObserved,
            Array.Empty<RepublicationClaim>(),
            Array.Empty<AmplificationClaim>(),
            groups ?? NoGroups,
            abstained,
            Array.Empty<string>(),
            null);

    // ------------------------------------------------------------ model schema

    [Fact]
    public void Parser_AcceptsAValidM0Verdict()
    {
        var story = Story("attr-01-wire-chain");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        const string json =
            "{\"origin\":\"d1\",\"earliest_observed\":\"d1\"," +
            "\"republications\":[[\"d1\",\"d2\"]],\"amplifications\":[\"d4\"]," +
            "\"independent_groups\":[[\"d1\",\"d2\",\"d3\",\"d4\"]],\"unknowable\":false}";

        Assert.True(ModelPredictionParser.TryParse(
            json, ReasoningMode.M0FinalVerdict, story, documents, out var prediction, out var error), error);
        Assert.NotNull(prediction);
        Assert.Equal(new[] { "d1" }, prediction!.Origin.DocumentIds);
        Assert.Equal("d1", prediction.EarliestObservedDocumentId);
    }

    [Fact]
    public void Parser_AcceptsM1AbstainWithConfidence()
    {
        var story = Story("attr-21-berkshire-undated");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        const string json =
            "{\"origin\":{\"docs\":[],\"confidence\":0.2,\"abstain\":true,\"reason\":\"no lineage\"}," +
            "\"earliest_observed\":\"d1\",\"republications\":[],\"amplifications\":[]," +
            "\"independent_groups\":[[\"d1\"],[\"d2\"],[\"d3\"]],\"unknowable\":true," +
            "\"citations\":[],\"what_would_settle_it\":\"canonical URL\"}";

        Assert.True(ModelPredictionParser.TryParse(
            json, ReasoningMode.M1CitedHypotheses, story, documents, out var prediction, out var error), error);
        Assert.True(prediction!.Origin.Abstained);
        Assert.Equal(0.2, prediction.Origin.Confidence, 9);
        Assert.True(prediction.Unknowable);
    }

    [Fact]
    public void Parser_RejectsMalformedAndUnsupportedAnswers()
    {
        var story = Story("attr-01-wire-chain");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);

        Assert.False(ModelPredictionParser.TryParse(
            "{not json", ReasoningMode.M0FinalVerdict, story, documents, out _, out _));

        const string unknownDocument =
            "{\"origin\":\"zzz\",\"earliest_observed\":\"d1\",\"republications\":[]," +
            "\"amplifications\":[],\"independent_groups\":[],\"unknowable\":false}";
        Assert.False(ModelPredictionParser.TryParse(
            unknownDocument, ReasoningMode.M0FinalVerdict, story, documents, out _, out var unknownError));
        Assert.Contains("zzz", unknownError, StringComparison.Ordinal);

        const string uncitedOrigin =
            "{\"origin\":{\"docs\":[\"d1\"],\"confidence\":0.9,\"abstain\":false,\"reason\":null}," +
            "\"earliest_observed\":\"d1\",\"republications\":[],\"amplifications\":[]," +
            "\"independent_groups\":[[\"d1\"]],\"unknowable\":false,\"citations\":[]}";
        Assert.False(ModelPredictionParser.TryParse(
            uncitedOrigin, ReasoningMode.M1CitedHypotheses, story, documents, out _, out var citationError));
        Assert.Contains("citation", citationError, StringComparison.Ordinal);
    }

    [Fact]
    public void Parser_NormalizesUnlistedDocumentsIntoTheIndependencePartition()
    {
        var story = Story("attr-06-amd-independent");
        var documents = Retrieval.Select(story, RetrievalLevel.Q1FullCandidateSet);
        const string json =
            "{\"origin\":\"d1\",\"earliest_observed\":\"d1\",\"republications\":[]," +
            "\"amplifications\":[],\"independent_groups\":[[\"d1\"]],\"unknowable\":false}";

        Assert.True(ModelPredictionParser.TryParse(
            json, ReasoningMode.M0FinalVerdict, story, documents, out var prediction, out var error), error);
        Assert.Equal(2, prediction!.IndependentGroups.Count);
        Assert.Contains(prediction.IndependentGroups, g => g.Contains("d2"));
    }

    // ------------------------------------------------------------ caching

    [Fact]
    public async Task CachingModel_SamePromptHitsTheCache()
    {
        var directory = Path.Combine(Path.GetTempPath(), "attr-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var inner = new CountingModel();
            var cached = new CachingAttributionModel(inner, directory, "test-v1");

            var first = await cached.GenerateAsync("same prompt");
            var second = await cached.GenerateAsync("same prompt");

            Assert.False(first.FromCache);
            Assert.True(second.FromCache);
            Assert.Equal(1, inner.Calls);
            Assert.Equal(first.Text, second.Text);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class CountingModel : IAttributionModel
    {
        public int Calls { get; private set; }

        public string ModelId => "counting-model";

        public Task<ModelReply> GenerateAsync(string prompt, CancellationToken ct = default)
        {
            Calls++;
            var text = "{\"ok\":true}";
            return Task.FromResult(new ModelReply(text, false, prompt.Length, text.Length));
        }
    }

    // ------------------------------------------------------------ isolation

    [Fact]
    public void StudyProject_DoesNotReferenceTheWebHost()
    {
        var root = RepoRoot();
        var csproj = Path.Combine(
            root, "backend", "StockTimeMachine.AttributionStudy", "StockTimeMachine.AttributionStudy.csproj");

        Assert.True(File.Exists(csproj), csproj);
        Assert.DoesNotContain("StockTimeMachine.Web", File.ReadAllText(csproj), StringComparison.Ordinal);
    }

    // The property that matters is production -> study, not only study -> Web.
    [Fact]
    public void ProductionProjects_DoNotReferenceTheAttributionStudy()
    {
        var root = RepoRoot();
        foreach (var file in new[]
                 {
                     Path.Combine(root, "backend", "StockTimeMachine.Web", "StockTimeMachine.Web.csproj"),
                     Path.Combine(root, "backend", "StockTimeMachine", "StockTimeMachine.csproj"),
                 })
        {
            Assert.True(File.Exists(file), file);
            Assert.DoesNotContain("AttributionStudy", File.ReadAllText(file), StringComparison.Ordinal);
        }

        var coreReferences = typeof(HistoricalSnapshot).Assembly
            .GetReferencedAssemblies().Select(a => a.Name ?? "");
        Assert.DoesNotContain("AttributionStudy", string.Join(",", coreReferences), StringComparison.Ordinal);
    }

    [Fact]
    public void FixtureCorpus_CoversEveryStratum()
    {
        var strata = FixtureCorpus.All.Select(s => s.Stratum).Distinct().ToList();
        Assert.Equal(Enum.GetValues<FixtureStratum>().Length, strata.Count);
        Assert.True(FixtureCorpus.All.Count >= 20);
    }

    [Fact]
    public void FixtureCorpus_DocumentsAreInternallyConsistent()
    {
        foreach (var story in FixtureCorpus.All)
        {
            Assert.Contains(story.Documents, d => d.Id == story.QueryDocumentId);
            Assert.All(story.Documents, d => Assert.False(string.IsNullOrWhiteSpace(d.Url)));
            Assert.All(story.Documents, d => Assert.False(string.IsNullOrWhiteSpace(d.Title)));
            Assert.Equal(story.Documents.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count(), story.Documents.Count);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "backend", "StockTimeMachine.Web", "StockTimeMachine.Web.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repository root not found from " + AppContext.BaseDirectory);
    }
}
