namespace StockTimeMachine.Evaluation;

// Which rule turns per-threshold silhouette and stability into one cut.
//   SilhouetteOnly       maximize mean silhouette
//   StabilityFirst       maximize subsample stability
//   StabilityConstrained among thresholds with stability >= s_min maximize
//                        silhouette; if none pass, fall back to StabilityFirst
//   Utility              maximize 0.5*normalized silhouette + 0.5*normalized stability
//   LargestStableK       largest cluster count with stability >= s_min (k >= 2),
//                        prediction-strength style; fallback max stability
public enum AdaptiveRule { SilhouetteOnly, StabilityFirst, StabilityConstrained, Utility, LargestStableK }

// One candidate threshold with the evidence used to judge it.
public sealed record AdaptivePoint(
    double Threshold, int Clusters, double Silhouette, double Stability)
{
    public bool Selected { get; init; }
}

// The chosen cut plus the full candidate grid it was chosen from.
public sealed record AdaptiveSelection(
    AdaptiveRule Rule, double Threshold, int Clusters, double Silhouette,
    double Stability, bool StabilityConstraintActive,
    IReadOnlyList<AdaptivePoint> Grid);

// One rule applied to one fixture draw, scored against declared structure.
// Partition is a canonical signature of the selected labels, so two different
// thresholds that yield the same grouping are recognized as one selection.
public sealed record AdaptiveRun(
    string Fixture, string Rule, double Threshold, int Clusters,
    double Silhouette, double Stability,
    double Ari, double PairPrecision, double PairRecall, double PairF1,
    double OverSplit, double OverMerge, double FamilyAri, string Partition,
    double F1Regret);

// Median outcome and selection spread across seeds for one fixture/rule pair.
// ModeShare counts the modal threshold; PartitionModeShare counts the modal
// partition, which is the honest stability measure when a plateau spans
// several thresholds.
public sealed record AdaptiveAggregate(
    string Fixture, string Rule,
    double MedianThreshold, double MedianAri,
    double MedianPairPrecision, double MedianPairRecall, double MedianPairF1,
    double MedianOverSplit, double MedianOverMerge, double MedianClusters,
    double ModeShare, double PartitionModeShare, int DistinctPartitions,
    double MinThreshold, double MaxThreshold, int DistinctThresholds,
    double MedianF1Regret);

// Median evidence at one threshold for one fixture: silhouette and
// stability are what a rule sees, pair-F1 and ARI are what it should track.
public sealed record ThresholdProfileRow(
    string Fixture, double Threshold, double MedianClusters,
    double MedianSilhouette, double MedianStability,
    double MedianPairF1, double MedianAri);

public sealed record AdaptiveReport(
    ulong Seed, int Dimensions, int SeedsPerScenario, int Resamples,
    double SubsampleFraction, double StabilityMin,
    IReadOnlyList<AdaptiveAggregate> Aggregates,
    IReadOnlyList<ThresholdProfileRow> Profiles,
    IReadOnlyList<AdaptiveRun> Runs,
    IReadOnlyList<string> Notes);

// Isolated study of adaptive threshold selection for average-linkage
// article clustering. Research code only: no production threshold, API or
// schema is changed; the only production primitive it calls is
// EmbeddingClustering.Cluster, for the fixed-0.75 baseline row.
//
// Stability is the mean adjusted Rand index between the full-data partition
// and the partition of the same units re-clustered on an 80% subsample drawn
// without replacement. Each subsample builds one merge hierarchy which is
// replayed for every candidate threshold, so the cost is (R + 1) hierarchies
// per dataset plus O(grid * n^2) silhouette work, not one clustering per
// threshold per resample.
public static class AdaptiveThreshold
{
    public const double GridStart = 0.50;
    public const double GridEnd = 0.90;
    public const double GridStep = 0.05;
    public const double DefaultStabilityMin = 0.80;
    public const int DefaultResamples = 20;
    public const double DefaultSubsampleFraction = 0.80;
    public const string ProductionRule = "fixed@0.75 (production)";

    public static IReadOnlyList<double> Grid { get; } = Enumerable
        .Range(0, (int)Math.Round((GridEnd - GridStart) / GridStep) + 1)
        .Select(i => Math.Round(GridStart + i * GridStep, 2))
        .ToList();

    // Mean silhouette with cosine distance. A singleton contributes 0 by
    // convention; with a single cluster b is undefined, so every point
    // contributes 0 and the score is exactly 0 (the k = 1 degeneracy).
    public static double Silhouette(IReadOnlyList<float[]> vectors, IReadOnlyList<int> labels)
    {
        int n = vectors.Count;
        if (n < 2 || labels.Count != n) return 0;
        var unit = vectors.Select(Unit).ToList();
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            var own = Enumerable.Range(0, n).Where(j => j != i && labels[j] == labels[i]).ToList();
            if (own.Count == 0) continue;
            var a = own.Average(j => 1 - Dot(unit[i], unit[j]));
            var b = double.MaxValue;
            foreach (var group in Enumerable.Range(0, n).Where(j => labels[j] != labels[i]).GroupBy(j => labels[j]))
                b = Math.Min(b, group.Average(j => 1 - Dot(unit[i], unit[j])));
            if (b == double.MaxValue) continue;
            var denom = Math.Max(a, b);
            if (denom > 0) sum += (b - a) / denom;
        }
        return sum / n;
    }

    public static IReadOnlyDictionary<double, double> StabilityProfile(
        IReadOnlyList<float[]> vectors, IReadOnlyList<double> thresholds,
        int resamples, double fraction, ulong seed)
    {
        var distinct = thresholds.Distinct().ToList();
        var sums = distinct.ToDictionary(t => t, _ => 0.0);
        int n = vectors.Count;
        // With fewer than 3 units a subsample cannot be a proper subset and
        // stability would be trivially 1; report 0 (undefined) instead.
        if (n < 3 || resamples <= 0 || distinct.Count == 0)
            return sums;

        var full = ClusteringEvaluation.AverageHierarchy(vectors);
        var fullLabels = distinct.ToDictionary(t => t, t => full.LabelsAt(t));
        int m = Math.Clamp((int)Math.Round(n * fraction), 2, n - 1);
        var rng = new SeededRandom(seed);
        var indices = Enumerable.Range(0, n).ToArray();

        for (int r = 0; r < resamples; r++)
        {
            // Partial Fisher-Yates: the first m entries are a uniform sample
            // without replacement.
            for (int i = 0; i < m; i++)
            {
                int j = i + rng.NextInt(n - i);
                (indices[i], indices[j]) = (indices[j], indices[i]);
            }
            var sample = indices.Take(m).ToArray();
            var sub = ClusteringEvaluation.AverageHierarchy(sample.Select(i => vectors[i]).ToList());
            foreach (var t in distinct)
            {
                var subLabels = sub.LabelsAt(t);
                var restricted = sample.Select(i => fullLabels[t][i]).ToList();
                sums[t] += StructuralInvariance.AdjustedRandIndex(restricted, subLabels);
            }
        }
        return sums.ToDictionary(kv => kv.Key, kv => kv.Value / resamples);
    }

    // Pure selection over a candidate list. Ties resolve by the rule's
    // secondary score, then by the higher threshold (the most conservative
    // cut inside a plateau, i.e. the one furthest from the next merge).
    public static int Choose(
        IReadOnlyList<AdaptivePoint> points, AdaptiveRule rule, double stabilityMin)
    {
        if (points.Count == 0) throw new ArgumentException("at least one candidate is required", nameof(points));
        var all = Enumerable.Range(0, points.Count).ToList();

        switch (rule)
        {
            case AdaptiveRule.SilhouetteOnly:
                return BestOf(all, points, p => (p.Silhouette, p.Stability, p.Threshold));

            case AdaptiveRule.StabilityFirst:
                return BestOf(all, points, p => (p.Stability, p.Silhouette, p.Threshold));

            case AdaptiveRule.StabilityConstrained:
            {
                var eligible = all.Where(i => points[i].Stability >= stabilityMin).ToList();
                return eligible.Count > 0
                    ? BestOf(eligible, points, p => (p.Silhouette, p.Stability, p.Threshold))
                    : BestOf(all, points, p => (p.Stability, p.Silhouette, p.Threshold));
            }

            case AdaptiveRule.LargestStableK:
            {
                var stable = all.Where(i => points[i].Clusters >= 2 && points[i].Stability >= stabilityMin).ToList();
                return stable.Count > 0
                    ? BestOf(stable, points, p => (p.Clusters, p.Silhouette, p.Threshold))
                    : BestOf(all, points, p => (p.Stability, p.Silhouette, p.Threshold));
            }

            case AdaptiveRule.Utility:
            {
                var silhouette = Normalize(points.Select(p => p.Silhouette).ToList());
                var stability = Normalize(points.Select(p => p.Stability).ToList());
                int best = 0;
                for (int i = 1; i < points.Count; i++)
                {
                    var candidate = (0.5 * silhouette[i] + 0.5 * stability[i], points[i].Silhouette, points[i].Threshold);
                    var current = (0.5 * silhouette[best] + 0.5 * stability[best], points[best].Silhouette, points[best].Threshold);
                    if (Compare(candidate, current) > 0) best = i;
                }
                return best;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(rule));
        }
    }

    // Per-threshold evidence for one dataset: the full merge hierarchy gives
    // every partition, the subsample hierarchies give stability.
    public static IReadOnlyList<AdaptivePoint> Prepare(
        IReadOnlyList<float[]> vectors, int resamples, double fraction, ulong seed)
    {
        var grid = Grid;
        var hierarchy = ClusteringEvaluation.AverageHierarchy(vectors);
        var stability = StabilityProfile(vectors, grid, resamples, fraction, seed);
        return grid.Select(t =>
        {
            var labels = hierarchy.LabelsAt(t);
            return new AdaptivePoint(
                t, labels.Distinct().Count(),
                Silhouette(vectors, labels), stability[t]);
        }).ToList();
    }

    public static AdaptiveSelection Select(
        IReadOnlyList<float[]> vectors, AdaptiveRule rule, int resamples,
        double fraction, ulong seed, double stabilityMin)
    {
        var points = Prepare(vectors, resamples, fraction, seed);
        var index = Choose(points, rule, stabilityMin);
        var selected = points[index];
        var active = rule == AdaptiveRule.StabilityConstrained
            && points.Any(p => p.Stability >= stabilityMin);
        return new AdaptiveSelection(
            rule, selected.Threshold, selected.Clusters, selected.Silhouette,
            selected.Stability, active,
            points.Select((p, i) => p with { Selected = i == index }).ToList());
    }

    public static AdaptiveReport Run(
        ulong seed = 20261211UL, int dimensions = 64, int seeds = 10,
        int resamples = DefaultResamples)
    {
        var scenarios = new (string Name, Func<ulong, ClusteringFixture> Build)[]
        {
            ("A-one-narrative", s => ClusteringEvaluation.OneNarrative(s, dimensions)),
            ("B-rho0.65", s => ClusteringEvaluation.ThreeNarratives(0.65, 10, s, dimensions)),
            ("B-rho0.75", s => ClusteringEvaluation.ThreeNarratives(0.75, 10, s, dimensions)),
            ("B-rho0.80", s => ClusteringEvaluation.ThreeNarratives(0.80, 10, s, dimensions)),
            ("B-rho0.85", s => ClusteringEvaluation.ThreeNarratives(0.85, 10, s, dimensions)),
            ("B-rho0.75-vol3", s => ClusteringEvaluation.ThreeNarratives(0.75, 3, s, dimensions)),
            ("B-rho0.75-vol30", s => ClusteringEvaluation.ThreeNarratives(0.75, 30, s, dimensions)),
            ("B-rho0.75-bridge", s => ClusteringEvaluation.ThreeNarratives(0.75, 10, s, dimensions, addBridge: true)),
            ("C-mixed-stress", s => ClusteringEvaluation.MixedStress(s, dimensions).Fixture),
            ("D-tiny-3articles", s => ClusteringEvaluation.ThreeNarratives(0.75, 1, s, dimensions)),
            ("E-single-4articles", s => Take(ClusteringEvaluation.OneNarrative(s, dimensions), 4)),
        };
        var rules = Enum.GetValues<AdaptiveRule>();

        var runs = new List<AdaptiveRun>();
        var profileDraws = new List<(string Fixture, double Threshold, int Clusters, double Silhouette, double Stability, double PairF1, double Ari)>();
        for (int s = 0; s < seeds; s++)
        {
            var seedForDraw = seed + (ulong)s * 1000;
            foreach (var scenario in scenarios)
            {
                var fixture = scenario.Build(seedForDraw);
                var points = Prepare(fixture.Vectors, resamples, DefaultSubsampleFraction, seedForDraw + 17);
                var hierarchy = ClusteringEvaluation.AverageHierarchy(fixture.Vectors);

                // Every candidate's pair-F1, so regret against the best cut is measured.
                var f1ByThreshold = new Dictionary<double, double>();
                foreach (var point in points)
                {
                    var labels = hierarchy.LabelsAt(point.Threshold);
                    var metrics = ClusteringEvaluation.Metrics(fixture.ThreadLabels, labels);
                    f1ByThreshold[point.Threshold] = metrics.PairF1;
                    profileDraws.Add((scenario.Name, point.Threshold, point.Clusters,
                        point.Silhouette, point.Stability, metrics.PairF1, metrics.Ari));
                }
                var bestF1 = f1ByThreshold.Values.Max();

                foreach (var rule in rules)
                {
                    var selected = points[Choose(points, rule, DefaultStabilityMin)];
                    var labels = hierarchy.LabelsAt(selected.Threshold);
                    runs.Add(Score(
                        scenario.Name, rule.ToString(), selected.Threshold, labels,
                        fixture, selected.Silhouette, selected.Stability,
                        bestF1 - f1ByThreshold[selected.Threshold]));
                }

                // Production baseline from the real rule, not a replay.
                var production = ProductionLabels(fixture.Vectors);
                var at075 = points.MinBy(p => Math.Abs(p.Threshold - 0.75))!;
                runs.Add(Score(
                    scenario.Name, ProductionRule, 0.75, production,
                    fixture, at075.Silhouette, at075.Stability,
                    bestF1 - f1ByThreshold[0.75]));
            }
        }

        var aggregates = runs
            .GroupBy(r => (r.Fixture, r.Rule))
            .Select(g =>
            {
                var list = g.ToList();
                var thresholds = list.Select(r => Math.Round(r.Threshold, 2)).ToList();
                var mode = thresholds.GroupBy(t => t).OrderByDescending(x => x.Count()).First();
                var partitions = list.GroupBy(r => r.Partition).OrderByDescending(x => x.Count()).ToList();
                return new AdaptiveAggregate(
                    g.Key.Fixture, g.Key.Rule,
                    Median(list.Select(r => r.Threshold).ToList()),
                    Median(list.Select(r => r.Ari).ToList()),
                    Median(list.Select(r => r.PairPrecision).ToList()),
                    Median(list.Select(r => r.PairRecall).ToList()),
                    Median(list.Select(r => r.PairF1).ToList()),
                    Median(list.Select(r => r.OverSplit).ToList()),
                    Median(list.Select(r => r.OverMerge).ToList()),
                    Median(list.Select(r => (double)r.Clusters).ToList()),
                    (double)mode.Count() / list.Count,
                    (double)partitions[0].Count() / list.Count, partitions.Count,
                    thresholds.Min(), thresholds.Max(), thresholds.Distinct().Count(),
                    Median(list.Select(r => r.F1Regret).ToList()));
            })
            .ToList();

        var profiles = profileDraws
            .GroupBy(p => (p.Fixture, p.Threshold))
            .Select(g =>
            {
                var list = g.ToList();
                return new ThresholdProfileRow(
                    g.Key.Fixture, g.Key.Threshold,
                    Median(list.Select(p => (double)p.Clusters).ToList()),
                    Median(list.Select(p => p.Silhouette).ToList()),
                    Median(list.Select(p => p.Stability).ToList()),
                    Median(list.Select(p => p.PairF1).ToList()),
                    Median(list.Select(p => p.Ari).ToList()));
            })
            .OrderBy(p => p.Fixture, StringComparer.Ordinal)
            .ThenBy(p => p.Threshold)
            .ToList();

        var notes = new List<string>
        {
            "Synthetic fixtures only: the exported real corpus (embeddings.txt) is not present on this machine, so no real-data row exists.",
            "Stability is the mean ARI between the full partition and the partition of shared units on an 80% subsample drawn without replacement; one hierarchy per subsample is replayed for every threshold.",
            $"Grid {GridStart:F2}-{GridEnd:F2} step {GridStep:F2}; stability floor {DefaultStabilityMin:F2}; {resamples} resamples; {seeds} seeds per fixture aggregated by median.",
            $"Production baseline is the real EmbeddingClustering.Cluster rule at {EmbeddingClustering.SimilarityThreshold:F2}, not a hierarchy replay.",
            "Silhouette is 0 for a single cluster by convention, so any positive-silhouette split outranks k = 1; stability is 1 for the trivial all-in-one and all-singleton partitions, which rewards coarseness.",
            "ARI is degenerate for the single-narrative fixtures (A, E); their verdict rests on over-split and pair-F1.",
        };

        return new AdaptiveReport(
            seed, dimensions, seeds, resamples, DefaultSubsampleFraction,
            DefaultStabilityMin, aggregates, profiles, runs, notes);
    }

    public static string Summary(AdaptiveReport report)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"adaptive threshold: seed {report.Seed}, {report.Dimensions}-d, {report.SeedsPerScenario} seeds/fixture, {report.Resamples} resamples @ {report.SubsampleFraction:P0}, s_min {report.StabilityMin:F2}");
        sb.AppendLine();
        sb.AppendLine("FIXTURE x RULE (median over seeds; sel = modal threshold / modal partition share)");
        foreach (var group in report.Aggregates.GroupBy(a => a.Fixture))
        {
            sb.AppendLine($"  {group.Key}");
            foreach (var a in group.OrderByDescending(x => x.MedianPairF1))
                sb.AppendLine($"    {a.Rule,-28} t {a.MedianThreshold:F2}  k {a.MedianClusters,4:F1}  ARI {a.MedianAri,6:F3}  P {a.MedianPairPrecision:F3} R {a.MedianPairRecall:F3} F1 {a.MedianPairF1,6:F3}  regret {a.MedianF1Regret:F3}  split {a.MedianOverSplit:F3}  merge {a.MedianOverMerge:F3}  sel {a.MinThreshold:F2}-{a.MaxThreshold:F2} ({a.ModeShare:P0}/{a.PartitionModeShare:P0}, {a.DistinctThresholds}/{a.DistinctPartitions})");
        }
        sb.AppendLine();
        sb.AppendLine("THRESHOLD PROFILES (median over seeds)");
        foreach (var group in report.Profiles.GroupBy(p => p.Fixture))
        {
            sb.AppendLine($"  {group.Key}");
            foreach (var row in group)
                sb.AppendLine($"    t={row.Threshold:F2}  k {row.MedianClusters,4:F1}  silhouette {row.MedianSilhouette,6:F3}  stability {row.MedianStability:F3}  F1 {row.MedianPairF1,6:F3}  ARI {row.MedianAri,6:F3}");
        }
        return sb.ToString();
    }

    // -----------------------------------------------------------------
    // Study helpers
    // -----------------------------------------------------------------

    private static ClusteringFixture Take(ClusteringFixture fixture, int count)
    {
        var n = Math.Min(count, fixture.Vectors.Count);
        return new ClusteringFixture(
            $"{fixture.Name}-first{n}",
            fixture.Vectors.Take(n).ToList(),
            fixture.ThreadLabels.Take(n).ToList(),
            fixture.FamilyLabels.Take(n).ToList(),
            fixture.Ambiguous.Where(i => i < n).ToList(),
            fixture.Expectation);
    }

    private static int[] ProductionLabels(IReadOnlyList<float[]> vectors)
    {
        var clusters = EmbeddingClustering.Cluster(vectors);
        var labels = new int[vectors.Count];
        for (int c = 0; c < clusters.Count; c++)
            foreach (var index in clusters[c]) labels[index] = c;
        return labels;
    }

    private static AdaptiveRun Score(
        string fixtureName, string rule, double threshold, IReadOnlyList<int> labels,
        ClusteringFixture fixture, double silhouette, double stability, double f1Regret)
    {
        var m = ClusteringEvaluation.Metrics(fixture.ThreadLabels, labels);
        return new AdaptiveRun(
            fixtureName, rule, threshold, m.Clusters, silhouette, stability,
            m.Ari, m.PairPrecision, m.PairRecall, m.PairF1,
            m.OverSplit, m.OverMerge,
            ClusteringEvaluation.Metrics(fixture.FamilyLabels, labels).Ari,
            Signature(labels), f1Regret);
    }

    // Canonical partition signature: labels renamed by first appearance, so
    // two runs select the same partition exactly when their signatures match.
    private static string Signature(IReadOnlyList<int> labels)
    {
        var map = new Dictionary<int, int>();
        var parts = new List<string>();
        foreach (var label in labels)
        {
            if (!map.TryGetValue(label, out var canonical))
            {
                canonical = map.Count;
                map[label] = canonical;
            }
            parts.Add(canonical.ToString());
        }
        return string.Join(',', parts);
    }

    private static int BestOf(
        IReadOnlyList<int> indices, IReadOnlyList<AdaptivePoint> points,
        Func<AdaptivePoint, (double First, double Second, double Third)> key)
    {
        int best = indices[0];
        foreach (var index in indices.Skip(1))
            if (Compare(key(points[index]), key(points[best])) > 0) best = index;
        return best;
    }

    private static int Compare(
        (double First, double Second, double Third) a,
        (double First, double Second, double Third) b)
    {
        var c = a.First.CompareTo(b.First);
        if (c != 0) return c;
        c = a.Second.CompareTo(b.Second);
        return c != 0 ? c : a.Third.CompareTo(b.Third);
    }

    private static IReadOnlyList<double> Normalize(IReadOnlyList<double> values)
    {
        var min = values.Min();
        var max = values.Max();
        return values.Select(v => max - min <= 1e-12 ? 0.5 : (v - min) / (max - min)).ToList();
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(x => x).ToArray();
        var h = (sorted.Length - 1) * 0.5;
        int lo = (int)Math.Floor(h), hi = (int)Math.Ceiling(h);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    private static double[] Unit(IReadOnlyList<float> v)
    {
        double norm = 0;
        for (int i = 0; i < v.Count; i++) norm += (double)v[i] * v[i];
        norm = Math.Sqrt(norm);
        var unit = new double[v.Count];
        if (norm <= 0) return unit;
        for (int i = 0; i < v.Count; i++) unit[i] = v[i] / norm;
        return unit;
    }

    private static double Dot(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double dot = 0;
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++) dot += a[i] * b[i];
        return dot;
    }
}
