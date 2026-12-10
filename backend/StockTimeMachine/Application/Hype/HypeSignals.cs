namespace StockTimeMachine;

// Deterministic signal evaluator: HypeCaseDetail → fired signals with
// evidence refs. Pure and versioned (catalog hs-v1). Hard-field triggers
// only — categories, flags, label terms, regime path, sentiment direction.
// Completeness-gated per signal: a trigger whose required inputs are Missing
// does not fire (absence of data must never read as a pattern).
public static class HypeSignals
{
    // Bump whenever the firing rules below change: persisted index rows carry
    // this version and a mismatch triggers the store's backfill.
    public const int Version = 1;

    public static IReadOnlyList<HypeSignalMatch> Evaluate(HypeCaseDetail detail)
    {
        if (detail is null)
            throw new ArgumentNullException(nameof(detail));
        var matches = new List<HypeSignalMatch>();
        // Thread-based triggers vote only with temporally qualified threads
        // (reason: a span-straddling thread whose dated articles are ALL
        // post-peak must not vote as pre-peak evidence).
        var qualified = HypeCaseProjection.QualifiedThreads(detail);
        var financial = ThreadsInCategory(qualified, "FINANCIAL");
        if (financial.Count >= 2)
            matches.Add(new HypeSignalMatch
            {
                SignalId = "earnings-chatter",
                Name = "Earnings-chatter clustering",
                TriggerEvidence = financial
                    .Select(t => Ev(t, $"FINANCIAL thread: {t.RepresentativeTitle} ({BasisLabel(t)})"))
                    .ToList(),
                TriggerThreadIds = financial.SelectMany(t => t.ArticleIds).Distinct().ToList(),
            });

        var legal = qualified
            .Where(t => t.TopCategory == "LEGAL" || t.TopCategory == "REGULATORY")
            .ToList();
        var tenseDays = detail.RegimePath
            .Where(kv => kv.Value == MarketRegimes.Tense)
            .Select(kv => kv.Key)
            .OrderBy(d => d)
            .ToList();
        // Corroboration (narrative boundary): only multi-article threads vote.
        // A lone single-article thread is a mention, not a condition, and the
        // usual second features cannot rescue it here — every firing case has
        // tense days by construction, so a tense-day clause would admit every
        // singleton it was meant to exclude. Non-voting threads stay visible
        // in drill-down; they simply cast no trigger vote and contribute no
        // resemblance ids.
        var voting = legal
            .Where(t => t.ArticleIds.Count > 1)
            .ToList();
        if (voting.Count > 0 && tenseDays.Count >= 3)
            matches.Add(new HypeSignalMatch
            {
                SignalId = "regulatory-overhang",
                Name = "Regulatory overhang",
                TriggerEvidence = voting
                    .Select(t => Ev(t, $"{t.TopCategory} thread: {t.RepresentativeTitle} ({BasisLabel(t)})"))
                    .Concat(new[] { new TriggerEvidenceItem
                    {
                        Text = $"tense regime on {tenseDays.Count} pre-peak days ({tenseDays.First()}→{tenseDays.Last()})",
                    } })
                    .ToList(),
                TriggerThreadIds = voting.SelectMany(t => t.ArticleIds).Distinct().ToList(),
            });

        // Requires real evidence data: a missing evidence layer must not read
        // as "thin narrative".
        if (AreaOk(detail, "evidence") && HasFlag(detail, MoveFlags.HighVolume) &&
            (HasFlag(detail, MoveFlags.Spike) || HasFlag(detail, MoveFlags.Plunge)) &&
            detail.Evidence.NewsCount <= 2)
            matches.Add(new HypeSignalMatch
            {
                SignalId = "volume-first-divergence",
                Name = "Volume-first divergence",
                TriggerEvidence = new List<TriggerEvidenceItem>
                {
                    new() { Text = $"peak flags: {string.Join(", ", detail.Flags)}" },
                    new() { Text = $"only {detail.Evidence.NewsCount} pre-peak news item(s) in move evidence" },
                },
            });

        var management = ThreadsInCategory(qualified, "MANAGEMENT");
        // Corroboration (Issue 2): one lone single-article thread is a
        // mention, not turbulence — it needs a second feature to fire.
        if (management.Count >= 2 ||
            (management.Count == 1 && HasSecondFeature(detail, tenseDays)))
            matches.Add(new HypeSignalMatch
            {
                SignalId = "leadership-turbulence",
                Name = "Leadership turbulence",
                TriggerEvidence = management
                    .Select(t => Ev(t, $"MANAGEMENT thread: {t.RepresentativeTitle} ({BasisLabel(t)})"))
                    .ToList(),
                TriggerThreadIds = management.SelectMany(t => t.ArticleIds).Distinct().ToList(),
            });

        if (detail.SentimentDirection == SentimentDivergence.Disagree)
            matches.Add(new HypeSignalMatch
            {
                SignalId = "sentiment-split",
                Name = "Sentiment split",
                TriggerEvidence = new List<TriggerEvidenceItem>
                {
                    new() { Text = "scored pre-peak news leans against the price move (contrarian divergence)" },
                },
            });

        var supply = ThreadsInCategory(qualified, "SUPPLY_CHAIN");
        // Same corroboration bar as leadership (Issue 2): the regime shift
        // alone does not promote a single lone thread.
        if ((supply.Count >= 2 ||
            (supply.Count == 1 && HasSecondFeature(detail, tenseDays))) &&
            HasWarmingToTenseShift(detail))
            matches.Add(new HypeSignalMatch
            {
                SignalId = "supply-tremor",
                Name = "Supply-chain tremor",
                TriggerEvidence = supply
                    .Select(t => Ev(t, $"SUPPLY_CHAIN thread: {t.RepresentativeTitle} ({BasisLabel(t)})"))
                    .Concat(new[] { new TriggerEvidenceItem
                    {
                        Text = "regime path shifts warming→tense inside the pre-peak window",
                    } })
                    .ToList(),
                TriggerThreadIds = supply.SelectMany(t => t.ArticleIds).Distinct().ToList(),
            });

        return matches;
    }

    private static List<HypeCaseThread> ThreadsInCategory(
        IReadOnlyList<HypeCaseThread> threads, string category) =>
        threads
            .Where(t => string.Equals(t.TopCategory, category, StringComparison.Ordinal))
            .ToList();

    private static bool HasFlag(HypeCaseDetail detail, string flag) =>
        detail.Flags.Any(f => string.Equals(f, flag, StringComparison.OrdinalIgnoreCase));

    // Second supporting feature for single-thread triggers (Issue 2): a
    // tense regime day, contrarian sentiment, or a high-volume flag.
    private static bool HasSecondFeature(HypeCaseDetail detail, IReadOnlyList<string> tenseDays) =>
        tenseDays.Count > 0 ||
        detail.SentimentDirection == SentimentDivergence.Disagree ||
        HasFlag(detail, MoveFlags.HighVolume);

    // Category provenance tag for trigger evidence (Issue 2): the stored
    // basis, or an explicit untraced label on legacy rows — never blank.
    private static string BasisLabel(HypeCaseThread t) =>
        string.IsNullOrWhiteSpace(t.CategoryBasis)
            ? "basis untraced in frozen case"
            : t.CategoryBasis;

    // Thread-backed evidence item (Issue 7): display line plus the thread
    // metadata users need to weight it (size, relevance, category, basis).
    private static TriggerEvidenceItem Ev(HypeCaseThread t, string text) => new()
    {
        Text = text,
        ThreadSize = t.ArticleIds.Count,
        RelevanceRate = t.RelevanceRate,
        Category = t.TopCategory ?? "",
        CategoryBasis = t.CategoryBasis ?? "",
        CategoryRationale = t.CategoryRationale ?? "",
    };

    private static bool AreaOk(HypeCaseDetail detail, string area) =>
        detail.CompletenessByArea.TryGetValue(area, out var status) &&
        status != HypeCompleteness.Missing;

    private static bool HasWarmingToTenseShift(HypeCaseDetail detail)
    {
        var ordered = detail.RegimePath
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToList();
        var warmingIdx = ordered.FindIndex(v => v == MarketRegimes.Warming);
        return warmingIdx >= 0 && ordered.Skip(warmingIdx + 1).Any(v => v == MarketRegimes.Tense);
    }
}
