using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StockTimeMachine.AttributionStudy;

public enum PreAnnotationLabel
{
    Yes,
    No,
    Uncertain,
}

public sealed record EvidenceQuote(string Field, string Quote);

public sealed record PreAnnotation(
    string ItemId,
    PreAnnotationLabel Label,
    double Confidence,
    IReadOnlyList<EvidenceQuote> Evidence,
    string Rationale);

public sealed record PreAnnotationValidation(
    IReadOnlyList<PreAnnotation> Annotations,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

// Constrained schema for the optional AI triage. The model may only answer
// yes, no or uncertain, every quote must come from a supplied pre-event field,
// and a decided label needs evidence. This output is never a final label.
public static class PreAnnotationSchema
{
    public const string PromptVersion = "hybrid-preann-v1";

    public static readonly string[] AllowedFields =
    {
        "title", "publisher", "domain", "url", "published_date", "provenance_evidence",
    };

    public static string BuildPrompt(PacketItem item)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You triage ONE pre-event document for a HUMAN review queue. You are not the final labeler.");
        sb.AppendLine("Your answer is never ground truth and must never be treated as an adjudication.");
        sb.AppendLine();
        sb.AppendLine("NARRATIVE QUESTION: " + PacketQuestions.Narrative);
        sb.AppendLine("Allowed labels: yes | no | uncertain. Use uncertain when the supplied evidence cannot decide.");
        sb.AppendLine();
        sb.AppendLine("ITEM (pre-event information only):");
        sb.AppendLine($"- item_id: {item.ItemId}");
        sb.AppendLine($"- title: {item.Title}");
        sb.AppendLine($"- publisher: {item.Publisher}");
        sb.AppendLine($"- domain: {item.Domain}");
        sb.AppendLine($"- url: {item.Url}");
        sb.AppendLine($"- published_date: {item.PublishedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "undated"}");
        if (item.ProvenanceEvidenceAvailable)
            sb.AppendLine($"- provenance_evidence: {string.Join("; ", item.ProvenanceEvidence)}");
        sb.AppendLine();
        sb.AppendLine("Rules:");
        sb.AppendLine("- Every evidence quote must be copied verbatim (case-sensitive) from one of the fields above.");
        sb.AppendLine("- A yes or no answer needs at least one quote; uncertain needs a rationale.");
        sb.AppendLine("- Do not use prices, returns or anything after the event; none are supplied.");
        sb.AppendLine();
        sb.AppendLine("Return ONLY one JSON object:");
        sb.AppendLine(
            "{\"annotations\":[{\"item_id\":\"...\",\"label\":\"yes|no|uncertain\",\"confidence\":0.0," +
            "\"evidence\":[{\"field\":\"title\",\"quote\":\"...\"}],\"rationale\":\"...\"}]}");
        return sb.ToString().TrimEnd();
    }

    internal static string FieldText(PacketItem item, string field) => field switch
    {
        "title" => item.Title,
        "publisher" => item.Publisher,
        "domain" => item.Domain,
        "url" => item.Url,
        "published_date" => item.PublishedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
        "provenance_evidence" => string.Join("; ", item.ProvenanceEvidence),
        _ => "",
    };

    public static bool TryParse(
        string? json,
        IReadOnlyCollection<PacketItem> packet,
        out PreAnnotationValidation result)
    {
        var errors = new List<string>();
        var annotations = new List<PreAnnotation>();
        result = new PreAnnotationValidation(annotations, errors);
        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add("empty response");
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            errors.Add("invalid JSON: " + ex.Message);
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("annotations", out var array) ||
                array.ValueKind != JsonValueKind.Array)
            {
                errors.Add("response must be an object with an annotations array");
                return false;
            }

            var byId = packet.ToDictionary(i => i.ItemId, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var index = 0;
            foreach (var element in array.EnumerateArray())
            {
                index++;
                var id = Text(element, "item_id");
                if (id.Length == 0 || !byId.TryGetValue(id, out var item))
                {
                    errors.Add($"annotation {index}: unknown item_id '{id}'");
                    continue;
                }
                if (!seen.Add(id))
                {
                    errors.Add($"annotation {index}: duplicate item_id '{id}'");
                    continue;
                }
                if (!TryLabel(Text(element, "label"), out var label))
                {
                    errors.Add($"annotation {index} ({id}): label must be yes, no or uncertain");
                    continue;
                }
                if (!element.TryGetProperty("confidence", out var confidenceElement) ||
                    confidenceElement.ValueKind != JsonValueKind.Number ||
                    !confidenceElement.TryGetDouble(out var confidence) ||
                    confidence < 0 || confidence > 1)
                {
                    errors.Add($"annotation {index} ({id}): confidence must be a number in [0,1]");
                    continue;
                }
                var rationale = Text(element, "rationale");
                if (rationale.Length == 0)
                {
                    errors.Add($"annotation {index} ({id}): rationale is required");
                    continue;
                }

                var evidence = new List<EvidenceQuote>();
                var evidenceErrors = new List<string>();
                if (element.TryGetProperty("evidence", out var evidenceElement) &&
                    evidenceElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var quoteElement in evidenceElement.EnumerateArray())
                    {
                        var field = Text(quoteElement, "field");
                        var quote = Text(quoteElement, "quote");
                        if (!AllowedFields.Contains(field, StringComparer.Ordinal))
                        {
                            evidenceErrors.Add(
                                $"field '{field}' is not one of {string.Join("|", AllowedFields)}");
                            continue;
                        }
                        if (quote.Length == 0)
                        {
                            evidenceErrors.Add($"an evidence quote for '{field}' is empty");
                            continue;
                        }
                        var text = FieldText(item, field);
                        // Strictly verbatim: a paraphrase or a case change is not
                        // evidence, and the reviewer must be able to find it.
                        if (text.IndexOf(quote, StringComparison.Ordinal) < 0)
                        {
                            evidenceErrors.Add(
                                $"the quote is not verbatim in the packet field '{field}' (case-sensitive)");
                            continue;
                        }
                        evidence.Add(new EvidenceQuote(field, quote));
                    }
                }
                errors.AddRange(evidenceErrors.Select(e => $"annotation {index} ({id}): {e}"));
                if (label != PreAnnotationLabel.Uncertain && evidence.Count == 0)
                {
                    errors.Add($"annotation {index} ({id}): a yes/no answer needs at least one valid evidence quote");
                    continue;
                }

                annotations.Add(new PreAnnotation(id, label, confidence, evidence, rationale));
            }
        }
        return errors.Count == 0;
    }

    private static bool TryLabel(string value, out PreAnnotationLabel label)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "yes":
                label = PreAnnotationLabel.Yes;
                return true;
            case "no":
                label = PreAnnotationLabel.No;
                return true;
            case "uncertain":
                label = PreAnnotationLabel.Uncertain;
                return true;
            default:
                label = PreAnnotationLabel.Uncertain;
                return false;
        }
    }

    private static string Text(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String)
            return value.GetString() ?? "";
        return "";
    }
}

public sealed record PrioritizedItem(PacketItem Item, PreAnnotation? Annotation, int Priority);

// Orders the human queue only. Uncertain and low-confidence machine answers
// come first because they need a person most; confident machine answers come
// last because they are the ones a person is most likely to accept quickly.
public static class PreAnnotationQueue
{
    public const int UncertainPriority = 0;
    public const int LowConfidencePriority = 1;
    public const int UnannotatedPriority = 2;
    public const int HighConfidencePriority = 3;
    public const double HighConfidenceThreshold = 0.6;

    public static IReadOnlyList<PrioritizedItem> Prioritize(
        IReadOnlyList<PacketItem> items, IReadOnlyList<PreAnnotation> annotations)
    {
        var byId = annotations.ToDictionary(a => a.ItemId, StringComparer.Ordinal);
        return items
            .Select(item =>
            {
                byId.TryGetValue(item.ItemId, out var annotation);
                var priority = annotation switch
                {
                    null => UnannotatedPriority,
                    { Label: PreAnnotationLabel.Uncertain } => UncertainPriority,
                    { Confidence: < HighConfidenceThreshold } => LowConfidencePriority,
                    _ => HighConfidencePriority,
                };
                return new PrioritizedItem(item, annotation, priority);
            })
            .OrderBy(p => p.Priority)
            .ThenBy(p => p.Annotation?.Confidence ?? double.MaxValue)
            .ThenBy(p => p.Item.ItemId, StringComparer.Ordinal)
            .ToList();
    }
}

// Runs the optional model triage under an explicit call budget. Each reply is
// validated against its own item only, so a model cannot smuggle in a quote
// from another document.
public static class PreAnnotationRunner
{
    public static async Task<PreAnnotationValidation> RunAsync(
        IReadOnlyList<PacketItem> items,
        IAttributionModel model,
        CallBudget budget,
        CancellationToken ct = default)
    {
        var annotations = new List<PreAnnotation>();
        var errors = new List<string>();
        foreach (var item in items)
        {
            if (budget.Exhausted)
            {
                errors.Add(item.ItemId + ": call budget exhausted");
                break;
            }
            var reply = await model.GenerateAsync(PreAnnotationSchema.BuildPrompt(item), ct);
            if (!reply.FromCache)
                budget.Consume();
            if (!PreAnnotationSchema.TryParse(reply.Text, new[] { item }, out var parsed))
            {
                errors.Add(item.ItemId + ": " + string.Join("; ", parsed.Errors));
                continue;
            }
            annotations.AddRange(parsed.Annotations);
        }
        return new PreAnnotationValidation(annotations, errors);
    }
}
