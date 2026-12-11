using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StockTimeMachine.AttributionStudy;

public enum PacketItemKind
{
    Thread,
    Article,
}

public static class PacketQuestions
{
    public const string Narrative = "Is this article/thread about this company's narrative?";
    public const string NarrativeOptions = "yes|no|unclear";
    public const string Provenance =
        "Is this document a republication of another item in this packet? If yes, name the related item id(s).";
    public const string UnclearHandling =
        "unclear is analyzed as missing (excluded from the denominator), never as a category";
}

// A single pre-event review unit. There is deliberately no field for a price,
// a return or the reaction series: hindsight cannot be exported by accident.
public sealed record PacketItem(
    string ItemId,
    string CaseId,
    string Symbol,
    string ClusterId,
    int ClusterSize,
    PacketItemKind Kind,
    string Title,
    string Publisher,
    string Domain,
    string Url,
    DateOnly? PublishedDate,
    bool OriginCandidate,
    string OriginCandidateReason,
    bool ProvenanceEvidenceAvailable,
    string[] ProvenanceEvidence);

public sealed record ReviewPacket(string Seed, int Target, IReadOnlyList<PacketItem> Items)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record Envelope(string? Seed, int Target, PacketItem[]? Items);

    public string ToJson()
    {
        var envelope = new
        {
            seed = Seed,
            target = Target,
            narrativeQuestion = PacketQuestions.Narrative,
            narrativeOptions = PacketQuestions.NarrativeOptions.Split('|'),
            unclearHandling = PacketQuestions.UnclearHandling,
            provenanceQuestion = PacketQuestions.Provenance,
            items = Items,
        };
        return JsonSerializer.Serialize(envelope, JsonOptions);
    }

    public static ReviewPacket ParseJson(string json)
    {
        var envelope = JsonSerializer.Deserialize<Envelope>(json, JsonOptions)
                       ?? throw new FormatException("review packet JSON is empty");
        return new ReviewPacket(
            envelope.Seed ?? "",
            envelope.Target,
            envelope.Items ?? Array.Empty<PacketItem>());
    }

    public string ToCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine(
            "item_id,case_id,symbol,cluster_id,cluster_size,kind,title,publisher,domain,url," +
            "published_date,origin_candidate,origin_candidate_reason,narrative_question," +
            "narrative_options,provenance_question,provenance_evidence");
        foreach (var item in Items)
        {
            sb.AppendLine(string.Join(",",
                Csv(item.ItemId),
                Csv(item.CaseId),
                Csv(item.Symbol),
                Csv(item.ClusterId),
                item.ClusterSize.ToString(CultureInfo.InvariantCulture),
                Csv(item.Kind.ToString().ToLowerInvariant()),
                Csv(item.Title),
                Csv(item.Publisher),
                Csv(item.Domain),
                Csv(item.Url),
                Csv(item.PublishedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""),
                item.OriginCandidate ? "true" : "false",
                Csv(item.OriginCandidateReason),
                Csv(PacketQuestions.Narrative),
                Csv(PacketQuestions.NarrativeOptions),
                Csv(item.ProvenanceEvidenceAvailable ? PacketQuestions.Provenance : ""),
                Csv(string.Join("; ", item.ProvenanceEvidence))));
        }
        return sb.ToString();
    }

    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Hybrid attribution review packet");
        sb.AppendLine();
        sb.AppendLine($"Seed `{Seed}`; requested {Target} item(s); exported {Items.Count}.");
        sb.AppendLine();
        sb.AppendLine($"Answer for every item: **{PacketQuestions.Narrative}**");
        sb.AppendLine();
        sb.AppendLine($"Options: `yes`, `no`, `unclear`. {PacketQuestions.UnclearHandling}.");
        sb.AppendLine();
        sb.AppendLine($"Only answer provenance when it is shown: **{PacketQuestions.Provenance}**");
        sb.AppendLine();
        sb.AppendLine("Everything below is pre-event information. No price, return or post-event series is included.");
        sb.AppendLine();
        foreach (var group in Items
                     .GroupBy(i => (i.Symbol, i.CaseId))
                     .OrderBy(g => g.Key.Symbol, StringComparer.Ordinal)
                     .ThenBy(g => g.Key.CaseId, StringComparer.Ordinal))
        {
            sb.AppendLine($"## {group.Key.Symbol} - case {group.Key.CaseId}");
            sb.AppendLine();
            sb.AppendLine("| item | cluster (size) | kind | published | publisher / domain | title | url | origin candidate | provenance |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (var item in group.OrderBy(i => i.ItemId, StringComparer.Ordinal))
            {
                sb.AppendLine(
                    $"| {Md(item.ItemId)} | {Md(item.ClusterId)} ({item.ClusterSize}) | " +
                    $"{item.Kind.ToString().ToLowerInvariant()} | " +
                    $"{item.PublishedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "undated"} | " +
                    $"{Md(Join(item.Publisher, item.Domain))} | {Md(item.Title)} | {Md(item.Url)} | " +
                    $"{(item.OriginCandidate ? "yes - " + Md(item.OriginCandidateReason) : "no")} | " +
                    $"{(item.ProvenanceEvidenceAvailable ? Md(string.Join("; ", item.ProvenanceEvidence)) : "-")} |");
            }
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private static string Join(params string[] values) =>
        string.Join(" / ", values.Where(v => v.Length > 0));

    private static string Md(string value) =>
        value.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

    private static string Csv(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}

// Turns persisted registry rows into the pre-event candidate universe and then
// the seeded review packet. Only CaseJson fields that precede the event are
// read; the reaction list, daily return and score are never touched.
public static class ReviewPacketExporter
{
    public static ReviewPacket Build(
        IReadOnlyList<RegistryCase> cases, int target, string seed, CaseIndex index)
    {
        var population = BuildPopulation(cases, index);
        var plan = SamplingPlan.Build(population, target);
        var selected = HybridSampler.Select(population, plan, seed);
        return new ReviewPacket(seed, target, selected);
    }

    public static IReadOnlyList<PacketItem> BuildPopulation(
        IReadOnlyList<RegistryCase> cases, CaseIndex index)
    {
        var items = new List<PacketItem>();
        foreach (var registryCase in cases.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            var detail = registryCase.TryReadDetail();
            if (detail is null)
                continue;
            items.AddRange(CaseItems(index.CaseId(registryCase.Id), registryCase, detail));
        }
        return items;
    }

    private static List<PacketItem> CaseItems(string caseId, RegistryCase registryCase, HypeCaseDetail detail)
    {
        var symbol = string.IsNullOrWhiteSpace(registryCase.Symbol) ? detail.CompanySymbol : registryCase.Symbol;
        var peak = detail.PeakDate == default ? registryCase.PeakDate : detail.PeakDate;
        var items = new List<PacketItem>();

        var threads = detail.PrePeakThreads ?? new List<HypeCaseThread>();
        for (var t = 0; t < threads.Count; t++)
        {
            var thread = threads[t];
            if (thread is null)
                continue;
            var clusterId = $"{caseId}#thread-{t}";
            var articleDates = thread.ArticleDates ?? new Dictionary<string, DateOnly>();
            var dates = articleDates
                .Values
                .Where(d => peak == default || d <= peak)
                .OrderBy(d => d)
                .ToList();
            // Size counts only members that are not positively post-event, so it
            // matches the pre-event/same-day material the packet actually shows.
            // Undated members are kept: absence of a date is not evidence of a
            // post-event date (same rule as the production projection).
            var members = thread.ArticleIds.Count > 0 ? thread.ArticleIds : articleDates.Keys.ToList();
            var includedMembers = members.Count(id =>
                !articleDates.TryGetValue(id, out var date) || peak == default || date <= peak);
            items.Add(new PacketItem(
                ItemId: clusterId,
                CaseId: caseId,
                Symbol: symbol,
                ClusterId: clusterId,
                ClusterSize: Math.Max(1, includedMembers),
                Kind: PacketItemKind.Thread,
                Title: thread.RepresentativeTitle ?? "",
                Publisher: "",
                Domain: "",
                Url: "",
                PublishedDate: dates.Count == 0 ? null : dates[0],
                OriginCandidate: false,
                OriginCandidateReason: "",
                ProvenanceEvidenceAvailable: false,
                ProvenanceEvidence: Array.Empty<string>()));
        }

        var news = detail.Evidence?.News ?? new List<HypeCaseNewsItem>();
        var evidenceCluster = $"{caseId}#evidence";
        // Filter first, then size. A dated post-event row would be hindsight and
        // is excluded. Same-day rows are kept because the frozen case keeps only
        // day granularity, and that ambiguity is exactly what the reviewer has
        // to judge.
        var included = new List<(int Index, HypeCaseNewsItem Article, DateOnly? Published)>();
        for (var n = 0; n < news.Count; n++)
        {
            var article = news[n];
            if (article is null)
                continue;
            var published = article.PublishedAt == default
                ? (DateOnly?)null
                : DateOnly.FromDateTime(article.PublishedAt);
            if (published is not null && peak != default && published > peak)
                continue;
            included.Add((n, article, published));
        }
        var evidenceCount = included.Count;
        foreach (var (n, article, published) in included)
        {
            items.Add(new PacketItem(
                ItemId: $"{evidenceCluster}-{n}",
                CaseId: caseId,
                Symbol: symbol,
                ClusterId: evidenceCluster,
                ClusterSize: Math.Max(1, evidenceCount),
                Kind: PacketItemKind.Article,
                Title: article.Title ?? "",
                Publisher: article.Source ?? "",
                Domain: Domain(article.Url),
                Url: article.Url ?? "",
                PublishedDate: published,
                OriginCandidate: false,
                OriginCandidateReason: "",
                ProvenanceEvidenceAvailable: false,
                ProvenanceEvidence: Array.Empty<string>()));
        }

        MarkOriginCandidates(items);
        MarkProvenanceEvidence(items);
        return items;
    }

    private static void MarkOriginCandidates(List<PacketItem> items)
    {
        var dated = items.Where(i => i.PublishedDate is not null).ToList();
        var earliest = dated.Count == 0 ? (DateOnly?)null : dated.Min(i => i.PublishedDate!.Value);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var (candidate, reason) = item.PublishedDate switch
            {
                null when earliest is null => (true, "undated: no dated item can rule it out"),
                null => (true, "undated: cannot be ordered against the earliest dated item"),
                var date when earliest is not null && date == earliest => (true, "earliest known date in the case"),
                _ => (false, "a dated item is earlier"),
            };
            items[i] = item with { OriginCandidate = candidate, OriginCandidateReason = reason };
        }
    }

    // Provenance is only asked where pre-event evidence exists: a shared
    // canonical URL, the same title on different domains, or a dated ordering
    // inside one cluster. Absent evidence means no provenance question.
    private static void MarkProvenanceEvidence(List<PacketItem> items)
    {
        var byUrl = items
            .Where(i => i.Url.Length > 0)
            .GroupBy(i => UrlIdentity.Canonicalize(i.Url), StringComparer.Ordinal)
            .Where(g => g.Select(i => i.ItemId).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => g.Select(i => i.ItemId).ToList())
            .ToList();
        var byTitle = items
            .Where(i => i.Title.Trim().Length > 0 && i.Domain.Length > 0)
            .GroupBy(i => ContentFingerprint.Normalize(i.Title), StringComparer.Ordinal)
            .Where(g => g.Select(i => i.Domain).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(g => g.Select(i => i.ItemId).ToList())
            .ToList();

        var ordered = items.OrderBy(i => i.ItemId, StringComparer.Ordinal).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var item = ordered[i];
            var evidence = new List<string>();
            foreach (var group in byUrl.Where(g => g.Contains(item.ItemId, StringComparer.Ordinal)))
                evidence.AddRange(group
                    .Where(id => !string.Equals(id, item.ItemId, StringComparison.Ordinal))
                    .Select(id => "shared_canonical_url:" + id));
            foreach (var group in byTitle.Where(g => g.Contains(item.ItemId, StringComparer.Ordinal)))
                evidence.AddRange(group
                    .Where(id => !string.Equals(id, item.ItemId, StringComparison.Ordinal))
                    .Select(id => "same_title_different_domain:" + id));
            if (item.PublishedDate is not null)
            {
                evidence.AddRange(items
                    .Where(other =>
                        string.Equals(other.ClusterId, item.ClusterId, StringComparison.Ordinal) &&
                        other.PublishedDate is not null &&
                        other.PublishedDate < item.PublishedDate)
                    .Select(other => "cluster_date_order:" + other.ItemId));
            }

            var distinct = evidence.Distinct(StringComparer.Ordinal).OrderBy(e => e, StringComparer.Ordinal).ToArray();
            // Keep the original position but the enriched record.
            var index = items.FindIndex(x => string.Equals(x.ItemId, item.ItemId, StringComparison.Ordinal));
            items[index] = item with
            {
                ProvenanceEvidence = distinct,
                ProvenanceEvidenceAvailable = distinct.Length > 0,
            };
        }
    }

    private static string Domain(string url)
    {
        var host = UrlIdentity.Host(url);
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }
}
