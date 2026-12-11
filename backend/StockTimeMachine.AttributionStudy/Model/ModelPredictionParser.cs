using System.Text.Json;

namespace StockTimeMachine.AttributionStudy;

// Strict schema validation. A model answer that cites an unknown document, omits
// the mandatory earliest-observed target, or claims an origin without a citation
// is rejected and sent back for repair rather than scored as a partial answer.
public static class ModelPredictionParser
{
    public static bool TryParse(
        string? text,
        ReasoningMode mode,
        StoryFixture story,
        IReadOnlyList<StudyDocument> documents,
        out AttributionPrediction? prediction,
        out string error)
    {
        prediction = null;
        error = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "empty response";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            error = "invalid JSON: " + ex.Message;
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "response must be a JSON object";
                return false;
            }

            var ids = documents.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);

            if (!root.TryGetProperty("earliest_observed", out var earliestElement))
            {
                error = "earliest_observed is required";
                return false;
            }
            string? earliest = null;
            if (earliestElement.ValueKind != JsonValueKind.Null)
            {
                earliest = earliestElement.GetString();
                if (earliest is null || !ids.Contains(earliest))
                {
                    error = $"earliest_observed '{earliest}' is not a supplied document";
                    return false;
                }
            }

            var unknowable = root.TryGetProperty("unknowable", out var unknowableElement) &&
                             unknowableElement.ValueKind == JsonValueKind.True;

            OriginClaim origin;
            var citations = new List<string>();
            string? whatWouldSettleIt = null;

            if (mode == ReasoningMode.M0FinalVerdict)
            {
                if (!TryOriginM0(root, ids, unknowable, out origin, out error))
                    return false;
            }
            else
            {
                if (!TryOriginM1(root, ids, out origin, out error))
                    return false;
                if (!TryCitations(root, ids, out citations, out error))
                    return false;
                if (root.TryGetProperty("what_would_settle_it", out var settle) && settle.ValueKind == JsonValueKind.String)
                    whatWouldSettleIt = settle.GetString();
                if (!origin.Abstained && citations.Count == 0)
                {
                    error = "a non-abstained origin requires at least one citation";
                    return false;
                }
            }

            if (!TryRepublications(root, mode, ids, out var republications, out error))
                return false;
            if (!TryAmplifications(root, mode, ids, out var amplifications, out error))
                return false;
            if (!TryGroups(root, ids, out var groups, out error))
                return false;

            prediction = new AttributionPrediction(
                story.Id, origin, earliest, republications, amplifications,
                groups, unknowable, citations, whatWouldSettleIt);
            return true;
        }
    }

    private static bool TryOriginM0(
        JsonElement root, HashSet<string> ids, bool unknowable, out OriginClaim origin, out string error)
    {
        origin = OriginClaim.Abstain("no origin returned");
        error = "";
        if (!root.TryGetProperty("origin", out var element))
        {
            error = "origin is required";
            return false;
        }
        if (element.ValueKind == JsonValueKind.Null)
        {
            origin = OriginClaim.Abstain(unknowable ? "model reported unknowable" : "model returned null origin", 1.0);
            return true;
        }
        var id = element.GetString();
        if (string.IsNullOrWhiteSpace(id))
        {
            error = "origin must be a document id or null";
            return false;
        }
        if (!ids.Contains(id))
        {
            error = $"origin cites unknown document '{id}'";
            return false;
        }
        origin = OriginClaim.Of(id, 1.0);
        return true;
    }

    private static bool TryOriginM1(JsonElement root, HashSet<string> ids, out OriginClaim origin, out string error)
    {
        origin = OriginClaim.Abstain("no origin returned");
        error = "";
        if (!root.TryGetProperty("origin", out var element) || element.ValueKind != JsonValueKind.Object)
        {
            error = "origin must be an object for M1";
            return false;
        }

        var confidence = 0.0;
        if (element.TryGetProperty("confidence", out var confidenceElement) && confidenceElement.ValueKind == JsonValueKind.Number)
            confidence = Math.Clamp(confidenceElement.GetDouble(), 0, 1);
        var abstain = element.TryGetProperty("abstain", out var abstainElement) && abstainElement.ValueKind == JsonValueKind.True;
        var reason = element.TryGetProperty("reason", out var reasonElement) && reasonElement.ValueKind == JsonValueKind.String
            ? reasonElement.GetString()
            : null;

        var claimed = new List<string>();
        if (element.TryGetProperty("docs", out var docsElement) && docsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in docsElement.EnumerateArray())
            {
                var id = item.GetString();
                if (id is null || !ids.Contains(id))
                {
                    error = $"origin cites unknown document '{id}'";
                    return false;
                }
                claimed.Add(id);
            }
        }

        if (abstain)
        {
            origin = OriginClaim.Abstain(reason ?? "model abstained", confidence);
            return true;
        }
        if (claimed.Count == 0)
        {
            error = "origin is neither abstained nor a document";
            return false;
        }
        origin = new OriginClaim(claimed, confidence, false, reason);
        return true;
    }

    private static bool TryCitations(JsonElement root, HashSet<string> ids, out List<string> citations, out string error)
    {
        citations = new List<string>();
        error = "";
        if (!root.TryGetProperty("citations", out var element) || element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind != JsonValueKind.Array)
        {
            error = "citations must be an array";
            return false;
        }
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("doc", out var docElement) ||
                docElement.ValueKind != JsonValueKind.String)
            {
                error = "each citation must be {doc, quote}";
                return false;
            }
            var id = docElement.GetString();
            if (id is null || !ids.Contains(id))
            {
                error = $"citation cites unknown document '{id}'";
                return false;
            }
            if (!item.TryGetProperty("quote", out var quoteElement) ||
                quoteElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(quoteElement.GetString()))
            {
                error = $"citation for '{id}' has no quote";
                return false;
            }
            citations.Add(id);
        }
        return true;
    }

    private static bool TryRepublications(
        JsonElement root, ReasoningMode mode, HashSet<string> ids,
        out List<RepublicationClaim> claims, out string error)
    {
        claims = new List<RepublicationClaim>();
        error = "";
        if (!root.TryGetProperty("republications", out var element) || element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind != JsonValueKind.Array)
        {
            error = "republications must be an array";
            return false;
        }
        foreach (var item in element.EnumerateArray())
        {
            if (mode == ReasoningMode.M0FinalVerdict)
            {
                if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 2)
                {
                    error = "M0 republication must be [from, to]";
                    return false;
                }
                var from = item[0].GetString();
                var to = item[1].GetString();
                if (from is null || to is null || !ids.Contains(from) || !ids.Contains(to))
                {
                    error = "republication references an unknown document";
                    return false;
                }
                claims.Add(new RepublicationClaim(from, to, 1.0));
            }
            else
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("from", out var fromElement) ||
                    !item.TryGetProperty("to", out var toElement))
                {
                    error = "M1 republication must be {from, to, confidence}";
                    return false;
                }
                var from = fromElement.GetString();
                var to = toElement.GetString();
                if (from is null || to is null || !ids.Contains(from) || !ids.Contains(to))
                {
                    error = "republication references an unknown document";
                    return false;
                }
                claims.Add(new RepublicationClaim(from, to, Confidence(item)));
            }
        }
        return true;
    }

    private static bool TryAmplifications(
        JsonElement root, ReasoningMode mode, HashSet<string> ids,
        out List<AmplificationClaim> claims, out string error)
    {
        claims = new List<AmplificationClaim>();
        error = "";
        if (!root.TryGetProperty("amplifications", out var element) || element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind != JsonValueKind.Array)
        {
            error = "amplifications must be an array";
            return false;
        }
        foreach (var item in element.EnumerateArray())
        {
            string? id;
            var confidence = 1.0;
            if (mode == ReasoningMode.M0FinalVerdict)
            {
                id = item.GetString();
            }
            else
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("doc", out var docElement))
                {
                    error = "M1 amplification must be {doc, confidence}";
                    return false;
                }
                id = docElement.GetString();
                confidence = Confidence(item);
            }
            if (id is null || !ids.Contains(id))
            {
                error = "amplification references an unknown document";
                return false;
            }
            claims.Add(new AmplificationClaim(id, confidence));
        }
        return true;
    }

    private static bool TryGroups(
        JsonElement root, HashSet<string> ids,
        out List<IReadOnlyList<string>> groups, out string error)
    {
        groups = new List<IReadOnlyList<string>>();
        error = "";
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetProperty("independent_groups", out var element) && element.ValueKind == JsonValueKind.Array)
        {
            foreach (var group in element.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Array)
                {
                    error = "each independent group must be an array";
                    return false;
                }
                var members = new List<string>();
                foreach (var item in group.EnumerateArray())
                {
                    var id = item.GetString();
                    if (id is null || !ids.Contains(id))
                    {
                        error = $"independent group references an unknown document '{id}'";
                        return false;
                    }
                    if (!assigned.Add(id))
                    {
                        error = $"document '{id}' appears in more than one independent group";
                        return false;
                    }
                    members.Add(id);
                }
                if (members.Count > 0)
                    groups.Add(members);
            }
        }
        // Every supplied document is part of the partition; unlisted ones are
        // singletons. This keeps pairwise independence well defined.
        foreach (var id in ids.OrderBy(i => i, StringComparer.Ordinal))
        {
            if (!assigned.Contains(id))
                groups.Add(new[] { id });
        }
        return true;
    }

    private static double Confidence(JsonElement item) =>
        item.TryGetProperty("confidence", out var element) && element.ValueKind == JsonValueKind.Number
            ? Math.Clamp(element.GetDouble(), 0, 1)
            : 0.5;
}
