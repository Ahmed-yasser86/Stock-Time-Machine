using System.Text.Json;

namespace StockTimeMachine.SignalReferenceStudy;

public enum Verdict
{
    Supported,
    PartiallySupported,
    Unsupported,
    InsufficientEvidence,
}

public static class Verdicts
{
    public const string Supported = "supported";
    public const string PartiallySupported = "partially-supported";
    public const string Unsupported = "unsupported";
    public const string InsufficientEvidence = "insufficient-evidence";

    public static IReadOnlyList<string> WireValues { get; } = new[]
    {
        Supported, PartiallySupported, Unsupported, InsufficientEvidence,
    };

    public static string ToWire(Verdict verdict) => verdict switch
    {
        Verdict.Supported => Supported,
        Verdict.PartiallySupported => PartiallySupported,
        Verdict.Unsupported => Unsupported,
        Verdict.InsufficientEvidence => InsufficientEvidence,
        _ => throw new ArgumentOutOfRangeException(nameof(verdict)),
    };

    public static bool TryParse(string? value, out Verdict verdict)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case Supported: verdict = Verdict.Supported; return true;
            case PartiallySupported: verdict = Verdict.PartiallySupported; return true;
            case Unsupported: verdict = Verdict.Unsupported; return true;
            case InsufficientEvidence: verdict = Verdict.InsufficientEvidence; return true;
            default: verdict = default; return false;
        }
    }
}

public sealed record ReviewerLens(string Id, string Instruction);

// The study owns this rubric. It is intentionally independent of the product's
// prompts and signal predicates: it asks an outside reviewer whether a dated
// event and a stated claim are actually evidenced before the event date.
public static class Rubric
{
    public const string Version = "rubric-v2";

    public const string Text =
        """
        ROLE
        You are one independent evidence reviewer in a historical market-event study.
        You judge ONE event using ONLY the event package below. You never see the
        detector's internal output beyond the package's "stated claim" line.

        WHAT THE PACKAGE CONTAINS
        - The event date (peak), the peak-day return and recorded move descriptors.
        - Pre-event threads, articles and filings, each dated.
        - Regime days before the event.
        - Counts of withheld (post-event or undated) items; their content is never shown.
        The package does NOT contain a volume series, a price chart or post-event
        outcomes. That is a study-wide limit shared by every event: do not mark an
        event insufficient merely because those series are absent. Judge criterion
        (a) from the dated peak-day return and descriptors you were given.

        CRITERIA (assess each independently)
        (a) REAL DATED EVENT
            yes     = a specific trading date with a material move is stated (a large
                      absolute peak-day return, and/or spike/plunge/high-volume
                      descriptors are recorded).
            partial = dated, but the move looks minor or the descriptors are thin.
            no      = no dated event, or the date/return is missing or implausible.
            unknown = the package gives no way to tell.
        (b) PRE-EVENT EVIDENCE SUFFICIENT AND TEMPORALLY VALID
            yes     = enough dated pre-event items to check the claim, all dated on
                      or before the event date.
            partial = some usable dated items, but coverage is thin or a date is
                      missing.
            no      = the items you would need are dated after the event, or there
                      are no usable pre-event items at all.
            unknown = dates cannot be read.
            Never use an item dated after the event. A missing date is unusable for
            temporal support.
        (c) TRIGGER SUPPORTED
            yes     = the quoted pre-event evidence clearly supports the stated claim
                      at the strength it asserts.
            partial = it supports part of the claim, or only weakly.
            no      = the evidence contradicts the claim, or does not support it
                      where usable evidence exists.
            unknown = there is no usable evidence to check it.

        DECISION PROCEDURE (apply in order; the overall verdict MUST follow it)
        1. (a) = no                                        -> unsupported
        2. (b) = no and there is no dated evidence          -> insufficient-evidence
        3. (b) = no because relied-on items are post-event  -> insufficient-evidence
        4. (c) = no                                        -> unsupported
        5. (c) = unknown, or (b) = unknown                  -> insufficient-evidence
        6. (c) = yes and (b) = yes and (a) = yes            -> supported
        7. (c) = yes and (b) = partial                      -> partially-supported
        8. (c) = partial                                   -> partially-supported
        9. otherwise                                       -> insufficient-evidence

        INSUFFICIENT-EVIDENCE IS NARROW
        Use it only when the package cannot support a judgement: no usable dated
        evidence, unusable dates, or an unreadable event. Do NOT use it for "I am
        unsure" or "the claim is weak". If dated evidence exists and the claim
        fails, that is unsupported; if it partly holds, partially-supported.

        VERDICT SCALE
        supported | partially-supported | unsupported | insufficient-evidence,
        exactly as produced by the decision procedure.

        RULES
        - Quote evidence verbatim; each quote carries its source and date.
        - Never use knowledge from after the event date or from outside the package.
        - The lens below tells you what to inspect first; it never changes the
          scale or the decision procedure.
        - One JSON object only, matching the schema. No prose outside it.
        """;

    public const string ReviewSchema =
        """
        {
          "verdict": "supported | partially-supported | unsupported | insufficient-evidence",
          "criteria": {
            "real_dated_event":  { "met": "yes | partial | no | unknown", "note": "short reason" },
            "temporal_validity": { "met": "yes | partial | no | unknown", "note": "short reason" },
            "trigger_supported": { "met": "yes | partial | no | unknown", "note": "short reason" }
          },
          "evidence_quotes": [
            { "source": "article title or thread label", "date": "YYYY-MM-DD", "quote": "verbatim text" }
          ],
          "confidence": 0.0,
          "uncertainty": "one note naming what would change your mind"
        }
        """;

    public const string AdjudicationSchema =
        """
        {
          "resolution": "resolved | unresolved",
          "final_verdict": "supported | partially-supported | unsupported | insufficient-evidence (required only when resolved)",
          "rationale": "why the verdict stands, or why the evidence cannot settle it"
        }
        """;

    public static IReadOnlyList<ReviewerLens> Lenses { get; } = new[]
    {
        new ReviewerLens(
            "evidence-auditor",
            "Lens: evidence auditor. Inspect dates and verbatim quotes first; the lens never changes the scale or the decision procedure."),
        new ReviewerLens(
            "trigger-skeptic",
            "Lens: trigger skeptic. Inspect whether the claim overreaches the evidence first; the lens never changes the scale or the decision procedure."),
        new ReviewerLens(
            "event-validator",
            "Lens: event validator. Inspect whether the dated price/volume event is real and material first; the lens never changes the scale or the decision procedure."),
    };
}

public sealed record CriterionAssessment(string Met, string Note);

public sealed record EvidenceQuote(string Source, string? Date, string Quote);

public sealed record ReviewResponse(
    Verdict Verdict,
    CriterionAssessment RealDatedEvent,
    CriterionAssessment TemporalValidity,
    CriterionAssessment TriggerSupported,
    IReadOnlyList<EvidenceQuote> EvidenceQuotes,
    double Confidence,
    string Uncertainty);

public sealed record AdjudicationResponse(bool Resolved, Verdict? FinalVerdict, string Rationale);

public static class ReviewResponseParser
{
    private static readonly string[] AllowedMet = { "yes", "partial", "no", "unknown" };

    public static bool TryParse(string? text, out ReviewResponse? response, out string error)
    {
        response = null;
        if (!JsonText.TryExtractObject(text, out var document, out error))
            return false;
        using (document)
        {
            var root = document.RootElement;
            if (!root.TryGetProperty("verdict", out var verdictElement) ||
                !Verdicts.TryParse(verdictElement.GetString(), out var verdict))
            {
                error = "verdict is missing or not one of: " + string.Join(", ", Verdicts.WireValues);
                return false;
            }
            if (!root.TryGetProperty("criteria", out var criteria) || criteria.ValueKind != JsonValueKind.Object)
            {
                error = "criteria object is missing";
                return false;
            }
            if (!TryCriterion(criteria, "real_dated_event", out var realEvent, out error) ||
                !TryCriterion(criteria, "temporal_validity", out var temporal, out error) ||
                !TryCriterion(criteria, "trigger_supported", out var trigger, out error))
                return false;

            var quotes = new List<EvidenceQuote>();
            if (root.TryGetProperty("evidence_quotes", out var quoteArray) && quoteArray.ValueKind != JsonValueKind.Null)
            {
                if (quoteArray.ValueKind != JsonValueKind.Array)
                {
                    error = "evidence_quotes must be an array";
                    return false;
                }
                foreach (var element in quoteArray.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object ||
                        !element.TryGetProperty("quote", out var quote) ||
                        string.IsNullOrWhiteSpace(quote.GetString()))
                    {
                        error = "every evidence quote needs non-empty quote text";
                        return false;
                    }
                    quotes.Add(new EvidenceQuote(
                        element.TryGetProperty("source", out var source) ? source.GetString() ?? "" : "",
                        element.TryGetProperty("date", out var date) && date.ValueKind == JsonValueKind.String ? date.GetString() : null,
                        quote.GetString()!));
                }
            }

            if (!root.TryGetProperty("confidence", out var confidenceElement) ||
                confidenceElement.ValueKind != JsonValueKind.Number ||
                !confidenceElement.TryGetDouble(out var confidence) ||
                !double.IsFinite(confidence))
            {
                error = "confidence must be a finite number";
                return false;
            }
            confidence = Math.Clamp(confidence, 0, 1);

            if (!root.TryGetProperty("uncertainty", out var uncertaintyElement) ||
                uncertaintyElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(uncertaintyElement.GetString()))
            {
                error = "uncertainty note is required";
                return false;
            }

            response = new ReviewResponse(
                verdict, realEvent, temporal, trigger, quotes, confidence, uncertaintyElement.GetString()!.Trim());
            return true;
        }
    }

    private static bool TryCriterion(
        JsonElement criteria, string name, out CriterionAssessment assessment, out string error)
    {
        assessment = new CriterionAssessment("", "");
        if (!criteria.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Object)
        {
            error = $"criteria.{name} is missing";
            return false;
        }
        var met = element.TryGetProperty("met", out var metElement) ? metElement.GetString()?.Trim().ToLowerInvariant() : null;
        if (met is null || !AllowedMet.Contains(met, StringComparer.Ordinal))
        {
            error = $"criteria.{name}.met must be one of: " + string.Join(", ", AllowedMet);
            return false;
        }
        var note = element.TryGetProperty("note", out var noteElement) ? noteElement.GetString() ?? "" : "";
        assessment = new CriterionAssessment(met, note);
        error = "";
        return true;
    }
}

public static class AdjudicationResponseParser
{
    public static bool TryParse(string? text, out AdjudicationResponse? response, out string error)
    {
        response = null;
        if (!JsonText.TryExtractObject(text, out var document, out error))
            return false;
        using (document)
        {
            var root = document.RootElement;
            var resolution = root.TryGetProperty("resolution", out var resolutionElement)
                ? resolutionElement.GetString()?.Trim().ToLowerInvariant()
                : null;
            var rationale = root.TryGetProperty("rationale", out var rationaleElement)
                ? rationaleElement.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(rationale))
            {
                error = "rationale is required";
                return false;
            }
            if (resolution == "unresolved")
            {
                response = new AdjudicationResponse(false, null, rationale);
                return true;
            }
            if (resolution != "resolved")
            {
                error = "resolution must be resolved or unresolved";
                return false;
            }
            if (!root.TryGetProperty("final_verdict", out var finalElement) ||
                !Verdicts.TryParse(finalElement.GetString(), out var verdict))
            {
                error = "resolved adjudication requires a valid final_verdict";
                return false;
            }
            response = new AdjudicationResponse(true, verdict, rationale);
            return true;
        }
    }
}

internal static class JsonText
{
    public static bool TryExtractObject(string? text, out JsonDocument document, out string error)
    {
        document = null!;
        error = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "empty response";
            return false;
        }
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var newline = trimmed.IndexOf('\n');
            if (newline >= 0)
                trimmed = trimmed[(newline + 1)..];
            if (trimmed.EndsWith("```", StringComparison.Ordinal))
                trimmed = trimmed[..^3];
            trimmed = trimmed.Trim();
        }
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            error = "response contains no JSON object";
            return false;
        }
        var json = trimmed[start..(end + 1)];
        try
        {
            document = JsonDocument.Parse(json);
            return true;
        }
        catch (JsonException ex)
        {
            error = "invalid JSON: " + ex.Message;
            return false;
        }
    }
}
