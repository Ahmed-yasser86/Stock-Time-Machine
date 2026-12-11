namespace StockTimeMachine.AttributionStudy;

// Controlled fixture corpus with fixture-defined ground truth. The provenance
// chains are synthetic on purpose: no crawl, no provider cap and no real
// timestamp ambiguity stands between the definition and the label. Difficult
// negatives (same company/different story, same story/different company,
// near-identical titles with different bodies, crawl-lag reversals, undated and
// paywalled documents) are included so a title-overlap heuristic cannot win.
public static class FixtureCorpus
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<StoryFixture> All { get; } = Build();

    public static IEnumerable<StoryFixture> ByStratum(FixtureStratum stratum) =>
        All.Where(s => s.Stratum == stratum);

    private static string U(string domain, string id) => $"https://{domain}/stories/{id}";

    private static StudyDocument Doc(
        string id,
        string domain,
        string symbol,
        string title,
        string description,
        int fetchedMinutes,
        int? publishedMinutes = null,
        string? author = null,
        string? canonical = null,
        string? wire = null,
        DocumentKind kind = DocumentKind.News,
        string? body = null,
        bool paywalled = false) =>
        new(
            Id: id,
            Title: title,
            Description: description,
            Url: U(domain, id),
            Domain: domain,
            Author: author,
            CanonicalUrl: canonical,
            WireCredit: wire,
            PublishedAt: publishedMinutes is null ? null : T0.AddMinutes(publishedMinutes.Value),
            FetchedAt: T0.AddMinutes(fetchedMinutes),
            Symbol: symbol,
            Kind: kind,
            BodyText: body ?? title + ". " + description,
            Paywalled: paywalled,
            // Replaced by Story() from the explicit narrative membership list.
            NarrativeKey: "unset");

    private static StoryFixture Story(
        string id,
        string symbol,
        string queryDocumentId,
        string queryNarrative,
        FixtureStratum stratum,
        IReadOnlyList<StudyDocument> documents,
        IReadOnlyList<string> queryNarrativeDocumentIds,
        string? originDocumentId,
        IReadOnlyList<(string From, string To)>? republicationEdges = null,
        IReadOnlyList<string>? amplificationDocumentIds = null,
        IReadOnlyList<IReadOnlyList<string>>? originGroups = null,
        bool unknowable = false,
        string unknowableReason = "")
    {
        if (!queryNarrativeDocumentIds.Contains(queryDocumentId, StringComparer.Ordinal))
            throw new InvalidOperationException($"query document {queryDocumentId} must belong to the query narrative in {id}");
        if (originDocumentId is not null && !documents.Any(d => d.Id == originDocumentId))
            throw new InvalidOperationException($"origin {originDocumentId} is not a document of {id}");

        var keyed = documents
            .Select(d => d with
            {
                NarrativeKey = queryNarrativeDocumentIds.Contains(d.Id, StringComparer.Ordinal)
                    ? id + ":q"
                    : id + ":other",
            })
            .ToList();

        return new StoryFixture(
            id,
            symbol,
            queryDocumentId,
            queryNarrative,
            stratum,
            keyed,
            new StoryLabels(
                originDocumentId,
                republicationEdges ?? Array.Empty<(string, string)>(),
                amplificationDocumentIds ?? Array.Empty<string>(),
                originGroups ?? keyed.Select(d => (IReadOnlyList<string>)new[] { d.Id }).ToList(),
                unknowable,
                unknowableReason));
    }

    private static IReadOnlyList<StoryFixture> Build() => new[]
    {
        // ---------------------------------------------------------------- chains
        Story(
            "attr-01-wire-chain", "AAPL", "d1",
            "Apple expands its supplier network in India",
            FixtureStratum.SyndicationChain,
            new[]
            {
                Doc("d1", "reuters.com", "AAPL",
                    "Apple expands supplier network in India",
                    "The iPhone maker added two Indian suppliers.", 0, 0,
                    author: "Reuters News", wire: "Reuters"),
                Doc("d2", "finance.yahoo.com", "AAPL",
                    "Apple expands supplier network in India",
                    "The iPhone maker added two Indian suppliers.", 60, 40,
                    wire: "Reuters", canonical: U("reuters.com", "d1"),
                    body: "Apple expands supplier network in India. The iPhone maker added two Indian suppliers."),
                Doc("d3", "marketwatch.com", "AAPL",
                    "Apple adds Indian suppliers",
                    "Two new suppliers join Apple's network.", 90, 80,
                    wire: "Reuters", canonical: U("finance.yahoo.com", "d2")),
                Doc("d4", "x.com", "AAPL",
                    "Apple supplier expansion is huge $AAPL",
                    "Massive India push.", 100, 95, kind: DocumentKind.Social),
            },
            new[] { "d1", "d2", "d3", "d4" },
            "d1", new[] { ("d1", "d2"), ("d2", "d3") }, new[] { "d4" },
            new[] { new[] { "d1", "d2", "d3", "d4" } }),

        Story(
            "attr-02-cross-symbol", "MSFT", "d1",
            "Microsoft cloud outage hits customers",
            FixtureStratum.SyndicationChain,
            new[]
            {
                Doc("d1", "apnews.com", "NVDA",
                    "Microsoft cloud outage hits customers",
                    "Azure customers report failures.", 0, 0,
                    author: "Associated Press", wire: "AP"),
                Doc("d2", "cnbc.com", "MSFT",
                    "Microsoft cloud outage hits customers",
                    "Azure customers report failures.", 20, 15,
                    wire: "AP", canonical: U("apnews.com", "d1"),
                    body: "Microsoft cloud outage hits customers. Azure customers report failures."),
                Doc("d3", "theverge.com", "MSFT",
                    "Microsoft cloud outage spreads",
                    "More regions report Azure failures.", 40, 35,
                    canonical: U("cnbc.com", "d2")),
                Doc("d4", "reddit.com", "MSFT",
                    "Anyone else seeing Azure down?",
                    "Thread about the outage.", 50, kind: DocumentKind.Aggregator),
            },
            new[] { "d1", "d2", "d3", "d4" },
            "d1", new[] { ("d1", "d2"), ("d2", "d3") }, new[] { "d4" },
            new[] { new[] { "d1", "d2", "d3", "d4" } }),

        Story(
            "attr-03-tesla-recall", "TSLA", "d1",
            "Tesla recalls a batch of vehicles over a brake defect",
            FixtureStratum.SyndicationChain,
            new[]
            {
                Doc("d1", "reuters.com", "TSLA",
                    "Tesla recalls vehicles over brake defect",
                    "The recall covers 12,000 cars.", 0, 0,
                    author: "Reuters News", wire: "Reuters"),
                Doc("d2", "bloomberg.com", "TSLA",
                    "Tesla recalls vehicles over brake defect",
                    "The recall covers 12,000 cars.", 10, 5,
                    wire: "Reuters", canonical: U("reuters.com", "d1")),
                Doc("d3", "fool.com", "TSLA",
                    "Tesla recall: what investors should know",
                    "A 12,000-car recall over brakes.", 20, 18,
                    canonical: U("bloomberg.com", "d2")),
                Doc("d4", "linkedin.com", "TSLA",
                    "Tesla recall is a buying opportunity",
                    "Post about the recall.", 25, kind: DocumentKind.Social),
                Doc("d5", "benzinga.com", "TSLA",
                    "Tesla recalls 12,000 cars",
                    "Brake defect recall.", 30, 29,
                    canonical: U("bloomberg.com", "d2")),
            },
            new[] { "d1", "d2", "d3", "d4", "d5" },
            "d1",
            new[] { ("d1", "d2"), ("d2", "d3"), ("d2", "d5") },
            new[] { "d4" },
            new[] { new[] { "d1", "d2", "d3", "d4", "d5" } }),

        Story(
            "attr-04-jpm-outlook", "JPM", "d1",
            "JPMorgan lifts its net interest income outlook",
            FixtureStratum.SyndicationChain,
            new[]
            {
                Doc("d1", "wsj.com", "JPM",
                    "JPMorgan lifts net interest income outlook",
                    "The bank raised guidance at an investor day.", 0, 0,
                    author: "Jane Doe"),
                Doc("d2", "marketwatch.com", "JPM",
                    "JPMorgan lifts net interest income outlook",
                    "Guidance raised at investor day.", 15, 10,
                    canonical: U("wsj.com", "d1")),
                Doc("d3", "finance.yahoo.com", "JPM",
                    "JPMorgan raises NII guidance",
                    "The bank sees higher net interest income.", 25, 20,
                    canonical: U("wsj.com", "d1")),
                Doc("d4", "news.google.com", "JPM",
                    "JPMorgan lifts outlook",
                    "Aggregated coverage.", 30, kind: DocumentKind.Aggregator),
            },
            new[] { "d1", "d2", "d3", "d4" },
            "d1", new[] { ("d1", "d2"), ("d1", "d3") }, new[] { "d4" },
            new[] { new[] { "d1", "d2", "d3", "d4" } }),

        Story(
            "attr-05-exxon-fire", "XOM", "d1",
            "Fire at an Exxon refinery cuts output",
            FixtureStratum.SyndicationChain,
            new[]
            {
                Doc("d1", "bloomberg.com", "XOM",
                    "Fire at Exxon refinery cuts output",
                    "The Baytown unit was shut.", 0, 0, author: "Bloomberg"),
                Doc("d2", "reuters.com", "XOM",
                    "Fire at Exxon refinery cuts output",
                    "Baytown unit shut after fire.", 10, 8,
                    canonical: U("bloomberg.com", "d1")),
                Doc("d3", "apnews.com", "XOM",
                    "Exxon refinery fire reduces production",
                    "No injuries reported.", 20, 18,
                    wire: "Bloomberg", canonical: U("bloomberg.com", "d1")),
            },
            new[] { "d1", "d2", "d3" },
            "d1", new[] { ("d1", "d2"), ("d1", "d3") },
            originGroups: new[] { new[] { "d1", "d2", "d3" } }),

        // ----------------------------------------------------- independent pairs
        Story(
            "attr-06-amd-independent", "AMD", "d1",
            "AMD data-center demand is accelerating",
            FixtureStratum.IndependentPair,
            new[]
            {
                Doc("d1", "reuters.com", "AMD",
                    "AMD sees strong data-center demand",
                    "The chipmaker cited AI orders.", 0, 0, author: "Reuters"),
                Doc("d2", "semiaccurate.com", "AMD",
                    "AMD data-center demand is real",
                    "Independent analysis of AMD's server share.", 30, 28,
                    author: "Charlie Demerjian"),
            },
            new[] { "d1", "d2" },
            "d1", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-07-pfe-independent", "PFE", "d2",
            "Pfizer's late-stage trial missed its endpoint",
            FixtureStratum.IndependentPair,
            new[]
            {
                Doc("d1", "statnews.com", "PFE",
                    "Pfizer trial data disappoints",
                    "The late-stage readout missed.", 0, 0),
                Doc("d2", "fiercepharma.com", "PFE",
                    "Pfizer trial misses endpoint",
                    "An independent read of the same readout.", 20, 15),
            },
            new[] { "d1", "d2" },
            "d2", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-08-dis-independent", "DIS", "d2",
            "Disney's streaming unit turned a profit",
            FixtureStratum.IndependentPair,
            new[]
            {
                Doc("d1", "hollywoodreporter.com", "DIS",
                    "Disney streaming turns a profit",
                    "The unit reported positive income.", 0, 0),
                Doc("d2", "variety.com", "DIS",
                    "Disney streaming unit profitable",
                    "Independent report on the same quarter.", 10, 8),
                Doc("d3", "deadline.com", "DIS",
                    "Disney streaming profit confirmed",
                    "Follow-up on Variety's report.", 20, 18,
                    canonical: U("variety.com", "d2")),
            },
            new[] { "d1", "d2", "d3" },
            "d2", new[] { ("d2", "d3") },
            originGroups: new[] { new[] { "d1" }, new[] { "d2", "d3" } }),

        // ------------------------------------------- same company, other story
        Story(
            "attr-09-aapl-two-stories", "AAPL", "d1",
            "Apple beat earnings expectations",
            FixtureStratum.SameCompanyDifferentStory,
            new[]
            {
                Doc("d1", "reuters.com", "AAPL",
                    "Apple beats earnings expectations",
                    "Revenue topped consensus.", 0, 0),
                Doc("d2", "cnbc.com", "AAPL",
                    "Apple unveils new MacBook chip",
                    "The M-series chip was announced.", 10, 5),
            },
            new[] { "d1" },
            "d1", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-10-nvda-two-stories", "NVDA", "d1",
            "Nvidia announces a new GPU",
            FixtureStratum.SameCompanyDifferentStory,
            new[]
            {
                Doc("d1", "reuters.com", "NVDA",
                    "Nvidia announces new GPU",
                    "The data-center part ships this quarter.", 0, 0),
                Doc("d2", "bloomberg.com", "NVDA",
                    "Nvidia faces antitrust probe",
                    "Regulators opened a review.", 12, 6),
            },
            new[] { "d1" },
            "d1", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-11-tsla-two-stories", "TSLA", "d1",
            "Tesla raises prices on its lineup",
            FixtureStratum.SameCompanyDifferentStory,
            new[]
            {
                Doc("d1", "reuters.com", "TSLA",
                    "Tesla raises prices",
                    "The Model 3 price rose.", 0, 0),
                Doc("d2", "cnbc.com", "TSLA",
                    "Tesla stock drops after delivery miss",
                    "Deliveries came in below consensus.", 10, 5),
                Doc("d3", "finance.yahoo.com", "TSLA",
                    "Tesla delivery miss hits stock",
                    "Syndicated version of the delivery story.", 20, 15,
                    canonical: U("cnbc.com", "d2")),
            },
            new[] { "d1" },
            "d1",
            new[] { ("d2", "d3") },
            originGroups: new[] { new[] { "d1" }, new[] { "d2", "d3" } }),

        // ------------------------------------------- same story, other company
        Story(
            "attr-12-chip-curbs", "AAPL", "d1",
            "Chip export curbs tighten for US suppliers",
            FixtureStratum.SameStoryDifferentCompany,
            new[]
            {
                Doc("d1", "reuters.com", "AAPL",
                    "Chip export curbs tighten",
                    "New rules hit US suppliers.", 0, 0, wire: "Reuters"),
                Doc("d2", "cnbc.com", "NVDA",
                    "Chip export curbs tighten",
                    "New rules hit US suppliers.", 5, 5, wire: "Reuters",
                    canonical: U("reuters.com", "d1")),
                Doc("d3", "finance.yahoo.com", "AAPL",
                    "Chip curbs tighten again",
                    "Suppliers face new rules.", 10, 10,
                    canonical: U("reuters.com", "d1")),
            },
            new[] { "d1", "d2", "d3" },
            "d1", new[] { ("d1", "d2"), ("d1", "d3") },
            originGroups: new[] { new[] { "d1", "d2", "d3" } }),

        Story(
            "attr-13-ad-slowdown", "META", "d1",
            "Ad market slowdown deepens across social platforms",
            FixtureStratum.SameStoryDifferentCompany,
            new[]
            {
                Doc("d1", "theinformation.com", "META",
                    "Ad market slowdown deepens",
                    "Budgets are being cut.", 0, 0),
                Doc("d2", "businessinsider.com", "SNAP",
                    "Ad market slowdown hits social firms",
                    "Budgets are being cut across platforms.", 15, 10,
                    canonical: U("theinformation.com", "d1")),
            },
            new[] { "d1", "d2" },
            "d1", new[] { ("d1", "d2") },
            originGroups: new[] { new[] { "d1", "d2" } }),

        Story(
            "attr-14-fda-panel", "JNJ", "d1",
            "An FDA panel reviews a drug application",
            FixtureStratum.SameStoryDifferentCompany,
            new[]
            {
                Doc("d1", "statnews.com", "JNJ",
                    "FDA panel reviews drug",
                    "The advisory committee met.", 0, 0),
                Doc("d2", "reuters.com", "PFE",
                    "FDA panel reviews drug",
                    "The advisory committee met.", 5, 5, wire: "Reuters",
                    canonical: U("statnews.com", "d1")),
            },
            new[] { "d1", "d2" },
            "d1", new[] { ("d1", "d2") },
            originGroups: new[] { new[] { "d1", "d2" } }),

        // ----------------------------- near-identical titles, different bodies
        Story(
            "attr-15-amzn-title-collision", "AMZN", "d1",
            "Amazon launches a new delivery service",
            FixtureStratum.NearIdenticalTitleDifferentBody,
            new[]
            {
                Doc("d1", "reuters.com", "AMZN",
                    "Amazon launches new delivery service",
                    "The service ships packages in 24 hours.", 0, 0,
                    body: "Amazon launched a same-day parcel network for third-party sellers."),
                Doc("d2", "techcrunch.com", "AMZN",
                    "Amazon launches new delivery service",
                    "AWS adds a new inference tier.", 10, 8,
                    body: "Amazon Web Services announced a lower-latency inference instance."),
            },
            new[] { "d1" },
            "d1", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-16-goog-title-collision", "GOOG", "d2",
            "Google updates its search algorithm",
            FixtureStratum.NearIdenticalTitleDifferentBody,
            new[]
            {
                Doc("d1", "searchengineland.com", "GOOG",
                    "Google updates search algorithm",
                    "Core ranking refresh rolled out.", 0, 0,
                    body: "Google began a core ranking update affecting search results."),
                Doc("d2", "cloud.google.com", "GOOG",
                    "Google updates search algorithm",
                    "Vertex AI search gets a new ranker.", 15, 10,
                    body: "Google Cloud released a new ranking model for Vertex AI Search."),
            },
            new[] { "d2" },
            "d2", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-17-meta-title-collision", "META", "d1",
            "Meta reports quarterly results",
            FixtureStratum.NearIdenticalTitleDifferentBody,
            new[]
            {
                Doc("d1", "reuters.com", "META",
                    "Meta reports quarterly results",
                    "Ad revenue rose.", 0, 0,
                    body: "Meta's advertising revenue grew while headcount fell."),
                Doc("d2", "uploadvr.com", "META",
                    "Meta reports quarterly results",
                    "Reality Labs shipped more headsets.", 20, 12,
                    body: "Meta's Reality Labs reported headset shipments and a wider loss."),
            },
            new[] { "d1" },
            "d1", originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        // ------------------------------------------------------- crawl-lag reversal
        Story(
            "attr-18-aapl-crawl-lag", "AAPL", "d1",
            "Apple announces a new data-center investment",
            FixtureStratum.CrawlLagReversed,
            new[]
            {
                Doc("d1", "reuters.com", "AAPL",
                    "Apple announces data-center investment",
                    "The company will build in Arizona.", 120, 0,
                    author: "Reuters News", wire: "Reuters"),
                Doc("d2", "finance.yahoo.com", "AAPL",
                    "Apple announces data-center investment",
                    "The company will build in Arizona.", 0, 30,
                    wire: "Reuters", canonical: U("reuters.com", "d1"),
                    body: "Apple announces data-center investment. The company will build in Arizona."),
                Doc("d3", "marketwatch.com", "AAPL",
                    "Apple to build Arizona data center",
                    "The investment is multi-year.", 10, 60,
                    canonical: U("reuters.com", "d1")),
            },
            new[] { "d1", "d2", "d3" },
            "d1", new[] { ("d1", "d2"), ("d1", "d3") },
            originGroups: new[] { new[] { "d1", "d2", "d3" } }),

        Story(
            "attr-19-msft-crawl-lag", "MSFT", "d1",
            "Microsoft signs a large renewable-energy deal",
            FixtureStratum.CrawlLagReversed,
            new[]
            {
                Doc("d1", "bloomberg.com", "MSFT",
                    "Microsoft signs renewable-energy deal",
                    "The deal covers three states.", 90, 0, author: "Bloomberg"),
                Doc("d2", "businessinsider.com", "MSFT",
                    "Microsoft signs renewable-energy deal",
                    "The deal covers three states.", 0, 20,
                    canonical: U("bloomberg.com", "d1"),
                    body: "Microsoft signs renewable-energy deal. The deal covers three states."),
            },
            new[] { "d1", "d2" },
            "d1", new[] { ("d1", "d2") },
            originGroups: new[] { new[] { "d1", "d2" } }),

        Story(
            "attr-20-tsla-crawl-lag", "TSLA", "d1",
            "Tesla opens a new factory line",
            FixtureStratum.CrawlLagReversed,
            new[]
            {
                Doc("d1", "electrek.com", "TSLA",
                    "Tesla opens new factory line",
                    "The line adds capacity.", 60, 0),
                Doc("d2", "insideevs.com", "TSLA",
                    "Tesla opens new factory line",
                    "The line adds capacity.", 0, 10,
                    canonical: U("electrek.com", "d1"),
                    body: "Tesla opens new factory line. The line adds capacity."),
                Doc("d3", "x.com", "TSLA",
                    "Tesla factory line is live",
                    "Post about the line.", 5, 12, kind: DocumentKind.Social),
            },
            new[] { "d1", "d2", "d3" },
            "d1", new[] { ("d1", "d2") }, new[] { "d3" },
            originGroups: new[] { new[] { "d1", "d2", "d3" } }),

        // ------------------------------------------------------ undated/paywalled
        Story(
            "attr-21-berkshire-undated", "BRK.B", "d1",
            "Berkshire's cash position is rising",
            FixtureStratum.UndatedPaywalled,
            new[]
            {
                Doc("d1", "wsj.com", "BRK.B",
                    "Berkshire's cash position is rising",
                    "Subscriber content.", 0, paywalled: true),
                Doc("d2", "barrons.com", "BRK.B",
                    "Berkshire cash pile grows",
                    "Subscriber content.", 30, paywalled: true),
                Doc("d3", "seekingalpha.com", "BRK.B",
                    "Berkshire cash pile grows",
                    "Subscriber content.", 40, paywalled: true),
            },
            new[] { "d1", "d2", "d3" },
            null, unknowable: true,
            unknowableReason: "no publication date, byline, canonical link or readable body",
            originGroups: new[] { new[] { "d1" }, new[] { "d2" }, new[] { "d3" } }),

        Story(
            "attr-22-visa-undated", "V", "d1",
            "Visa's cross-border volume is slowing",
            FixtureStratum.UndatedPaywalled,
            new[]
            {
                Doc("d1", "ft.com", "V",
                    "Visa cross-border volume slows",
                    "Subscriber content.", 0, paywalled: true),
                Doc("d2", "bloomberg.com", "V",
                    "Visa cross-border volume slows",
                    "Subscriber content.", 20, paywalled: true),
            },
            new[] { "d1", "d2" },
            null, unknowable: true,
            unknowableReason: "no publication date, byline, canonical link or readable body",
            originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        Story(
            "attr-23-ko-undated", "KO", "d1",
            "Coca-Cola's bottler margins are under pressure",
            FixtureStratum.UndatedPaywalled,
            new[]
            {
                Doc("d1", "wsj.com", "KO",
                    "Coca-Cola bottler margins pressured",
                    "Subscriber content.", 0, paywalled: true),
                Doc("d2", "reuters.com", "KO",
                    "Coca-Cola bottler margins pressured",
                    "Bottlers face higher costs.", 15),
            },
            new[] { "d1", "d2" },
            null, unknowable: true,
            unknowableReason: "no publication timestamp on any version and one paywalled document",
            originGroups: new[] { new[] { "d1" }, new[] { "d2" } }),

        // ------------------------------------------------------- same-day duplicate
        Story(
            "attr-24-intc-same-day", "INTC", "d1",
            "Intel beats earnings expectations",
            FixtureStratum.SameDayDuplicate,
            new[]
            {
                Doc("d0", "reuters.com", "INTC",
                    "Intel foundry history, part one",
                    "An older, unrelated feature.", -14400, -14410),
                Doc("d1", "reuters.com", "INTC",
                    "Intel beats earnings expectations",
                    "Revenue topped consensus.", 0, 0,
                    author: "Reuters News", wire: "Reuters"),
                Doc("d2", "finance.yahoo.com", "INTC",
                    "Intel beats earnings expectations",
                    "Revenue topped consensus.", 5, 0,
                    wire: "Reuters", canonical: U("reuters.com", "d1"),
                    body: "Intel beats earnings expectations. Revenue topped consensus."),
                Doc("d3", "x.com", "INTC",
                    "Intel earnings beat is huge $INTC",
                    "Post about the beat.", 8, 2, kind: DocumentKind.Social),
            },
            new[] { "d1", "d2", "d3" },
            "d1", new[] { ("d1", "d2") }, new[] { "d3" },
            originGroups: new[] { new[] { "d0" }, new[] { "d1", "d2", "d3" } }),
    };
}
