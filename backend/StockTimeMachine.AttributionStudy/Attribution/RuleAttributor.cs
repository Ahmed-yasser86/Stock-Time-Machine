namespace StockTimeMachine.AttributionStudy;

public sealed record RuleOptions(bool ReverseIdTieBreak = false);

// Deterministic baseline. It is a proxy for what a representation *supports*,
// not a model of a model: every rule reads only fields the representation
// exposes (VisibleFields). In particular, sub-day fetch time is hidden below R3,
// so ordering falls back to the printed day-level date and then a deterministic
// document-id tie-break -- never to FetchedAt. EARLIEST_OBSERVED is the one
// exception: it is the target defined by fetch order, reported separately and
// never used as origin evidence.
public sealed class RuleAttributor
{
    private static readonly string[] SocialDomains =
    {
        "x.com", "twitter.com", "reddit.com", "linkedin.com", "facebook.com",
        "news.google.com", "threads.net", "bsky.app",
    };

    private readonly RuleOptions _options;

    public RuleAttributor(RuleOptions? options = null) => _options = options ?? new RuleOptions();

    public AttributionPrediction Attribute(
        StoryFixture story, IReadOnlyList<StudyDocument> documents, RepresentationLevel level)
    {
        var fields = VisibleFields.For(level);
        var order = Comparer<StudyDocument>.Create((a, b) => CompareOrderEvidence(a, b, fields));

        // Bookkeeping target, by definition fetch order. Never consulted below.
        var earliestObserved = documents
            .OrderBy(d => d.FetchedAt).ThenBy(d => d.Id, StringComparer.Ordinal)
            .FirstOrDefault()?.Id;

        var docs = documents.OrderBy(d => d, order).ToList();

        if (docs.Count == 0)
        {
            return new AttributionPrediction(
                story.Id, OriginClaim.Abstain("no documents retrieved"), null,
                Array.Empty<RepublicationClaim>(), Array.Empty<AmplificationClaim>(),
                Array.Empty<IReadOnlyList<string>>(), false, Array.Empty<string>(), null);
        }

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
            .Select(g => g.Select(i => docs[i]).OrderBy(d => d, order).ToList())
            .OrderBy(g => g[0], order)
            .ToList();

        var query = docs.FirstOrDefault(d => string.Equals(d.Id, story.QueryDocumentId, StringComparison.Ordinal));
        var queryComponent = query is not null
            ? components.First(c => c.Any(d => d.Id == query.Id))
            : components.OrderByDescending(c => c.Max(d => QueryOverlap(d, story))).First();

        var (origin, basis) = ChooseOrigin(queryComponent, fields, order);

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
    private (int From, int To, double Confidence) Direction(
        StudyDocument a, StudyDocument b, VisibleFields fields, (double Score, string Kind) evidence)
    {
        if (evidence.Kind == "canonical")
        {
            // The document that carries the canonical link is the copy.
            if (a.CanonicalUrl is not null && string.Equals(UrlIdentity.Canonicalize(a.CanonicalUrl), b.CanonicalIdentity, StringComparison.Ordinal))
                return (1, 0, evidence.Score);
            return (0, 1, evidence.Score);
        }

        return CompareOrderEvidence(a, b, fields) <= 0
            ? (0, 1, evidence.Score)
            : (1, 0, evidence.Score);
    }

    private readonly record struct OriginBasis(string Kind, string? ReferencedDocumentId);

    private (OriginClaim Claim, OriginBasis Basis) ChooseOrigin(
        IReadOnlyList<StudyDocument> component,
        VisibleFields fields,
        IComparer<StudyDocument> order)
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
                    .OrderBy(d => d, order)
                    .FirstOrDefault();
                if (authored is not null)
                    return (OriginClaim.Of(authored.Id, 0.9), new OriginBasis("wire-author", authored.Id));
            }
        }

        if (fields.Canonical)
        {
            var copy = component
                .Where(d => d.CanonicalUrl is not null)
                .OrderBy(d => d, order)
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
                .OrderBy(d => d.PublishedAt).ThenBy(d => d.Id, StringComparer.Ordinal)
                .First();
            return (OriginClaim.Of(earliestPublished.Id, 0.7), new OriginBasis("published", earliestPublished.Id));
        }

        // No lineage evidence: the best available is the earliest *visible*
        // version. At R0/R1 that is a day-level date plus an arbitrary id
        // tie-break, so the confidence is deliberately low.
        var earliestVisible = component.OrderBy(d => d, order).First();
        var confidence = fields.FullTimestamp ? 0.7 : 0.45;
        return (OriginClaim.Of(earliestVisible.Id, confidence), new OriginBasis("visible-order", earliestVisible.Id));
    }

    // Ordering evidence actually exposed at this representation level.
    private int CompareOrderEvidence(StudyDocument a, StudyDocument b, VisibleFields fields)
    {
        if (fields.FullTimestamp)
        {
            if (a.PublishedAt is not null && b.PublishedAt is not null)
                return CompareInstants(a.PublishedAt.Value, b.PublishedAt.Value, a.Id, b.Id);
            if (fields.FetchTimestamp)
                return CompareInstants(a.FetchedAt, b.FetchedAt, a.Id, b.Id);
            // R2 with an undated document: it has no visible date at all.
            return CompareIds(a.Id, b.Id);
        }

        // R0/R1: only the printed day-level date is visible.
        var byDay = a.PackageDate.CompareTo(b.PackageDate);
        return byDay != 0 ? byDay : CompareIds(a.Id, b.Id);
    }

    private int CompareInstants(DateTimeOffset a, DateTimeOffset b, string aId, string bId)
    {
        var byTime = a.CompareTo(b);
        return byTime != 0 ? byTime : CompareIds(aId, bId);
    }

    // The id tie-break is an arbitrary but deterministic convention; the
    // reverse-id option exists only for a sensitivity analysis.
    private int CompareIds(string a, string b)
    {
        var byId = string.CompareOrdinal(a, b);
        return _options.ReverseIdTieBreak ? -byId : byId;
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
