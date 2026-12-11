namespace StockTimeMachine.AttributionStudy;

// Deterministic baseline. It is a proxy for what a representation *supports*,
// not a model of a model: each rule may only read fields the representation
// exposes (VisibleFields), and the direction of a republication is decided from
// whatever timestamp or lineage evidence that level makes available. At R0/R1 a
// crawl-lag reversal therefore produces a wrong origin by construction; at R2
// the publisher timestamp and canonical link can correct it.
public sealed class RuleAttributor
{
    private static readonly string[] SocialDomains =
    {
        "x.com", "twitter.com", "reddit.com", "linkedin.com", "facebook.com",
        "news.google.com", "threads.net", "bsky.app",
    };

    public AttributionPrediction Attribute(
        StoryFixture story, IReadOnlyList<StudyDocument> documents, RepresentationLevel level)
    {
        var fields = VisibleFields.For(level);
        var docs = documents
            .OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToList();
        var earliestObserved = docs.Count == 0 ? null : docs[0].Id;

        if (docs.Count == 0)
        {
            return new AttributionPrediction(
                story.Id, OriginClaim.Abstain("no documents retrieved"), null,
                Array.Empty<RepublicationClaim>(), Array.Empty<AmplificationClaim>(),
                Array.Empty<IReadOnlyList<string>>(), false, Array.Empty<string>(), null);
        }

        var index = docs.Select((d, i) => (d.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var uf = new UnionFind(docs.Count);

        // Identity: same canonical URL (R1+) or same normalized title (R0).
        for (var i = 0; i < docs.Count; i++)
        {
            for (var j = i + 1; j < docs.Count; j++)
            {
                if (SameIdentity(docs[i], docs[j], fields))
                    uf.Union(i, j);
            }
        }

        // Relatedness (republication evidence), independent of identity.
        var related = new List<(int From, int To, double Confidence)>();
        for (var i = 0; i < docs.Count; i++)
        {
            for (var j = i + 1; j < docs.Count; j++)
            {
                if (uf.Find(i) == uf.Find(j))
                    continue;
                var evidence = RelationEvidence(docs[i], docs[j], fields);
                if (evidence is null)
                    continue;
                var (from, to, confidence) = Direction(docs[i], docs[j], fields, evidence.Value);
                related.Add((from, to, confidence));
                uf.Union(i, j);
            }
        }

        var components = Enumerable.Range(0, docs.Count)
            .GroupBy(uf.Find)
            .Select(g => g.Select(i => docs[i]).OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal).ToList())
            .OrderBy(g => g.Min(d => d.FetchedAt))
            .ToList();

        var query = docs.FirstOrDefault(d => string.Equals(d.Id, story.QueryDocumentId, StringComparison.Ordinal));
        var queryComponent = query is not null
            ? components.First(c => c.Any(d => d.Id == query.Id))
            : components.OrderByDescending(c => c.Max(d => QueryOverlap(d, story))).First();

        var (origin, basis) = ChooseOrigin(queryComponent, fields);

        var amplifications = docs
            .Where(d => IsAmplification(d, fields))
            .Select(d => new AmplificationClaim(d.Id, fields.Kind ? 0.95 : 0.6))
            .ToList();

        var citations = new List<string>();
        if (origin.DocumentIds.Count > 0)
            citations.Add(origin.DocumentIds[0]);
        if (basis.ReferencedDocumentId is not null && !citations.Contains(basis.ReferencedDocumentId))
            citations.Add(basis.ReferencedDocumentId);

        return new AttributionPrediction(
            story.Id,
            origin,
            earliestObserved,
            related.Select(r => new RepublicationClaim(docs[r.From].Id, docs[r.To].Id, r.Confidence)).ToList(),
            amplifications,
            components.Select(c => (IReadOnlyList<string>)c.Select(d => d.Id).ToList()).ToList(),
            origin.Abstained,
            citations,
            origin.Abstained ? origin.Reason : null);
    }

    private static bool SameIdentity(StudyDocument a, StudyDocument b, VisibleFields fields)
    {
        if (fields.Url)
            return string.Equals(a.CanonicalIdentity, b.CanonicalIdentity, StringComparison.Ordinal);
        return string.Equals(NormalizedTitle(a.Title), NormalizedTitle(b.Title), StringComparison.Ordinal);
    }

    private static (double Score, string Kind)? RelationEvidence(StudyDocument a, StudyDocument b, VisibleFields fields)
    {
        var sameTitle = string.Equals(NormalizedTitle(a.Title), NormalizedTitle(b.Title), StringComparison.Ordinal);

        if (fields.BodyFingerprint)
        {
            if (string.Equals(a.BodyFingerprint, b.BodyFingerprint, StringComparison.Ordinal) && a.BodyFingerprint != "empty")
                return (0.95, "body");
            if (CanonicalTargets(a, b))
                return (0.9, "canonical");
            if (sameTitle && string.Equals(a.WireCredit, b.WireCredit, StringComparison.Ordinal) && a.WireCredit is not null)
                return (0.8, "wire");
            return null;
        }

        if (fields.Canonical)
        {
            if (CanonicalTargets(a, b))
                return (0.9, "canonical");
            if (sameTitle && string.Equals(a.WireCredit, b.WireCredit, StringComparison.Ordinal) && a.WireCredit is not null)
                return (0.8, "wire");
            if (sameTitle && string.Equals(ContentFingerprint.Normalize(a.Description), ContentFingerprint.Normalize(b.Description), StringComparison.Ordinal))
                return (0.6, "title+description");
            return null;
        }

        if (fields.Description)
        {
            if (!string.Equals(a.Domain, b.Domain, StringComparison.OrdinalIgnoreCase) && sameTitle)
                return (0.6, "title");
            if (!string.Equals(a.Domain, b.Domain, StringComparison.OrdinalIgnoreCase) && Jaccard(a.Description, b.Description) >= 0.6)
                return (0.5, "description");
            return null;
        }

        return sameTitle ? (0.5, "title-only") : null;
    }

    private static bool CanonicalTargets(StudyDocument a, StudyDocument b)
    {
        if (a.CanonicalUrl is not null && string.Equals(UrlIdentity.Canonicalize(a.CanonicalUrl), b.CanonicalIdentity, StringComparison.Ordinal))
            return true;
        return b.CanonicalUrl is not null && string.Equals(UrlIdentity.Canonicalize(b.CanonicalUrl), a.CanonicalIdentity, StringComparison.Ordinal);
    }

    // Returns positions relative to the pair (a, b): 0 means a, 1 means b.
    private static (int From, int To, double Confidence) Direction(
        StudyDocument a, StudyDocument b, VisibleFields fields, (double Score, string Kind) evidence)
    {
        if (evidence.Kind == "canonical")
        {
            // The document that carries the canonical link is the copy.
            if (a.CanonicalUrl is not null && string.Equals(UrlIdentity.Canonicalize(a.CanonicalUrl), b.CanonicalIdentity, StringComparison.Ordinal))
                return (1, 0, evidence.Score);
            return (0, 1, evidence.Score);
        }

        if (fields.FullTimestamp && a.PublishedAt is not null && b.PublishedAt is not null && a.PublishedAt != b.PublishedAt)
            return a.PublishedAt < b.PublishedAt ? (0, 1, evidence.Score) : (1, 0, evidence.Score);

        return a.FetchedAt <= b.FetchedAt ? (0, 1, evidence.Score) : (1, 0, evidence.Score);
    }

    private readonly record struct OriginBasis(string Kind, string? ReferencedDocumentId);

    private static (OriginClaim Claim, OriginBasis Basis) ChooseOrigin(
        IReadOnlyList<StudyDocument> component, VisibleFields fields)
    {
        var hasAnyMetadata = component.Any(d =>
            d.PublishedAt is not null ||
            (fields.Author && d.Author is not null) ||
            (fields.Canonical && d.CanonicalUrl is not null) ||
            (fields.WireCredit && d.WireCredit is not null));

        if (!hasAnyMetadata)
            return (OriginClaim.Abstain("no publication date, byline, canonical link or readable body"), new OriginBasis("none", null));

        if (fields.WireCredit)
        {
            var wire = component.Where(d => d.WireCredit is not null).Select(d => d.WireCredit!).Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (wire is not null)
            {
                var authored = component
                    .Where(d => d.Author is not null && d.Author.Contains(wire, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => d.PublishedAt ?? d.FetchedAt)
                    .FirstOrDefault();
                if (authored is not null)
                    return (OriginClaim.Of(authored.Id, 0.9), new OriginBasis("wire-author", authored.Id));
            }
        }

        if (fields.Canonical)
        {
            var copy = component
                .Where(d => d.CanonicalUrl is not null)
                .OrderBy(d => d.PublishedAt ?? d.FetchedAt)
                .FirstOrDefault();
            if (copy is not null)
            {
                var target = component.FirstOrDefault(d =>
                    string.Equals(d.CanonicalIdentity, UrlIdentity.Canonicalize(copy.CanonicalUrl!), StringComparison.Ordinal));
                if (target is not null)
                    return (OriginClaim.Of(target.Id, 0.85), new OriginBasis("canonical", target.Id));
            }
        }

        if (fields.FullTimestamp && component.Any(d => d.PublishedAt is not null))
        {
            var earliestPublished = component
                .Where(d => d.PublishedAt is not null)
                .OrderBy(d => d.PublishedAt).ThenBy(d => d.FetchedAt)
                .First();
            return (OriginClaim.Of(earliestPublished.Id, 0.7), new OriginBasis("published", earliestPublished.Id));
        }

        var earliestFetched = component.OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal).First();
        return (OriginClaim.Of(earliestFetched.Id, 0.45), new OriginBasis("fetched", earliestFetched.Id));
    }

    private static bool IsAmplification(StudyDocument d, VisibleFields fields)
    {
        if (fields.Kind)
            return d.Kind != DocumentKind.News;
        if (fields.Domain)
            return SocialDomains.Contains(d.Domain, StringComparer.OrdinalIgnoreCase);
        return false;
    }

    private static double QueryOverlap(StudyDocument d, StoryFixture story) =>
        Jaccard(d.Title + " " + d.Description, story.QueryNarrative);

    private static string NormalizedTitle(string title) =>
        ContentFingerprint.Normalize(title);

    private static double Jaccard(string a, string b)
    {
        var sa = Tokens(a);
        var sb = Tokens(b);
        if (sa.Count == 0 && sb.Count == 0)
            return 1;
        var union = new HashSet<string>(sa, StringComparer.Ordinal);
        union.UnionWith(sb);
        var intersection = sa.Count(t => sb.Contains(t));
        return union.Count == 0 ? 0 : intersection / (double)union.Count;
    }

    private static HashSet<string> Tokens(string text) =>
        ContentFingerprint.Normalize(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 2)
            .ToHashSet(StringComparer.Ordinal);

    private sealed class UnionFind
    {
        private readonly int[] _parent;

        public UnionFind(int n)
        {
            _parent = Enumerable.Range(0, n).ToArray();
        }

        public int Find(int x)
        {
            while (_parent[x] != x)
            {
                _parent[x] = _parent[_parent[x]];
                x = _parent[x];
            }
            return x;
        }

        public void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
                _parent[rb] = ra;
        }
    }
}
