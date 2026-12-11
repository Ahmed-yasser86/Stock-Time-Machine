using System.Text;

namespace StockTimeMachine.AttributionStudy;

public static class PromptBuilder
{
    public const string Version = "attribution-v1";

    private const string Preamble =
        "You attribute ONE narrative across document versions. The targets are SEPARATE and must never be conflated:\n" +
        "- ORIGINAL_AUTHOR: the document/publisher that first produced the claim.\n" +
        "- EARLIEST_OBSERVED: the earliest document in the supplied set. Always report it, but never call it origin.\n" +
        "- REPUBLICATION: a later document derived from an earlier one (syndication/wire), reported from -> to.\n" +
        "- AMPLIFICATION: a social/aggregator post that spread the story but did not originate it.\n" +
        "- INDEPENDENT: documents with distinct origins; group them.\n" +
        "- UNKNOWABLE: the evidence needed is absent.\n" +
        "A copy can be fetched before the original (crawl lag), so the earliest row is not automatically the origin. " +
        "If dates, bylines and lineage are all missing, say unknowable and abstain. " +
        "Every referenced document must be one of the supplied ids. Return ONLY one JSON object.";

    public static string Build(
        StoryFixture story,
        IReadOnlyList<StudyDocument> documents,
        RepresentationLevel level,
        ReasoningMode mode)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Preamble);
        sb.AppendLine();
        sb.AppendLine(Representation.Render(story, documents, level));
        sb.AppendLine();
        if (mode == ReasoningMode.M0FinalVerdict)
        {
            sb.AppendLine("TASK M0: give one final verdict. No confidence, no citations, no abstain field.");
            sb.AppendLine(
                "Schema: {\"origin\":\"<id>|null\",\"earliest_observed\":\"<id>\"," +
                "\"republications\":[[\"<from>\",\"<to>\"]],\"amplifications\":[\"<id>\"]," +
                "\"independent_groups\":[[\"<id>\"]],\"unknowable\":true|false}");
        }
        else
        {
            sb.AppendLine("TASK M1: give cited hypotheses, an explicit abstain option and per-relation confidence in [0,1].");
            sb.AppendLine(
                "Schema: {\"origin\":{\"docs\":[\"<id>\"],\"confidence\":0.0,\"abstain\":true|false,\"reason\":\"<why>|null\"}," +
                "\"earliest_observed\":\"<id>\"," +
                "\"republications\":[{\"from\":\"<id>\",\"to\":\"<id>\",\"confidence\":0.0}]," +
                "\"amplifications\":[{\"doc\":\"<id>\",\"confidence\":0.0}]," +
                "\"independent_groups\":[[\"<id>\"]],\"unknowable\":true|false," +
                "\"citations\":[{\"doc\":\"<id>\",\"quote\":\"<short quote>\"}]," +
                "\"what_would_settle_it\":\"<missing evidence>|null\"}");
            sb.AppendLine("A non-abstained origin requires at least one citation.");
        }
        return sb.ToString().TrimEnd();
    }
}
