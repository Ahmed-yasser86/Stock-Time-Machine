using System.Text;

namespace StockTimeMachine.AttributionStudy;

// Retrieval is a separate axis from representation. Q0 reproduces the current
// collection shape: one symbol partition, an 8-day window around the query and
// a per-day cap. Shared/syndicated rows owned by another symbol are invisible.
// Q1 returns the full candidate set. The oracle arm is scoped to documents that
// truly belong to the query narrative (fixture ground truth, used only here).
//
// Documented deviation: the production providers fetch a trailing window (e.g.
// 7 days back from collection time), not a window centred on a query document.
// Q0 here is [query - 8d, query + 8d] because the study attributes one story
// and later-fetched versions must not be excluded by construction. On this
// corpus documents are minutes apart, so the only affected document is the
// deliberate ten-day-old noise item, which both window shapes exclude.
public static class Retrieval
{
    public const int WindowDays = 8;
    public const int PerDayCap = 20;

    public static IReadOnlyList<StudyDocument> Select(StoryFixture story, RetrievalLevel level)
    {
        var ordered = story.Documents.OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal).ToList();
        if (level == RetrievalLevel.Q1FullCandidateSet)
            return ordered;

        var anchor = story.QueryDocument.FetchedAt;
        return ordered
            .Where(d => string.Equals(d.Symbol, story.Symbol, StringComparison.OrdinalIgnoreCase))
            .Where(d => d.FetchedAt >= anchor.AddDays(-WindowDays) && d.FetchedAt <= anchor.AddDays(WindowDays))
            .GroupBy(d => DateOnly.FromDateTime(d.FetchedAt.UtcDateTime))
            .OrderBy(g => g.Key)
            .SelectMany(g => g.Take(PerDayCap))
            .ToList();
    }

    public static IReadOnlyList<StudyDocument> Oracle(StoryFixture story)
    {
        var key = story.QueryDocument.NarrativeKey;
        return story.Documents
            .Where(d => string.Equals(d.NarrativeKey, key, StringComparison.Ordinal))
            .OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToList();
    }
}

// Which document fields a representation level exposes. Rules and renderers
// both read this, so a rule can never use a field the prompt hides.
public sealed record VisibleFields(
    bool Description,
    bool Url,
    bool Domain,
    bool Author,
    bool Canonical,
    bool WireCredit,
    bool FullTimestamp,
    bool Kind,
    bool BodyFingerprint,
    bool FetchTimestamp,
    bool Symbol,
    bool Paywall)
{
    public static VisibleFields For(RepresentationLevel level) => level switch
    {
        RepresentationLevel.R0CurrentPackage =>
            new(false, false, false, false, false, false, false, false, false, false, false, false),
        RepresentationLevel.R1DescriptionsUrlsDomains =>
            new(true, true, true, false, false, false, false, false, false, false, false, false),
        RepresentationLevel.R2AuthorCanonicalWire =>
            new(true, true, true, true, true, true, true, true, false, false, false, false),
        _ =>
            new(true, true, true, true, true, true, true, true, true, true, true, true),
    };
}

public static class Representation
{
    public static string Render(StoryFixture story, IReadOnlyList<StudyDocument> documents, RepresentationLevel level)
    {
        var fields = VisibleFields.For(level);
        var sb = new StringBuilder();
        sb.AppendLine($"QUERY CLAIM: {story.QueryNarrative}");
        sb.AppendLine($"SYMBOL UNDER INVESTIGATION: {story.Symbol}");
        sb.AppendLine($"DOCUMENTS ({documents.Count}):");
        foreach (var d in documents)
        {
            var date = fields.FullTimestamp
                ? (d.PublishedAt is null ? "undated" : d.PublishedAt.Value.ToString("yyyy-MM-dd HH:mm:ss'Z'"))
                : d.PackageDate.ToString("yyyy-MM-dd");
            var source = fields.Domain ? d.Domain : "news";
            var line = new StringBuilder($"- id={d.Id} | {date} | {source} | {d.Title}");
            if (fields.Description)
                line.Append($" | desc={d.Description}");
            if (fields.Url)
                line.Append($" | url={d.Url}");
            if (fields.Author)
                line.Append($" | author={d.Author ?? "unknown"}");
            if (fields.Canonical)
                line.Append($" | canonical={d.CanonicalUrl ?? "-"}");
            if (fields.WireCredit)
                line.Append($" | wire={d.WireCredit ?? "-"}");
            if (fields.Kind)
                line.Append($" | kind={d.Kind}");
            if (fields.Symbol)
                line.Append($" | symbol={d.Symbol}");
            if (fields.FetchTimestamp)
                line.Append($" | fetched={d.FetchedAt:yyyy-MM-dd HH:mm:ss'Z'}");
            if (fields.BodyFingerprint)
                line.Append($" | body={d.BodyFingerprint} | paywalled={d.Paywalled}");
            sb.AppendLine(line.ToString());
        }
        return sb.ToString().TrimEnd();
    }
}
