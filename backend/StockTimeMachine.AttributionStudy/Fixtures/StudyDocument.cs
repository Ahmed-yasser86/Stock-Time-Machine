using System.Security.Cryptography;
using System.Text;

namespace StockTimeMachine.AttributionStudy;

// One document version. NarrativeKey is fixture ground truth used only to build
// the oracle retrieval arm; no representation renderer may print it.
public sealed record StudyDocument(
    string Id,
    string Title,
    string Description,
    string Url,
    string Domain,
    string? Author,
    string? CanonicalUrl,
    string? WireCredit,
    DateTimeOffset? PublishedAt,
    DateTimeOffset FetchedAt,
    string Symbol,
    DocumentKind Kind,
    string BodyText,
    bool Paywalled,
    string NarrativeKey)
{
    public string CanonicalIdentity => UrlIdentity.Canonicalize(Url);

    public string BodyFingerprint => ContentFingerprint.Of(BodyText);

    // The day-level date the current package would print.
    public DateOnly PackageDate => DateOnly.FromDateTime((PublishedAt ?? FetchedAt).UtcDateTime);
}

public static class UrlIdentity
{
    private static readonly string[] TrackingParameters =
    {
        "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content",
        "fbclid", "gclid", "mc_cid", "mc_eid", "ref", "ref_src", "s", "t",
    };

    // Lowercase host, strip www, default port, trailing slash, fragment and
    // tracking parameters. This is identity, not origin: it says two rows are
    // the same URL, not who published first.
    public static string Canonicalize(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return url.Trim().ToLowerInvariant();

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];

        var port = uri.IsDefaultPort ? "" : ":" + uri.Port;
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0)
            path = "/";

        var kept = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair =>
            {
                var key = pair.Split('=', 2)[0];
                return !TrackingParameters.Contains(key, StringComparer.OrdinalIgnoreCase);
            })
            .ToArray();
        var query = kept.Length == 0 ? "" : "?" + string.Join("&", kept);

        return $"{uri.Scheme.ToLowerInvariant()}://{host}{port}{path}{query}";
    }

    public static string Host(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : "";
}

public static class ContentFingerprint
{
    // Normalized body hash: lowercase, whitespace collapsed. Two documents with
    // the same fingerprint carry the same body text, which is evidence of
    // republication but not proof of direction.
    public static string Of(string? body)
    {
        var normalized = Normalize(body);
        if (normalized.Length == 0)
            return "empty";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12].ToLowerInvariant();
    }

    public static string Normalize(string? body) =>
        string.Join(' ', (body ?? "").ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
