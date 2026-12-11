using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StockTimeMachine.AttributionStudy;
using Xunit;

namespace StockTimeMachine.Tests;

// Guards for the hybrid human-validation tooling: the review-packet exporter
// must never carry hindsight, sampling must be deterministic under a seed, the
// pre-annotation schema must stay constrained, and the agreement math must
// match hand-computed fixtures. No production behaviour is exercised.
public class HybridValidationTests
{
    private static readonly DateOnly Peak = new(2026, 1, 10);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------ fixtures

    private static HypeCaseDetail Detail(string symbol, DateOnly peak) => new()
    {
        CompanySymbol = symbol,
        PeakDate = peak,
        DailyReturnPct = 12.5m,
        Reaction = new List<HypeCaseReaction>
        {
            new() { Date = peak, Close = 123.45m },
            new() { Date = peak.AddDays(1), Close = 130.00m },
        },
        PrePeakThreads = new List<HypeCaseThread>
        {
            new()
            {
                RepresentativeTitle = $"{symbol} earnings beat",
                ArticleIds = new List<string> { $"{symbol}-a1", $"{symbol}-a2" },
                ArticleDates = new Dictionary<string, DateOnly>
                {
                    [$"{symbol}-a1"] = peak.AddDays(-2),
                    [$"{symbol}-a2"] = peak.AddDays(-1),
                },
                TopCategory = "FINANCIAL",
                CategoryBasis = "keyword",
                CategoryRationale = "earnings",
            },
        },
        Evidence = new HypeCaseEvidence
        {
            News = new List<HypeCaseNewsItem>
            {
                new()
                {
                    Title = $"{symbol} raises guidance",
                    Source = "GDELT via reuters.com",
                    PublishedAt = peak.ToDateTime(new TimeOnly(14, 0), DateTimeKind.Utc),
                    Url = "https://www.reuters.com/markets/x?utm_source=feed",
                },
                new()
                {
                    Title = $"{symbol} analyst note",
                    Source = "MarketAux",
                    PublishedAt = peak.AddDays(-1).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
                    Url = "https://finance.yahoo.com/news/y",
                },
            },
        },
    };

    private static string RegistryJson(params HypeCaseDetail[] details)
    {
        var rows = details.Select(d => new Dictionary<string, object?>
        {
            ["Id"] = $"{d.CompanySymbol}:{d.PeakDate:yyyy-MM-dd}",
            ["Symbol"] = d.CompanySymbol,
            ["PeakDate"] = d.PeakDate.ToString("yyyy-MM-dd"),
            ["DecisionDate"] = d.PeakDate.ToString("yyyy-MM-dd"),
            ["NewsSource"] = "GDELT",
            ["DailyReturnPct"] = 12.5,
            ["FlagsCsv"] = "price-spike",
            ["Completeness"] = "full",
            ["SignalsJson"] = "[]",
            ["CaseJson"] = JsonSerializer.Serialize(d, Web),
        }).ToList();
        return JsonSerializer.Serialize(rows, Web);
    }

    private static ReviewPacket Packet(int target = 100, string seed = "seed-1") =>
        ReviewPacketExporter.Build(
            RegistrySnapshot.Parse(RegistryJson(Detail("AAA", Peak), Detail("BBB", Peak))),
            target,
            seed,
            CaseIndex.CreateNew());

    // ------------------------------------------------------------ exporter

    [Fact]
    public void Packet_CarriesOnlyPreEventFields_NoHindsight()
    {
        var packet = Packet();

        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "itemId", "caseId", "symbol", "clusterId", "clusterSize", "kind", "title",
            "publisher", "domain", "url", "publishedDate", "originCandidate",
            "originCandidateReason", "provenanceEvidenceAvailable", "provenanceEvidence",
        };
        using var document = JsonDocument.Parse(packet.ToJson());
        var items = document.RootElement.GetProperty("items");
        Assert.True(items.GetArrayLength() > 0);
        foreach (var item in items.EnumerateArray())
            foreach (var property in item.EnumerateObject())
                Assert.Contains(property.Name, allowed);

        foreach (var text in new[] { packet.ToCsv(), packet.ToMarkdown(), packet.ToJson() })
        {
            Assert.DoesNotContain("Reaction", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DailyReturnPct", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Close", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("123.45", text, StringComparison.Ordinal);
            Assert.DoesNotContain("130.00", text, StringComparison.Ordinal);
            Assert.DoesNotContain("peakDate", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Packet_ExposesThePreEventEvidenceItDoesHave()
    {
        var packet = Packet();
        var csv = packet.ToCsv();

        Assert.StartsWith(
            "item_id,case_id,symbol,cluster_id,cluster_size,kind,title,publisher,domain,url," +
            "published_date,origin_candidate,origin_candidate_reason,narrative_question," +
            "narrative_options,provenance_question,provenance_evidence",
            csv, StringComparison.Ordinal);
        Assert.Contains("AAA earnings beat", csv, StringComparison.Ordinal);
        Assert.Contains("reuters.com", csv, StringComparison.Ordinal);
        Assert.Contains("https://www.reuters.com/markets/x?utm_source=feed", csv, StringComparison.Ordinal);
        Assert.Contains("2026-01-08", csv, StringComparison.Ordinal);
        Assert.Contains("Is this article/thread about this company's narrative?", csv, StringComparison.Ordinal);
        Assert.Contains("yes|no|unclear", csv, StringComparison.Ordinal);
        Assert.Contains(packet.Items, i => i.OriginCandidate);
        Assert.Contains(packet.Items, i => i.Kind == PacketItemKind.Thread && i.ClusterSize == 2);
    }

    [Fact]
    public void Packet_ParsesBackFromItsJson()
    {
        var packet = Packet();
        var roundTrip = ReviewPacket.ParseJson(packet.ToJson());

        Assert.Equal(packet.Items.Select(i => i.ItemId), roundTrip.Items.Select(i => i.ItemId));
        Assert.Equal(packet.Items.Select(i => i.Title), roundTrip.Items.Select(i => i.Title));
        Assert.Equal(packet.Items.Select(i => i.PublishedDate), roundTrip.Items.Select(i => i.PublishedDate));
        Assert.Equal(
            packet.Items.Select(i => string.Join(";", i.ProvenanceEvidence)),
            roundTrip.Items.Select(i => string.Join(";", i.ProvenanceEvidence)));
    }

    // ------------------------------------------------------------ blinding

    [Fact]
    public void CaseIds_DoNotRevealThePeakDate_ByEnumeration()
    {
        var cases = RegistrySnapshot.Parse(RegistryJson(Detail("AAA", Peak)));
        var index = CaseIndex.CreateNew();
        var packet = ReviewPacketExporter.Build(cases, 100, "seed-1", index);
        var caseId = packet.Items.First().CaseId;

        // The reported attack: registry ids are SYMBOL:yyyy-MM-dd, so an unkeyed
        // hash of the id can be brute-forced over a date range. No candidate date
        // may reproduce the exported id.
        for (var date = Peak.AddDays(-500); date <= Peak.AddDays(500); date = date.AddDays(1))
        {
            var guess = "case-" + Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes($"AAA:{date:yyyy-MM-dd}")))[..10].ToLowerInvariant();
            Assert.NotEqual(guess, caseId);
        }
        Assert.DoesNotContain(Peak.ToString("yyyy-MM-dd"), caseId, StringComparison.Ordinal);

        // The salt is owner-only material and is never serialized with the packet.
        var json = packet.ToJson();
        Assert.DoesNotContain(index.Salt, json, StringComparison.Ordinal);
        Assert.DoesNotContain("salt", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CaseIds_AreStableForTheSameRegistryAndOwnerIndex()
    {
        var cases = RegistrySnapshot.Parse(RegistryJson(Detail("AAA", Peak), Detail("BBB", Peak)));
        var index = CaseIndex.CreateNew();

        string Ids(ReviewPacket packet) =>
            string.Join(",", packet.Items.Select(i => i.CaseId).Distinct().OrderBy(x => x, StringComparer.Ordinal));

        var first = ReviewPacketExporter.Build(cases, 100, "seed-1", index);
        var second = ReviewPacketExporter.Build(cases, 100, "seed-1", index);
        var restored = ReviewPacketExporter.Build(cases, 100, "seed-1", CaseIndex.Parse(index.ToJson()));

        Assert.Equal(Ids(first), Ids(second));
        Assert.Equal(Ids(first), Ids(restored));
        Assert.Equal(
            string.Join(",", cases.Select(c => c.Id).OrderBy(x => x, StringComparer.Ordinal)),
            string.Join(",", index.Cases.Values.OrderBy(x => x, StringComparer.Ordinal)));
    }

    // ------------------------------------------------------------ sampling

    [Fact]
    public void Sampling_IsDeterministicUnderASeed_AndRespectsTheTarget()
    {
        var cases = RegistrySnapshot.Parse(RegistryJson(
            Detail("AAA", Peak), Detail("BBB", Peak), Detail("CCC", Peak), Detail("DDD", Peak)));
        var index = CaseIndex.CreateNew();

        var first = ReviewPacketExporter.Build(cases, 5, "seed-1", index);
        var second = ReviewPacketExporter.Build(cases, 5, "seed-1", index);
        var other = ReviewPacketExporter.Build(cases, 5, "seed-2", index);

        Assert.Equal(5, first.Items.Count);
        Assert.Equal(
            string.Join(",", first.Items.Select(i => i.ItemId)),
            string.Join(",", second.Items.Select(i => i.ItemId)));
        Assert.NotEqual(
            string.Join(",", first.Items.Select(i => i.ItemId)),
            string.Join(",", other.Items.Select(i => i.ItemId)));

        var population = ReviewPacketExporter.BuildPopulation(cases, index)
            .Select(i => i.ItemId).ToHashSet(StringComparer.Ordinal);
        Assert.All(first.Items, item => Assert.Contains(item.ItemId, population));
    }

    [Fact]
    public void SamplingPlan_StatesItsAssumptionsAndReachablePrecision()
    {
        var population = ReviewPacketExporter.BuildPopulation(
            RegistrySnapshot.Parse(RegistryJson(Detail("AAA", Peak), Detail("BBB", Peak), Detail("CCC", Peak))),
            CaseIndex.CreateNew());
        var plan = SamplingPlan.Build(population, 100);

        Assert.Contains("p = 0.5", plan.MinimumSampleJustification, StringComparison.Ordinal);
        Assert.Contains("95%", plan.MinimumSampleJustification, StringComparison.Ordinal);
        Assert.Contains("design effect", plan.MinimumSampleJustification, StringComparison.Ordinal);
        Assert.Contains("human hours", plan.ExpectedHumanHours, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(population.Count, plan.Strata.Sum(s => s.Population));
        Assert.Equal(Math.Min(100, population.Count), plan.Strata.Sum(s => s.Quota));
    }

    [Fact]
    public void ClusterSizes_CountOnlyIncludedPreEventItems()
    {
        var detail = Detail("AAA", Peak);
        detail.PrePeakThreads[0].ArticleIds.Add("AAA-post");
        detail.PrePeakThreads[0].ArticleDates["AAA-post"] = Peak.AddDays(1);
        detail.Evidence.News.Add(new HypeCaseNewsItem
        {
            Title = "AAA after the move",
            Source = "GDELT",
            PublishedAt = Peak.AddDays(1).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
            Url = "https://example.com/after",
        });

        var packet = ReviewPacketExporter.Build(
            RegistrySnapshot.Parse(RegistryJson(detail)), 100, "seed-1", CaseIndex.CreateNew());

        var thread = packet.Items.Single(i => i.Kind == PacketItemKind.Thread);
        Assert.Equal(2, thread.ClusterSize); // the post-peak member is not counted
        Assert.DoesNotContain(packet.Items, i => i.Title == "AAA after the move");

        var evidence = packet.Items.Where(i => i.Kind == PacketItemKind.Article).ToList();
        Assert.Equal(2, evidence.Count);
        Assert.All(evidence, i => Assert.Equal(evidence.Count, i.ClusterSize));
    }

    // ------------------------------------------------------------ pre-annotation

    private static Dictionary<string, object?> Annotation(
        string itemId, string label, double confidence, string? quote,
        string field = "title", string rationale = "the title names the company")
    {
        var evidence = quote is null
            ? Array.Empty<object>()
            : new object[]
            {
                new Dictionary<string, object?> { ["field"] = field, ["quote"] = quote },
            };
        return new Dictionary<string, object?>
        {
            ["item_id"] = itemId,
            ["label"] = label,
            ["confidence"] = confidence,
            ["evidence"] = evidence,
            ["rationale"] = rationale,
        };
    }

    private static string AnnotationsJson(params Dictionary<string, object?>[] annotations) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["annotations"] = annotations }, Web);

    [Fact]
    public void PreAnnotation_AcceptsAConstrainedAnswerWithEvidence()
    {
        var packet = Packet();
        var item = packet.Items.First();
        var json = AnnotationsJson(Annotation(item.ItemId, "yes", 0.8, item.Title));

        Assert.True(PreAnnotationSchema.TryParse(json, packet.Items, out var result), string.Join("; ", result.Errors));
        Assert.True(result.IsValid);
        var annotation = Assert.Single(result.Annotations);
        Assert.Equal(item.ItemId, annotation.ItemId);
        Assert.Equal(PreAnnotationLabel.Yes, annotation.Label);
        Assert.Equal(0.8, annotation.Confidence, 9);
        Assert.Equal("title", annotation.Evidence.Single().Field);
    }

    [Theory]
    [InlineData("maybe", 0.8)]
    [InlineData("yes", 1.5)]
    public void PreAnnotation_RejectsOutOfSchemaLabelsAndConfidence(string label, double confidence)
    {
        var packet = Packet();
        var item = packet.Items.First();
        var json = AnnotationsJson(Annotation(item.ItemId, label, confidence, item.Title));

        Assert.False(PreAnnotationSchema.TryParse(json, packet.Items, out var result));
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void PreAnnotation_RejectsUnknownItemsAndQuotesThatAreNotInThePacket()
    {
        var packet = Packet();
        var item = packet.Items.First();

        Assert.False(PreAnnotationSchema.TryParse(
            AnnotationsJson(Annotation("not-an-item", "yes", 0.8, item.Title)), packet.Items, out var unknown));
        Assert.Contains(unknown.Errors, e => e.Contains("not-an-item", StringComparison.Ordinal));

        Assert.False(PreAnnotationSchema.TryParse(
            AnnotationsJson(Annotation(item.ItemId, "yes", 0.8, "a phrase that is not in the packet")),
            packet.Items, out var badQuote));
        Assert.Contains(badQuote.Errors, e => e.Contains("quote", StringComparison.OrdinalIgnoreCase));

        // Strictly verbatim: a case change is not evidence.
        var upper = item.Title.ToUpperInvariant();
        Assert.NotEqual(item.Title, upper);
        Assert.False(PreAnnotationSchema.TryParse(
            AnnotationsJson(Annotation(item.ItemId, "yes", 0.8, upper)), packet.Items, out var wrongCase));
        Assert.Contains(wrongCase.Errors, e => e.Contains("verbatim", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PreAnnotation_RejectsDuplicateItems_AndRequiresEvidenceForADecidedLabel()
    {
        var packet = Packet();
        var item = packet.Items.First();

        Assert.False(PreAnnotationSchema.TryParse(
            AnnotationsJson(
                Annotation(item.ItemId, "yes", 0.8, item.Title),
                Annotation(item.ItemId, "no", 0.7, item.Title)),
            packet.Items, out var duplicate));
        Assert.Contains(duplicate.Errors, e => e.Contains("duplicate", StringComparison.OrdinalIgnoreCase));

        Assert.False(PreAnnotationSchema.TryParse(
            AnnotationsJson(Annotation(item.ItemId, "yes", 0.8, null)), packet.Items, out var noEvidence));
        Assert.Contains(noEvidence.Errors, e => e.Contains("evidence", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PreAnnotation_UncertainIsExplicit_AndOnlyPrioritizesTheQueue()
    {
        var packet = Packet();
        var first = packet.Items[0];
        var second = packet.Items[1];
        var third = packet.Items[2];
        var json = AnnotationsJson(
            Annotation(first.ItemId, "yes", 0.9, first.Title),
            Annotation(second.ItemId, "uncertain", 0.4, null, rationale: "title is ambiguous"),
            Annotation(third.ItemId, "no", 0.3, third.Title));

        Assert.True(PreAnnotationSchema.TryParse(json, packet.Items, out var result), string.Join("; ", result.Errors));
        var uncertain = result.Annotations.Single(a => a.Label == PreAnnotationLabel.Uncertain);
        Assert.Empty(uncertain.Evidence);
        Assert.Equal("title is ambiguous", uncertain.Rationale);

        var queue = PreAnnotationQueue.Prioritize(packet.Items, result.Annotations);
        Assert.Equal(second.ItemId, queue[0].Item.ItemId);   // uncertain first
        Assert.Equal(third.ItemId, queue[1].Item.ItemId);    // then low confidence
        Assert.Equal(PreAnnotationQueue.UnannotatedPriority, queue[2].Priority); // then unannotated
        Assert.Equal(first.ItemId, queue[^1].Item.ItemId);   // confident answers last
        Assert.Equal(packet.Items.Count, queue.Count);       // every item is kept
        Assert.Contains(queue, q => q.Annotation is null);
    }

    // ------------------------------------------------------------ agreement

    private static IReadOnlyList<IReadOnlyList<string?>> Labels(params string?[][] units) =>
        units.Select(u => (IReadOnlyList<string?>)u).ToList();

    // 4 units x 3 coders. Hand-computed: D_o = 4, expected disagreement = 72/11.
    private static readonly IReadOnlyList<IReadOnlyList<string?>> AgreementFixture = Labels(
        new[] { "A", "A", "B" },
        new[] { "A", "B", "B" },
        new[] { "A", "A", "A" },
        new[] { "B", "B", "B" });

    [Fact]
    public void Agreement_AlphaMatchesTheHandComputedFixture()
    {
        Assert.Equal(1.0 - 44.0 / 72.0, HybridAgreement.KrippendorffAlphaNominal(AgreementFixture), 9);
    }

    [Fact]
    public void Agreement_Ac1MatchesTheHandComputedFixture()
    {
        // pi_A = pi_B = 0.5 -> p_e = 0.5; p_o = 2/3 -> AC1 = 1/3.
        Assert.Equal(1.0 / 3.0, HybridAgreement.GwetAc1(AgreementFixture), 9);
    }

    [Fact]
    public void Agreement_IsOneUnderPerfectAgreement()
    {
        var perfect = Labels(new[] { "A", "A", "A" }, new[] { "B", "B", "B" });
        Assert.Equal(1.0, HybridAgreement.KrippendorffAlphaNominal(perfect), 9);
        Assert.Equal(1.0, HybridAgreement.GwetAc1(perfect), 9);
    }

    [Fact]
    public void Agreement_ReportSeparatesReliabilityFromValidity_AndReportsPrevalence()
    {
        var report = HybridAgreement.Analyze(AgreementFixture);

        Assert.Equal(4, report.Units);
        Assert.Equal(3, report.Coders);
        Assert.Equal(12, report.Ratings);
        Assert.Equal(0, report.MissingLabels);
        Assert.Equal(2.0 / 3.0, report.ObservedAgreement, 9);
        Assert.Equal(0.5, report.Prevalence["A"], 9);
        Assert.Equal(0.5, report.Prevalence["B"], 9);
        Assert.Equal(0.15, report.UnanimousWilson.Low, 2);
        Assert.Equal(0.85, report.UnanimousWilson.High, 2);
        Assert.True(report.SharedModelFamilyLimitation);
        Assert.Contains("NOT MEASURED", report.ValidityStatus, StringComparison.Ordinal);
        Assert.Contains(report.Notes, n => n.Contains("not label validity", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Agreement_TreatsUnclearAsMissing_NeverAsACategory()
    {
        var report = HybridAgreement.Analyze(Labels(new[] { "yes", "unclear", "no" }));

        Assert.Equal(1, report.Units);
        Assert.Equal(2, report.Ratings);
        Assert.Equal(1, report.MissingLabels);
        Assert.DoesNotContain("unclear", report.Prevalence.Keys);
        Assert.Equal(0.0, report.KrippendorffAlpha, 9);
        Assert.Equal(-1.0, report.GwetAc1, 9);
    }
}
