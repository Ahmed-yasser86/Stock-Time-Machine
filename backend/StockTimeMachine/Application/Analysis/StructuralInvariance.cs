using System.Globalization;
using System.Text;

namespace StockTimeMachine;

// Summary of a bootstrap clustering-stability distribution (ARI against the
// full-data clustering, restricted to each subsample).
public sealed record StabilityResult(int Samples, double Mean, double P5, double P95, double Min, double Max);

// Split/merge invariance of a company-level similarity: splitting one cluster
// into halves and recombining by size, and merging a near-duplicate.
public sealed record SplitMergeResult(
    double BaselineSimilarity,
    double SplitSimilarity,
    double MergedSimilarity,
    double SplitDelta,
    double MergeDelta,
    bool WithinTolerance);

// One threshold of the clustering sweep: how many threads survive and where the
// target company pair ranks among all company pairs. TargetSimilarity is the
// bidirectional best match; Shared/Specific decompose it additively.
public sealed record SensitivityPoint(
    double Threshold,
    int Threads,
    double TargetSimilarity,
    int TargetRank,
    double TargetShared = double.NaN,
    double TargetSpecific = double.NaN);

public sealed record SensitivityResult(IReadOnlyList<SensitivityPoint> Points, int ThreadRange, int RankChanges);

// One representation level under the same threshold: unit count, thread count,
// target similarity and its company-pair rank. Shared/Specific are additive.
public sealed record RepresentationPoint(
    string Representation,
    int Units,
    int Threads,
    double TargetSimilarity,
    int TargetRank,
    double TargetShared = double.NaN,
    double TargetSpecific = double.NaN);

// Near-duplicate impact. Two independent unique-set rules are reported side
// by side: near-duplicate greedy removal (cosine threshold) and exact-identity
// removal (byte-equal vectors). They agree when duplicates are exact copies and
// diverge when near-duplicates are removed only by the cosine rule. Mass is the
// total within-cluster pair count; MassInflation is raw mass minus the
// exact-identity unique-set mass.
public sealed record DuplicateImpactResult(
    int Articles,
    int NearDuplicateUnique,
    int ExactUnique,
    int DuplicatesRemoved,
    int ThreadsRaw,
    int ThreadsNearDedup,
    int ThreadsExactUnique,
    double RawMass,
    double NearDedupMass,
    double ExactUniqueMass,
    double MassInflation,
    double TargetSimilarityRaw,
    double TargetSimilarityNearDedup,
    double TargetSimilarityExactUnique);

// Silhouette-style cross-company separation against a label-permutation null.
public sealed record SeparationResult(
    int Units,
    int Groups,
    double MeanSilhouette,
    double NullMean,
    double NullP95,
    double PValue);

public sealed record StructuralReport(
    StabilityResult Stability,
    SplitMergeResult SplitMerge,
    SensitivityResult ThresholdSensitivity,
    IReadOnlyList<RepresentationPoint> Representations,
    DuplicateImpactResult Duplicates,
    SeparationResult Separation);

// Structural invariance battery for the thread/company similarity pipeline.
// Read-only diagnostic: it never changes a production threshold, clustering
// rule or API. Every routine is a pure function of its inputs and an explicit
// seed, so a report replays exactly. Statistics are deterministic; no model or
// LLM is involved, so there is no AI-substitution step to assess.
public static class StructuralInvariance
{
    public const ulong DefaultSeed = 20261211;
    public const double DefaultThreshold = EmbeddingClustering.SimilarityThreshold;
    // A pair at or above this cosine is treated as the same article content.
    public const double DuplicateCosine = 0.9995;
    public const int DefaultStabilitySamples = 50;
    public const int DefaultSeparationPermutations = 200;

    // Adjusted Rand index between two labelings of the same units. 1 is exact
    // agreement, 0 is chance, negative is worse than chance.
    public static double AdjustedRandIndex(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        int n = a.Count;
        if (n != b.Count) return 0;
        if (n < 2) return 1;

        var cells = new Dictionary<(int, int), int>();
        var rows = new Dictionary<int, int>();
        var cols = new Dictionary<int, int>();
        for (int i = 0; i < n; i++)
        {
            var key = (a[i], b[i]);
            cells[key] = cells.GetValueOrDefault(key) + 1;
            rows[a[i]] = rows.GetValueOrDefault(a[i]) + 1;
            cols[b[i]] = cols.GetValueOrDefault(b[i]) + 1;
        }

        static double Comb2(int x) => x < 2 ? 0 : (double)x * (x - 1) / 2;
        var index = cells.Values.Sum(Comb2);
        var rowSum = rows.Values.Sum(Comb2);
        var colSum = cols.Values.Sum(Comb2);
        var total = Comb2(n);
        var expected = total == 0 ? 0 : rowSum * colSum / total;
        var maxIndex = 0.5 * (rowSum + colSum);
        var denominator = maxIndex - expected;
        return denominator == 0 ? 1 : (index - expected) / denominator;
    }

    // Average-linkage agglomerative clustering at an arbitrary threshold,
    // mirroring EmbeddingClustering: unit-normalize, greedy best pair strictly
    // above the threshold, Lance-Williams update. Returns one label per vector.
    public static int[] ClusterLabels(IReadOnlyList<float[]> vectors, double threshold)
    {
        int n = vectors.Count;
        var labels = new int[n];
        if (n == 0) return labels;

        var unit = new double[n][];
        for (int i = 0; i < n; i++)
        {
            var v = vectors[i];
            double sum = 0;
            for (int k = 0; k < v.Length; k++) sum += (double)v[k] * v[k];
            var norm = Math.Sqrt(sum);
            var u = new double[v.Length];
            if (norm > 0)
                for (int k = 0; k < v.Length; k++) u[k] = v[k] / norm;
            unit[i] = u;
        }

        var sim = new double[n, n];
        for (int x = 0; x < n; x++)
            for (int y = x + 1; y < n; y++)
                sim[x, y] = sim[y, x] = Dot(unit[x], unit[y]);

        var members = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToList();
        var size = Enumerable.Repeat(1, n).ToArray();
        var alive = Enumerable.Repeat(true, n).ToArray();

        while (true)
        {
            double best = threshold;
            int bestA = -1, bestB = -1;
            for (int x = 0; x < n; x++)
            {
                if (!alive[x]) continue;
                for (int y = x + 1; y < n; y++)
                {
                    if (!alive[y]) continue;
                    if (sim[x, y] > best)
                    {
                        best = sim[x, y];
                        bestA = x;
                        bestB = y;
                    }
                }
            }
            if (bestA < 0) break;

            var total = size[bestA] + size[bestB];
            for (int k = 0; k < n; k++)
            {
                if (!alive[k] || k == bestA || k == bestB) continue;
                var merged = (size[bestA] * sim[bestA, k] + size[bestB] * sim[bestB, k]) / total;
                sim[bestA, k] = sim[k, bestA] = merged;
            }
            members[bestA].AddRange(members[bestB]);
            size[bestA] = total;
            alive[bestB] = false;
        }

        int next = 0;
        for (int i = 0; i < n; i++)
            if (alive[i])
            {
                foreach (var member in members[i]) labels[member] = next;
                next++;
            }
        return labels;
    }

    // Greedy near-duplicate removal: keep a vector only if its cosine to every
    // already-kept vector is below the duplicate threshold. Order-preserving,
    // so the result is deterministic.
    public static int[] GreedyDedup(IReadOnlyList<float[]> vectors, double duplicateThreshold)
    {
        var kept = new List<int>();
        for (int i = 0; i < vectors.Count; i++)
        {
            var duplicate = false;
            foreach (var k in kept)
                if (AnalysisMath.Cosine(vectors[i], vectors[k]) >= duplicateThreshold)
                {
                    duplicate = true;
                    break;
                }
            if (!duplicate) kept.Add(i);
        }
        return kept.ToArray();
    }

    // Exact-identity removal: keep a vector only if no already-kept vector is
    // byte-for-byte equal. Deliberately a different rule from GreedyDedup, which
    // uses a cosine threshold, so the two unique sets can be compared.
    public static int[] ExactDedup(IReadOnlyList<float[]> vectors)
    {
        var kept = new List<int>();
        for (int i = 0; i < vectors.Count; i++)
        {
            var duplicate = false;
            foreach (var k in kept)
                if (vectors[i].AsSpan().SequenceEqual(vectors[k]))
                {
                    duplicate = true;
                    break;
                }
            if (!duplicate) kept.Add(i);
        }
        return kept.ToArray();
    }

    // Bootstrap/subsample stability: recluster each subsample and compare with
    // the full clustering restricted to the same units by ARI. maxSampleSize
    // keeps the O(n^3) greedy clustering bounded on a large corpus.
    public static StabilityResult BootstrapStability(
        IReadOnlyList<float[]> vectors,
        int samples = DefaultStabilitySamples,
        double fraction = 0.8,
        double threshold = DefaultThreshold,
        ulong seed = DefaultSeed,
        int maxSampleSize = 200)
    {
        int n = vectors.Count;
        if (n < 3 || samples <= 0)
            return new StabilityResult(0, 1, 1, 1, 1, 1);

        var full = ClusterLabels(vectors, threshold);
        var rng = new SeededRandom(seed);
        int target = (int)Math.Round(fraction * n);
        int size = Math.Clamp(Math.Min(target, maxSampleSize), 3, n);
        var aris = new List<double>(samples);
        for (int s = 0; s < samples; s++)
        {
            var order = Enumerable.Range(0, n).ToList();
            rng.Shuffle(order);
            var pick = order.Take(size).OrderBy(i => i).ToList();
            var subVectors = pick.Select(i => vectors[i]).ToList();
            var subLabels = ClusterLabels(subVectors, threshold);
            var fullRestricted = pick.Select(i => full[i]).ToList();
            aris.Add(AdjustedRandIndex(fullRestricted, subLabels));
        }

        return new StabilityResult(
            samples,
            AnalysisMath.Mean(aris),
            AnalysisMath.Quantile(aris, 0.05),
            AnalysisMath.Quantile(aris, 0.95),
            aris.Min(),
            aris.Max());
    }

    // Split one cluster into two halves, recombine the half pools by size and
    // compare the company-level similarity with the unsplit pool; then merge a
    // near-duplicate and compare again. A size-weighted recombination is
    // exactly invariant; the duplicate merge is invariant only within the
    // stated tolerance.
    public static SplitMergeResult SplitMergeInvariance(
        IReadOnlyList<float[]> cluster,
        IReadOnlyList<float[]> other,
        double mergeTolerance = 0.01)
    {
        var baseline = AnalysisMath.Cosine(Pool(cluster), Pool(other));
        if (cluster.Count == 0)
            return new SplitMergeResult(baseline, baseline, baseline, 0, 0, true);

        var even = cluster.Where((_, i) => i % 2 == 0).ToList();
        var odd = cluster.Where((_, i) => i % 2 == 1).ToList();
        var evenPool = Pool(even);
        var oddPool = Pool(odd);
        var recombined = new double[evenPool.Length];
        var total = even.Count + odd.Count;
        for (int i = 0; i < recombined.Length; i++)
            recombined[i] = (even.Count * evenPool[i] + odd.Count * oddPool[i]) / total;
        var splitSimilarity = AnalysisMath.Cosine(recombined, Pool(other));

        var mergedVectors = cluster.Concat(new[] { cluster[0] }).ToList();
        var mergedSimilarity = AnalysisMath.Cosine(Pool(mergedVectors), Pool(other));

        var splitDelta = Math.Abs(splitSimilarity - baseline);
        var mergeDelta = Math.Abs(mergedSimilarity - baseline);
        return new SplitMergeResult(
            baseline, splitSimilarity, mergedSimilarity, splitDelta, mergeDelta,
            splitDelta <= 1e-9 && mergeDelta <= mergeTolerance);
    }

    // Sweep the clustering threshold and report thread count plus the target
    // company pair's similarity rank. A company is its weighted set of thread
    // pools compared by bidirectional best match, so the rank can move when
    // threads change while a single dominant thread cannot carry the score.
    public static SensitivityResult ThresholdSweep(
        IReadOnlyList<(string Company, float[] Vector)> articles,
        IReadOnlyList<double> thresholds,
        string companyA,
        string companyB)
    {
        var points = new List<SensitivityPoint>();
        foreach (var threshold in thresholds)
        {
            var labels = ClusterLabels(articles.Select(a => a.Vector).ToList(), threshold);
            var threads = labels.Distinct().Count();
            var narratives = NarrativeSets(articles.Select(a => (a.Company, a.Vector)), labels);
            var (target, shared, specific, rank) = TargetRank(narratives, companyA, companyB);
            points.Add(new SensitivityPoint(threshold, threads, target, rank, shared, specific));
        }

        var threadRange = points.Count == 0 ? 0 : points.Max(p => p.Threads) - points.Min(p => p.Threads);
        var rankChanges = points.Count == 0 ? 0 : points.Select(p => p.TargetRank).Distinct().Count() - 1;
        return new SensitivityResult(points, threadRange, rankChanges);
    }

    // Compare representation levels at one threshold: raw articles, thread
    // pools and company halves. Each level keeps its own unit set; the target
    // pair's similarity rank is reported within that level.
    public static IReadOnlyList<RepresentationPoint> RepresentationSweep(
        IReadOnlyList<(string Representation, IReadOnlyList<(string Company, float[] Vector)> Units)> representations,
        double threshold,
        string companyA,
        string companyB)
    {
        var points = new List<RepresentationPoint>();
        foreach (var (representation, units) in representations)
        {
            if (units.Count == 0) continue;
            var labels = ClusterLabels(units.Select(u => u.Vector).ToList(), threshold);
            var threads = labels.Distinct().Count();
            var narratives = NarrativeSets(units, labels);
            var (target, shared, specific, rank) = TargetRank(narratives, companyA, companyB);
            points.Add(new RepresentationPoint(
                representation, units.Count, threads, target, rank, shared, specific));
        }
        return points;
    }

    // Near-duplicate and exact-identity impact, reported side by side. Raw
    // threads/mass are computed on the corpus as-is; near columns after greedy
    // cosine dedup; exact columns after byte-identity dedup. Each unique set is
    // clustered independently, so the two columns are a real cross-check, not
    // the same computation twice.
    public static DuplicateImpactResult DuplicateImpact(
        IReadOnlyList<(string Company, float[] Vector)> articles,
        double threshold = DefaultThreshold,
        double duplicateThreshold = DuplicateCosine,
        string? companyA = null,
        string? companyB = null)
    {
        var vectors = articles.Select(a => a.Vector).ToList();
        var rawLabels = ClusterLabels(vectors, threshold);
        var rawMass = WithinMass(rawLabels);

        var nearKept = GreedyDedup(vectors, duplicateThreshold);
        var nearLabels = ClusterLabels(nearKept.Select(i => vectors[i]).ToList(), threshold);
        var nearMass = WithinMass(nearLabels);

        var exactKept = ExactDedup(vectors);
        var exactLabels = ClusterLabels(exactKept.Select(i => vectors[i]).ToList(), threshold);
        var exactMass = WithinMass(exactLabels);

        var companies = articles.Select(a => a.Company)
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (companies.Count < 2)
            return new DuplicateImpactResult(
                articles.Count, nearKept.Length, exactKept.Length, articles.Count - nearKept.Length,
                rawLabels.Distinct().Count(), nearLabels.Distinct().Count(), exactLabels.Distinct().Count(),
                rawMass, nearMass, exactMass, rawMass - exactMass, 0, 0, 0);

        var a = companyA ?? companies[0];
        var b = companyB ?? companies[1];
        var rawPoolA = Pool(articles.Where(x => x.Company == a).Select(x => x.Vector).ToList());
        var rawPoolB = Pool(articles.Where(x => x.Company == b).Select(x => x.Vector).ToList());
        var nearPoolA = Pool(nearKept.Where(i => articles[i].Company == a).Select(i => vectors[i]).ToList());
        var nearPoolB = Pool(nearKept.Where(i => articles[i].Company == b).Select(i => vectors[i]).ToList());
        var exactPoolA = Pool(exactKept.Where(i => articles[i].Company == a).Select(i => vectors[i]).ToList());
        var exactPoolB = Pool(exactKept.Where(i => articles[i].Company == b).Select(i => vectors[i]).ToList());

        return new DuplicateImpactResult(
            articles.Count, nearKept.Length, exactKept.Length, articles.Count - nearKept.Length,
            rawLabels.Distinct().Count(), nearLabels.Distinct().Count(), exactLabels.Distinct().Count(),
            rawMass, nearMass, exactMass, rawMass - exactMass,
            AnalysisMath.Cosine(rawPoolA, rawPoolB),
            AnalysisMath.Cosine(nearPoolA, nearPoolB),
            AnalysisMath.Cosine(exactPoolA, exactPoolB));
    }

    // Silhouette-style separation over company labels with a label-permutation
    // null: same-company units should sit closer than cross-company ones, and
    // the observed mean silhouette is compared with the null distribution.
    public static SeparationResult CrossCompanySeparation(
        IReadOnlyList<(string Company, double[] Vector)> units,
        int permutations = DefaultSeparationPermutations,
        ulong seed = DefaultSeed)
    {
        int n = units.Count;
        var groups = units.Select(u => u.Company)
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (n < 2 || groups.Count < 2)
            return new SeparationResult(n, groups.Count, 0, 0, 0, 1);

        var dist = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                var d = 1 - AnalysisMath.Cosine(units[i].Vector, units[j].Vector);
                dist[i, j] = dist[j, i] = d;
            }

        var labels = units.Select(u => u.Company).ToArray();

        double MeanSilhouette(IReadOnlyList<string> lab)
        {
            double sum = 0;
            int counted = 0;
            for (int i = 0; i < n; i++)
            {
                var means = new Dictionary<string, (double Sum, int Count)>(StringComparer.Ordinal);
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    var m = means.GetValueOrDefault(lab[j]);
                    means[lab[j]] = (m.Sum + dist[i, j], m.Count + 1);
                }
                if (!means.TryGetValue(lab[i], out var own) || own.Count == 0)
                {
                    // A singleton has no same-group neighbour, so a is undefined;
                    // the conventional silhouette value is 0 and it still counts
                    // in the mean (group sizes are fixed by the permutation, so
                    // this cannot bias observed against null).
                    counted++;
                    continue;
                }
                var a = own.Sum / own.Count;
                double b = double.MaxValue;
                foreach (var (key, value) in means)
                    if (!string.Equals(key, lab[i], StringComparison.Ordinal) && value.Count > 0)
                        b = Math.Min(b, value.Sum / value.Count);
                if (b == double.MaxValue)
                {
                    counted++; // only one group: s = 0 by convention
                    continue;
                }
                var denominator = Math.Max(a, b);
                sum += denominator <= 0 ? 0 : (b - a) / denominator;
                counted++;
            }
            return counted == 0 ? 0 : sum / counted;
        }

        var observed = MeanSilhouette(labels);
        var rng = new SeededRandom(seed);
        var nulls = new double[permutations];
        for (int p = 0; p < permutations; p++)
            nulls[p] = MeanSilhouette(Resampling.Permute(labels, rng));

        var pValue = (1 + nulls.Count(x => x >= observed)) / (1.0 + permutations);
        return new SeparationResult(
            n, groups.Count, observed, AnalysisMath.Mean(nulls),
            AnalysisMath.Quantile(nulls, 0.95), pValue);
    }

    // Deterministic synthetic corpus with known structure: three companies on
    // orthogonal axes, each article = axis + uniform noise, unit-normalized.
    public static List<(string Company, float[] Vector)> SyntheticCorpus(
        int perCompany = 8, double noise = 0.25, ulong seed = DefaultSeed, int dimensions = 16)
    {
        var names = new[] { "A", "B", "C" };
        var rng = new SeededRandom(seed);
        var articles = new List<(string Company, float[] Vector)>();
        for (int c = 0; c < names.Length; c++)
            for (int i = 0; i < perCompany; i++)
            {
                var v = new float[dimensions];
                for (int k = 0; k < dimensions; k++) v[k] = (float)(noise * (rng.NextDouble() - 0.5));
                v[c] += 1;
                var norm = Math.Sqrt(v.Sum(x => (double)x * x));
                for (int k = 0; k < dimensions; k++) v[k] = (float)(v[k] / norm);
                articles.Add((names[c], v));
            }
        return articles;
    }

    public static StructuralReport Run(
        IReadOnlyList<(string Company, float[] Vector)> articles,
        IReadOnlyList<double>? thresholds = null,
        int stabilitySamples = DefaultStabilitySamples,
        int separationPermutations = DefaultSeparationPermutations,
        ulong seed = DefaultSeed)
    {
        thresholds ??= new[] { 0.60, 0.70, 0.75, 0.80, 0.85, 0.90 };
        var vectors = articles.Select(a => a.Vector).ToList();
        var stability = BootstrapStability(vectors, stabilitySamples, 0.8, DefaultThreshold, seed);

        var companies = articles.Select(a => a.Company)
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        var a = companies.Count > 0 ? companies[0] : "";
        var b = companies.Count > 1 ? companies[1] : a;

        var targetArticles = articles.Where(x => x.Company == a).Select(x => x.Vector).ToList();
        var otherArticles = articles.Where(x => x.Company == b).Select(x => x.Vector).ToList();
        var targetLabels = ClusterLabels(targetArticles, DefaultThreshold);
        var largest = Enumerable.Range(0, targetLabels.Length)
            .GroupBy(i => targetLabels[i])
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .FirstOrDefault();
        var splitCluster = largest is null
            ? targetArticles
            : largest.Select(i => targetArticles[i]).ToList();
        if (splitCluster.Count == 0) splitCluster = targetArticles;
        var splitMerge = SplitMergeInvariance(splitCluster, otherArticles);

        var sweep = ThresholdSweep(articles, thresholds, a, b);

        var articleUnits = articles.Select(x => (x.Company, x.Vector)).ToList();
        var threadUnits = new List<(string Company, float[] Vector)>();
        foreach (var company in companies)
        {
            var companyVectors = articles.Where(x => x.Company == company).Select(x => x.Vector).ToList();
            var companyLabels = ClusterLabels(companyVectors, DefaultThreshold);
            foreach (var group in Enumerable.Range(0, companyLabels.Length).GroupBy(i => companyLabels[i]))
                threadUnits.Add((company, Pool(group.Select(i => companyVectors[i]).ToList()).Select(x => (float)x).ToArray()));
        }
        var halfUnits = new List<(string Company, float[] Vector)>();
        foreach (var company in companies)
        {
            var companyVectors = articles.Where(x => x.Company == company).Select(x => x.Vector).ToList();
            if (companyVectors.Count < 2) continue;
            for (int half = 0; half < 2; half++)
                halfUnits.Add((company, Pool(companyVectors.Where((_, i) => i % 2 == half).ToList())
                    .Select(x => (float)x).ToArray()));
        }
        var representations = RepresentationSweep(
            new[]
            {
                ("article", (IReadOnlyList<(string Company, float[] Vector)>)articleUnits),
                ("thread", threadUnits),
                ("company-half", halfUnits),
            },
            DefaultThreshold, a, b);

        var duplicates = DuplicateImpact(articles, companyA: a, companyB: b);
        var separation = CrossCompanySeparation(
            articles.Select(x => (x.Company, AnalysisMath.Unit(x.Vector))).ToList(),
            separationPermutations, seed);

        return new StructuralReport(stability, splitMerge, sweep, representations, duplicates, separation);
    }

    // Canonical, culture-invariant text form of a report: equal reports produce
    // byte-identical strings, which is the determinism check.
    public static string Fingerprint(StructuralReport report)
    {
        var sb = new StringBuilder();
        void D(string key, double value) =>
            sb.Append(key).Append('=').Append(value.ToString("F10", CultureInfo.InvariantCulture)).Append(';');
        void I(string key, int value) => sb.Append(key).Append('=').Append(value).Append(';');
        void B(string key, bool value) => sb.Append(key).Append('=').Append(value ? '1' : '0').Append(';');

        sb.Append("stability{");
        I("samples", report.Stability.Samples);
        D("mean", report.Stability.Mean);
        D("p5", report.Stability.P5);
        D("p95", report.Stability.P95);
        D("min", report.Stability.Min);
        D("max", report.Stability.Max);
        sb.Append("}\n");

        sb.Append("splitMerge{");
        D("baseline", report.SplitMerge.BaselineSimilarity);
        D("split", report.SplitMerge.SplitSimilarity);
        D("merged", report.SplitMerge.MergedSimilarity);
        D("splitDelta", report.SplitMerge.SplitDelta);
        D("mergeDelta", report.SplitMerge.MergeDelta);
        B("within", report.SplitMerge.WithinTolerance);
        sb.Append("}\n");

        sb.Append("thresholds{");
        foreach (var p in report.ThresholdSensitivity.Points)
        {
            D("t", p.Threshold);
            I("threads", p.Threads);
            D("target", p.TargetSimilarity);
            I("rank", p.TargetRank);
            D("shared", p.TargetShared);
            D("specific", p.TargetSpecific);
        }
        I("threadRange", report.ThresholdSensitivity.ThreadRange);
        I("rankChanges", report.ThresholdSensitivity.RankChanges);
        sb.Append("}\n");

        sb.Append("representations{");
        foreach (var p in report.Representations)
        {
            sb.Append(p.Representation).Append(':');
            I("units", p.Units);
            I("threads", p.Threads);
            D("target", p.TargetSimilarity);
            I("rank", p.TargetRank);
            D("shared", p.TargetShared);
            D("specific", p.TargetSpecific);
        }
        sb.Append("}\n");

        sb.Append("duplicates{");
        I("articles", report.Duplicates.Articles);
        I("nearUnique", report.Duplicates.NearDuplicateUnique);
        I("exactUnique", report.Duplicates.ExactUnique);
        I("duplicates", report.Duplicates.DuplicatesRemoved);
        I("threadsRaw", report.Duplicates.ThreadsRaw);
        I("threadsNear", report.Duplicates.ThreadsNearDedup);
        I("threadsExact", report.Duplicates.ThreadsExactUnique);
        D("rawMass", report.Duplicates.RawMass);
        D("nearMass", report.Duplicates.NearDedupMass);
        D("exactMass", report.Duplicates.ExactUniqueMass);
        D("massInflation", report.Duplicates.MassInflation);
        D("similarityRaw", report.Duplicates.TargetSimilarityRaw);
        D("similarityNear", report.Duplicates.TargetSimilarityNearDedup);
        D("similarityExact", report.Duplicates.TargetSimilarityExactUnique);
        sb.Append("}\n");

        sb.Append("separation{");
        I("units", report.Separation.Units);
        I("groups", report.Separation.Groups);
        D("mean", report.Separation.MeanSilhouette);
        D("nullMean", report.Separation.NullMean);
        D("nullP95", report.Separation.NullP95);
        D("pValue", report.Separation.PValue);
        sb.Append('}');
        return sb.ToString();
    }

    private static double[] Pool(IReadOnlyList<float[]> vectors) =>
        AnalysisMath.MeanPool(vectors.Select(v => (IReadOnlyList<float>)v).ToList());

    private static double Dot(double[] a, double[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        double dot = 0;
        for (int i = 0; i < n; i++) dot += a[i] * b[i];
        return dot;
    }

    private static double WithinMass(IReadOnlyList<int> labels)
    {
        double mass = 0;
        foreach (var group in labels.GroupBy(l => l))
            mass += (double)group.Count() * (group.Count() - 1) / 2;
        return mass;
    }

    // A company's narrative as a weighted set of thread pools. Units are
    // grouped by (company, cluster label), pooled within the group and weighted
    // by member count, so a company is compared as the narratives it actually
    // contains rather than as one averaged direction.
    private static IReadOnlyDictionary<string, IReadOnlyList<NarrativeUnit>> NarrativeSets(
        IEnumerable<(string Company, float[] Vector)> units, IReadOnlyList<int> labels)
    {
        var list = units.ToList();
        var byCompany = new Dictionary<string, List<NarrativeUnit>>(StringComparer.Ordinal);
        foreach (var group in Enumerable.Range(0, list.Count).GroupBy(i => (list[i].Company, labels[i])))
        {
            var members = group.Select(i => list[i].Vector).ToList();
            var pool = Pool(members);
            if (pool.Length == 0) continue;
            if (!byCompany.TryGetValue(group.Key.Company, out var set))
                byCompany[group.Key.Company] = set = new List<NarrativeUnit>();
            set.Add(new NarrativeUnit(pool, members.Count));
        }
        return byCompany.ToDictionary(
            kv => kv.Key, kv => (IReadOnlyList<NarrativeUnit>)kv.Value, StringComparer.Ordinal);
    }

    private static (double Target, double Shared, double Specific, int Rank) TargetRank(
        IReadOnlyDictionary<string, IReadOnlyList<NarrativeUnit>> narratives,
        string companyA, string companyB)
    {
        var keys = narratives.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var pairs = new List<(string A, string B, NarrativeMatch Match)>();
        for (int i = 0; i < keys.Count; i++)
            for (int j = i + 1; j < keys.Count; j++)
            {
                if (narratives[keys[i]].Count == 0 || narratives[keys[j]].Count == 0) continue;
                pairs.Add((keys[i], keys[j],
                    NarrativeBestMatch.Compare(narratives[keys[i]], narratives[keys[j]])));
            }
        var ordered = pairs
            .OrderByDescending(p => p.Match.Overall)
            .ThenBy(p => p.A, StringComparer.Ordinal)
            .ThenBy(p => p.B, StringComparer.Ordinal)
            .ToList();
        var index = ordered.FindIndex(p =>
            (p.A == companyA && p.B == companyB) || (p.A == companyB && p.B == companyA));
        return index < 0
            ? (0, 0, 1, 0)
            : (ordered[index].Match.Overall, ordered[index].Match.Shared,
                ordered[index].Match.Specific, index + 1);
    }
}
