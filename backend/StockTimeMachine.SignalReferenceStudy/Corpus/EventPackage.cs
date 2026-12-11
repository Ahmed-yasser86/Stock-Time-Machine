using System.Text;
using System.Text.Json;

namespace StockTimeMachine.SignalReferenceStudy;

// The harness's own neutral paraphrase of each trigger family. It describes
// what a claim asserts without copying any production constant, predicate or
// message. Unknown ids get an honest generic line rather than a guess.
public static class SignalClaims
{
    public static string Describe(string signalId) => signalId switch
    {
        "earnings-chatter" => "Multiple pre-event financial-news threads cluster around this move.",
        "regulatory-overhang" => "A legal or regulatory narrative hangs over this move while the market regime is tense.",
        "volume-first-divergence" => "The move shows unusual volume while pre-event news is sparse.",
        "leadership-turbulence" => "Management or leadership news clusters around this move.",
        "sentiment-split" => "Scored pre-event news leans against the direction of the price move.",
        "supply-tremor" => "Supply-chain news plus a worsening market regime precede this move.",
        _ => "This study's catalog does not describe the trigger; judge only what the package states.",
    };
}

public sealed record PackageThread(
    string Title,
    string Category,
    IReadOnlyList<string> PreEventArticleIds,
    string? LatestPreEventDate);

public sealed record PackageArticle(string Title, string Source, string Date, string Provenance);

public sealed record PackageFiling(string FormType, string Date);

// Everything a reviewer is allowed to see for one unit. Only items dated on or
// before the event date are present; withheld counts make the omissions
// visible instead of silent.
public sealed record EventPackage(
    string UnitId,
    string EventId,
    string Symbol,
    DateOnly PeakDate,
    double DailyReturnPct,
    IReadOnlyList<string> Flags,
    string StatedSignalId,
    string StatedClaim,
    IReadOnlyList<PackageThread> Threads,
    IReadOnlyList<PackageArticle> Articles,
    IReadOnlyList<PackageFiling> Filings,
    IReadOnlyList<string> RegimeDays,
    int WithheldPostEvent,
    int WithheldUndated,
    IReadOnlyList<string> UnavailableLayers,
    string CompletenessNote)
{
    public string ToPromptText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("EVENT");
        sb.AppendLine($"  symbol: {Symbol}");
        sb.AppendLine($"  event date (peak): {PeakDate:yyyy-MM-dd}");
        sb.AppendLine($"  peak-day return: {DailyReturnPct.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}%");
        sb.AppendLine($"  detector descriptors under evaluation: {(Flags.Count == 0 ? "(none recorded)" : string.Join(", ", Flags))}");
        sb.AppendLine($"  stated trigger id: {StatedSignalId}");
        sb.AppendLine($"  stated claim: {StatedClaim}");
        sb.AppendLine();
        sb.AppendLine("PRE-EVENT EVIDENCE (only items dated on or before the event date are shown)");
        sb.AppendLine("  threads:");
        if (Threads.Count == 0)
            sb.AppendLine("    (none with a dated pre-event article)");
        foreach (var thread in Threads)
            sb.AppendLine($"    - [{thread.Category}] {thread.Title} | pre-event articles: {thread.PreEventArticleIds.Count} | latest pre-event date: {thread.LatestPreEventDate ?? "unknown"}");
        sb.AppendLine("  articles:");
        if (Articles.Count == 0)
            sb.AppendLine("    (none)");
        foreach (var article in Articles)
            sb.AppendLine($"    - {article.Date} | {article.Source} | {article.Title}");
        sb.AppendLine("  filings:");
        if (Filings.Count == 0)
            sb.AppendLine("    (none)");
        foreach (var filing in Filings)
            sb.AppendLine($"    - {filing.Date} | {filing.FormType}");
        sb.AppendLine("  regime days:");
        if (RegimeDays.Count == 0)
            sb.AppendLine("    (none)");
        foreach (var day in RegimeDays)
            sb.AppendLine($"    - {day}");
        sb.AppendLine($"  withheld: {WithheldPostEvent} item(s) dated after the event, {WithheldUndated} item(s) undated");
        sb.AppendLine($"  unavailable layers: {(UnavailableLayers.Count == 0 ? "(none reported)" : string.Join(", ", UnavailableLayers))}");
        sb.AppendLine($"  completeness: {CompletenessNote}");
        return sb.ToString().TrimEnd();
    }
}

public static class EventPackageBuilder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static EventPackage Build(StudyUnit unit)
    {
        if (unit is null)
            throw new ArgumentNullException(nameof(unit));

        EventCase detail;
        try
        {
            detail = JsonSerializer.Deserialize<EventCase>(unit.Event.CaseJson, Json)
                     ?? throw new CorpusFormatException($"event {unit.Event.Id}: CaseJson deserialized to null");
        }
        catch (JsonException ex)
        {
            throw new CorpusFormatException($"event {unit.Event.Id}: CaseJson is not a case snapshot: {ex.Message}");
        }

        var peak = unit.Event.PeakDate;
        var postEvent = 0;
        var undated = 0;

        var articles = new List<PackageArticle>();
        foreach (var news in detail.Evidence.News)
        {
            if (news.PublishedAt == default)
            {
                undated++;
                continue;
            }
            var date = DateOnly.FromDateTime(news.PublishedAt);
            if (date > peak)
            {
                postEvent++;
                continue;
            }
            articles.Add(new PackageArticle(news.Title, news.Source, date.ToString("yyyy-MM-dd"), "news"));
        }

        var threads = new List<PackageThread>();
        foreach (var thread in detail.PrePeakThreads)
        {
            var preEventIds = new List<string>();
            DateOnly? latest = null;
            foreach (var articleId in thread.ArticleIds)
            {
                if (!thread.ArticleDates.TryGetValue(articleId, out var date))
                {
                    undated++;
                    continue;
                }
                if (date > peak)
                {
                    postEvent++;
                    continue;
                }
                preEventIds.Add(articleId);
                if (latest is null || date > latest)
                    latest = date;
            }
            if (preEventIds.Count > 0)
            {
                threads.Add(new PackageThread(
                    thread.RepresentativeTitle,
                    string.IsNullOrWhiteSpace(thread.TopCategory) ? "UNCATEGORIZED" : thread.TopCategory,
                    preEventIds,
                    latest?.ToString("yyyy-MM-dd")));
            }
        }

        var filings = new List<PackageFiling>();
        foreach (var filing in detail.Evidence.Filings)
        {
            if (filing.FiledAt == default)
            {
                undated++;
                continue;
            }
            var date = DateOnly.FromDateTime(filing.FiledAt);
            if (date > peak)
            {
                postEvent++;
                continue;
            }
            filings.Add(new PackageFiling(filing.FormType, date.ToString("yyyy-MM-dd")));
        }

        var regimeDays = detail.RegimePath
            .Where(kv => DateOnly.TryParse(kv.Key, out var date) && date <= peak)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}: {kv.Value}")
            .ToList();

        var completeness = detail.CompletenessByArea.Count == 0
            ? "not reported"
            : string.Join("; ", detail.CompletenessByArea.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

        var flags = unit.Event.Flags.Count > 0 ? unit.Event.Flags : detail.Flags;

        return new EventPackage(
            unit.UnitId,
            unit.Event.Id,
            unit.Event.Symbol,
            peak,
            unit.Event.DailyReturnPct,
            flags,
            unit.SignalId,
            SignalClaims.Describe(unit.SignalId),
            threads,
            articles,
            filings,
            regimeDays,
            postEvent,
            undated,
            detail.Evidence.UnavailableLayers,
            completeness);
    }
}
