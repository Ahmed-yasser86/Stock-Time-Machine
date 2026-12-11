using System.Diagnostics;

namespace StockTimeMachine.Evaluation;

// Article-pair confusion counts against a declared ground truth. Predicted
// noise (label -1) never counts as "same cluster", so marking real duplicates
// as noise is penalized rather than hidden.
public sealed record PairConfusion(int TruePositive, int FalsePositive, int FalseNegative)
{
    public double Precision => TruePositive + FalsePositive == 0 ? 1 : (double)TruePositive / (TruePositive + FalsePositive);
    public double Recall => TruePositive + FalseNegative == 0 ? 1 : (double)TruePositive / (TruePositive + FalseNegative);
    public double F1 => Precision + Recall == 0 ? 0 : 2 * Precision * Recall / (Precision + Recall);
}

// One clustering outcome scored against declared structure.
//   Ari         adjusted Rand index over the scored subset
//   OverSplit   mean over true narratives of (1 - largest predicted share)
//   OverMerge   1 - size-weighted purity of predicted clusters
//   Clusters    predicted clusters excluding noise
//   SingletonRate / NoiseRate  shares of articles
public sealed record ClusteringMetrics(
    double Ari,
    double PairPrecision,
    double PairRecall,
    double PairF1,
    double OverSplit,
    double OverMerge,
    int Clusters,
    double SingletonRate,
    double NoiseRate);

// A fixture carries its declared structure, not just vectors: thread labels
// (the narrative claim), family labels (broad story), the indices judged
// genuinely ambiguous (bridges, generic roundups) and the expectation written
// down before the run.
public sealed record ClusteringFixture(
    string Name,
    IReadOnlyList<float[]> Vectors,
    IReadOnlyList<int> ThreadLabels,
    IReadOnlyList<int> FamilyLabels,
    IReadOnlyList<int> Ambiguous,
    string Expectation);

public sealed record FixtureSummary(
    string Name, int Articles, int Threads, int Families,
    double WithinMedianCosine, double CrossMedianCosine, double CrossMaxCosine);

public sealed record MethodScore(
    string Method, string Fixture, ClusteringMetrics Metrics, double FamilyAri, int LargestThread);

public sealed record ThresholdPoint(
    double Threshold, double Ari, double PairF1, double OverSplit, double OverMerge, int Clusters);

public sealed record ThresholdCurve(
    string Fixture, IReadOnlyList<ThresholdPoint> Points,
    double BestByF1Threshold, double BestF1, double F1At075, double AriAt075,
    double BestByAriThreshold, double BestAri);

public sealed record ClusterCalibrationRow(
    string Configuration, double CalibratedThreshold,
    double HeldOutF1AtCalibrated, double HeldOutF1At075,
    double HeldOutAriAtCalibrated, double HeldOutAriAt075);

// Threshold null is the ground-truth row (no clustering applied).
public sealed record BbmRow(
    double? Threshold, int Clusters, double LargestMassShare,
    double BbmArticles, double BbmSqrtWeights, double MeanPool, double Hybrid,
    double BbmWithDuplicates);

public sealed record ClusteringReport(
    ulong Seed, int Dimensions, int SeedsPerScenario,
    IReadOnlyList<FixtureSummary> Fixtures,
    IReadOnlyList<MethodScore> Methods,
    IReadOnlyList<ThresholdCurve> Curves,
    IReadOnlyList<ClusterCalibrationRow> Calibration,
    IReadOnlyList<BbmRow> Bbm,
    IReadOnlyList<string> Notes);

// Isolated evaluation of the article-to-narrative clustering rule. It reads the
// production primitive (EmbeddingClustering) but changes no production
// threshold, API or schema: every alternative below is research code.
public static class ClusteringEvaluation
{
    public const double ThresholdGridStart = 0.55;
    public const double ThresholdGridEnd = 0.95;
    public const double ThresholdGridStep = 0.01;

    // Pair confusion over the scored subset (truth >= 0). Articles declared
    // ambiguous carry -1 and are excluded from both sides of the comparison.
    public static PairConfusion Pairs(IReadOnlyList<int> truth, IReadOnlyList<int> predicted)
    {
        int tp = 0, fp = 0, fn = 0;
        for (int i = 0; i < truth.Count; i++)
        {
            if (truth[i] < 0) continue;
            for (int j = i + 1; j < truth.Count; j++)
            {
                if (truth[j] < 0) continue;
                var sameTruth = truth[i] == truth[j];
                var samePredicted = predicted[i] >= 0 && predicted[i] == predicted[j];
                if (sameTruth && samePredicted) tp++;
                else if (!sameTruth && samePredicted) fp++;
                else if (sameTruth) fn++;
            }
        }
        return new PairConfusion(tp, fp, fn);
    }

    // Mean fraction of a true narrative that is not in its largest predicted
    // cluster. A narrative scattered over k clusters scores (1 - largest/k).
    public static double OverSplit(IReadOnlyList<int> truth, IReadOnlyList<int> predicted)
    {
        var groups = Enumerable.Range(0, truth.Count)
            .Where(i => truth[i] >= 0)
            .GroupBy(i => truth[i])
            .ToList();
        if (groups.Count == 0) return 0;
        double sum = 0;
        foreach (var group in groups)
        {
            var largest = group.GroupBy(i => predicted[i]).Select(g => g.Count()).DefaultIfEmpty(0).Max();
            sum += 1 - (double)largest / group.Count();
        }
        return sum / groups.Count;
    }

    // 1 - size-weighted purity: for each predicted cluster, the share of its
    // members belonging to its majority true narrative, averaged by size.
    public static double OverMerge(IReadOnlyList<int> truth, IReadOnlyList<int> predicted)
    {
        var scored = Enumerable.Range(0, truth.Count).Where(i => truth[i] >= 0).ToList();
        if (scored.Count == 0) return 0;
        double weightedPurity = 0;
        foreach (var cluster in scored.GroupBy(i => predicted[i]))
        {
            var majority = cluster.GroupBy(i => truth[i]).Max(g => g.Count());
            weightedPurity += cluster.Count() * (double)majority / cluster.Count();
        }
        return 1 - weightedPurity / scored.Count;
    }

    public static ClusteringMetrics Metrics(IReadOnlyList<int> truth, IReadOnlyList<int> predicted)
    {
        if (truth.Count != predicted.Count)
            throw new ArgumentException("truth and predicted must label the same units");
        var scored = Enumerable.Range(0, truth.Count).Where(i => truth[i] >= 0).ToList();
        var truthSub = scored.Select(i => truth[i]).ToList();
        var predictedSub = scored.Select(i => predicted[i]).ToList();
        var pairs = Pairs(truth, predicted);
        var n = predicted.Count;
        var nonNoise = predicted.Where(l => l >= 0).ToList();
        var clusters = nonNoise.Distinct().Count();
        var singletonShare = n == 0 ? 0 : (double)nonNoise.GroupBy(l => l).Count(g => g.Count() == 1) / n;
        var noiseShare = n == 0 ? 0 : (double)predicted.Count(l => l < 0) / n;
        return new ClusteringMetrics(
            StructuralInvariance.AdjustedRandIndex(truthSub, predictedSub),
            pairs.Precision, pairs.Recall, pairs.F1,
            OverSplit(truth, predicted), OverMerge(truth, predicted),
            clusters, singletonShare, noiseShare);
    }

    // ---------------------------------------------------------------------
    // Merge hierarchy
    // ---------------------------------------------------------------------

    public enum Linkage { Single, Complete, Average }

    public sealed record Merge(int A, int B, double Similarity);

    // One agglomerative run records every merge with its similarity, so any
    // threshold is a cheap union-find replay instead of a fresh O(n^3) run.
    // Chosen merge similarities are non-increasing for all three linkages, so
    // replaying merges with Similarity > threshold reproduces the greedy
    // partition exactly.
    public sealed class Hierarchy
    {
        public int Count { get; }
        public IReadOnlyList<Merge> Merges { get; }

        public Hierarchy(int count, IReadOnlyList<Merge> merges)
        {
            Count = count;
            Merges = merges;
        }

        public int[] LabelsAt(double threshold)
        {
            var parent = Enumerable.Range(0, Count).ToArray();
            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }
            foreach (var merge in Merges)
            {
                if (merge.Similarity <= threshold) continue;
                var a = Find(merge.A);
                var b = Find(merge.B);
                if (a != b) parent[b] = a;
            }
            var map = new Dictionary<int, int>();
            var labels = new int[Count];
            for (int i = 0; i < Count; i++)
            {
                var root = Find(i);
                if (!map.TryGetValue(root, out var label))
                {
                    label = map.Count;
                    map[root] = label;
                }
                labels[i] = label;
            }
            return labels;
        }
    }

    public static Hierarchy AverageHierarchy(IReadOnlyList<float[]> vectors) =>
        BuildHierarchy(vectors, Linkage.Average, floor: 0.30);

    // Mirrors EmbeddingClustering.Cluster's greedy loop (unit-normalize, strict
    // > threshold, Lance-Williams update) but keeps going below the production
    // threshold and records the merges. Verified equal to production at 0.75.
    public static Hierarchy BuildHierarchy(IReadOnlyList<float[]> vectors, Linkage linkage, double floor)
    {
        int n = vectors.Count;
        var merges = new List<Merge>();
        if (n < 2) return new Hierarchy(n, merges);

        var unit = vectors.Select(Unit).ToList();
        var sim = new double[n, n];
        for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
                sim[a, b] = sim[b, a] = Dot(unit[a], unit[b]);

        var size = Enumerable.Repeat(1, n).ToArray();
        var alive = Enumerable.Repeat(true, n).ToArray();

        while (true)
        {
            double best = floor;
            int bestA = -1, bestB = -1;
            for (int a = 0; a < n; a++)
            {
                if (!alive[a]) continue;
                for (int b = a + 1; b < n; b++)
                {
                    if (!alive[b]) continue;
                    if (sim[a, b] > best)
                    {
                        best = sim[a, b];
                        bestA = a;
                        bestB = b;
                    }
                }
            }
            if (bestA < 0) break;
            merges.Add(new Merge(bestA, bestB, best));
            for (int k = 0; k < n; k++)
            {
                if (!alive[k] || k == bestA || k == bestB) continue;
                sim[bestA, k] = sim[k, bestA] = linkage switch
                {
                    Linkage.Single => Math.Max(sim[bestA, k], sim[bestB, k]),
                    Linkage.Complete => Math.Min(sim[bestA, k], sim[bestB, k]),
                    _ => (size[bestA] * sim[bestA, k] + size[bestB] * sim[bestB, k]) / (size[bestA] + size[bestB]),
                };
            }
            size[bestA] += size[bestB];
            alive[bestB] = false;
        }
        return new Hierarchy(n, merges);
    }

    // ---------------------------------------------------------------------
    // Alternative rules (research only)
    // ---------------------------------------------------------------------

    // Data-driven threshold: Otsu's between-class variance maximizer over the
    // pairwise-cosine histogram. Assumes two modes (within vs between).
    public static double OtsuThreshold(IReadOnlyList<float[]> vectors)
    {
        var unit = vectors.Select(Unit).ToList();
        var values = new List<double>();
        for (int i = 0; i < unit.Count; i++)
            for (int j = i + 1; j < unit.Count; j++)
                values.Add(Dot(unit[i], unit[j]));
        if (values.Count == 0) return 0.75;
        const int bins = 100;
        var min = values.Min();
        var max = values.Max();
        if (max - min < 1e-12) return max;
        var hist = new int[bins];
        foreach (var v in values)
            hist[Math.Min(bins - 1, (int)((v - min) / (max - min) * bins))]++;

        double total = values.Count, sumAll = 0;
        for (int b = 0; b < bins; b++) sumAll += ((min + (b + 0.5) * (max - min) / bins)) * hist[b];
        double weightBelow = 0, sumBelow = 0, bestVariance = -1;
        var cuts = new List<double>();
        for (int b = 0; b < bins - 1; b++)
        {
            weightBelow += hist[b];
            sumBelow += ((min + (b + 0.5) * (max - min) / bins)) * hist[b];
            var weightAbove = total - weightBelow;
            if (weightBelow <= 0 || weightAbove <= 0) continue;
            var meanBelow = sumBelow / weightBelow;
            var meanAbove = (sumAll - sumBelow) / weightAbove;
            var between = weightBelow * weightAbove * (meanBelow - meanAbove) * (meanBelow - meanAbove);
            if (between > bestVariance * (1 + 1e-12))
            {
                bestVariance = between;
                cuts.Clear();
                cuts.Add(min + (b + 1) * (max - min) / bins);
            }
            else if (between >= bestVariance * (1 - 1e-12))
            {
                cuts.Add(min + (b + 1) * (max - min) / bins);
            }
        }
        if (cuts.Count == 0) return 0.75;
        // Empty histogram bins make Otsu's optimum a plateau, not a point.
        // Taking the edge of the plateau would put the cut against one mode;
        // the middle of the plateau is the intended valley.
        cuts.Sort();
        return cuts[cuts.Count / 2];
    }

    // Stopping criterion on the average-linkage hierarchy: the cut with the
    // best mean silhouette (cosine distance, singleton = 0 by convention).
    public static double SilhouetteThreshold(IReadOnlyList<float[]> vectors)
    {
        var hierarchy = AverageHierarchy(vectors);
        var unit = vectors.Select(Unit).ToList();
        double bestScore = double.NegativeInfinity;
        double best = 0.75;
        for (var t = ThresholdGridStart; t <= ThresholdGridEnd + 1e-9; t += ThresholdGridStep)
        {
            var labels = hierarchy.LabelsAt(t);
            var score = Silhouette(unit, labels);
            if (score > bestScore)
            {
                bestScore = score;
                best = t;
            }
        }
        return best;
    }

    // Density-based alternative: mutual-reachability MST, cut at the largest
    // edge gap, then components smaller than minSize become noise (-1). Handles
    // outliers and unequal density better than a fixed cosine bar, but the
    // single global gap is itself a one-cut assumption.
    public static int[] DensityMst(IReadOnlyList<float[]> vectors, int minSize = 3, int neighbors = 5)
    {
        int n = vectors.Count;
        if (n == 0) return Array.Empty<int>();
        if (n < 3) return Enumerable.Range(0, n).ToArray();
        var unit = vectors.Select(Unit).ToList();
        var dist = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                dist[i, j] = dist[j, i] = 1 - Dot(unit[i], unit[j]);

        int k = Math.Clamp(neighbors, 1, n - 1);
        var core = new double[n];
        for (int i = 0; i < n; i++)
        {
            var row = Enumerable.Range(0, n).Where(j => j != i).Select(j => dist[i, j]).OrderBy(x => x).ToList();
            core[i] = row[k - 1];
        }

        var inTree = new bool[n];
        var minEdge = Enumerable.Repeat(double.MaxValue, n).ToArray();
        var parentEdge = Enumerable.Repeat(-1, n).ToArray();
        var edges = new List<double>(n - 1);
        minEdge[0] = 0;
        for (int step = 0; step < n; step++)
        {
            int pick = -1;
            for (int i = 0; i < n; i++)
                if (!inTree[i] && (pick < 0 || minEdge[i] < minEdge[pick])) pick = i;
            if (pick < 0) break;
            inTree[pick] = true;
            if (parentEdge[pick] >= 0) edges.Add(minEdge[pick]);
            for (int j = 0; j < n; j++)
            {
                if (inTree[j]) continue;
                var mr = Math.Max(Math.Max(core[pick], core[j]), dist[pick, j]);
                if (mr < minEdge[j])
                {
                    minEdge[j] = mr;
                    parentEdge[j] = pick;
                }
            }
        }

        var sorted = edges.OrderBy(x => x).ToList();
        int cut = sorted.Count; // keep all edges = one cluster
        double bestGap = -1;
        for (int m = 1; m < sorted.Count; m++)
        {
            var gap = sorted[m] - sorted[m - 1];
            if (gap > bestGap)
            {
                bestGap = gap;
                cut = m;
            }
        }

        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }
        for (int e = 0; e < cut; e++)
        {
            // Union along the MST path is recovered by re-walking the Prim
            // parents in the same sorted order: store endpoints instead.
            var (a, b) = MstEdgeAt(vectors, core, dist, sorted, e);
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }
        var sizes = Enumerable.Range(0, n).GroupBy(Find).ToDictionary(g => g.Key, g => g.Count());
        var labels = new int[n];
        var next = 0;
        var remap = new Dictionary<int, int>();
        for (int i = 0; i < n; i++)
        {
            var root = Find(i);
            if (sizes[root] < minSize)
            {
                labels[i] = -1;
                continue;
            }
            if (!remap.TryGetValue(root, out var label))
            {
                label = next++;
                remap[root] = label;
            }
            labels[i] = label;
        }
        return labels;

        // Recomputes the MST edges in ascending order (n is small; clarity over
        // micro-optimization). Returns the endpoints of the e-th smallest edge.
        static (int A, int B) MstEdgeAt(IReadOnlyList<float[]> vectors, double[] core, double[,] dist,
            IReadOnlyList<double> sorted, int e)
        {
            int n = vectors.Count;
            var inTree = new bool[n];
            var minEdge = Enumerable.Repeat(double.MaxValue, n).ToArray();
            var parentEdge = Enumerable.Repeat(-1, n).ToArray();
            var all = new List<(double Weight, int A, int B)>();
            minEdge[0] = 0;
            for (int step = 0; step < n; step++)
            {
                int pick = -1;
                for (int i = 0; i < n; i++)
                    if (!inTree[i] && (pick < 0 || minEdge[i] < minEdge[pick])) pick = i;
                if (pick < 0) break;
                inTree[pick] = true;
                if (parentEdge[pick] >= 0) all.Add((minEdge[pick], parentEdge[pick], pick));
                for (int j = 0; j < n; j++)
                {
                    if (inTree[j]) continue;
                    var mr = Math.Max(Math.Max(core[pick], core[j]), dist[pick, j]);
                    if (mr < minEdge[j])
                    {
                        minEdge[j] = mr;
                        parentEdge[j] = pick;
                    }
                }
            }
            var ordered = all.OrderBy(x => x.Weight).ToList();
            return (ordered[e].A, ordered[e].B);
        }
    }

    // Two-stage family/thread separation: a permissive first pass finds the
    // broad story, a strict second pass splits each family into threads.
    public static int[] TwoStage(IReadOnlyList<float[]> vectors, double familyThreshold = 0.65, double threadThreshold = 0.80)
    {
        int n = vectors.Count;
        var family = AverageHierarchy(vectors).LabelsAt(familyThreshold);
        var labels = new int[n];
        var next = 0;
        foreach (var group in Enumerable.Range(0, n).GroupBy(i => family[i]))
        {
            var members = group.ToList();
            if (members.Count == 1)
            {
                labels[members[0]] = next++;
                continue;
            }
            var sub = AverageHierarchy(members.Select(i => vectors[i]).ToList()).LabelsAt(threadThreshold);
            var remap = new Dictionary<int, int>();
            for (int m = 0; m < members.Count; m++)
            {
                if (!remap.TryGetValue(sub[m], out var label))
                {
                    label = next++;
                    remap[sub[m]] = label;
                }
                labels[members[m]] = label;
            }
        }
        return labels;
    }

    // Anisotropy removal before clustering: subtract the corpus mean direction
    // and renormalize. A representation change, not a clustering change.
    public static int[] CenteredAverage(IReadOnlyList<float[]> vectors, double threshold = 0.75)
    {
        var unit = vectors.Select(Unit).ToList();
        if (unit.Count == 0) return Array.Empty<int>();
        var mean = new double[unit[0].Length];
        foreach (var u in unit)
            for (int k = 0; k < mean.Length; k++) mean[k] += u[k];
        for (int k = 0; k < mean.Length; k++) mean[k] /= unit.Count;
        var centered = unit.Select(u =>
        {
            var v = new double[u.Length];
            for (int k = 0; k < v.Length; k++) v[k] = u[k] - mean[k];
            return ToFloat(Unit(v));
        }).ToList();
        return AverageHierarchy(centered).LabelsAt(threshold);
    }

    // ---------------------------------------------------------------------
    // Fixtures (structure declared before any run)
    // ---------------------------------------------------------------------

    public static ClusteringFixture OneNarrative(ulong seed, int dimensions = 64)
    {
        var rng = new SeededRandom(seed);
        var center = Center(0, 0.30, dimensions);
        var styles = Enumerable.Range(0, 3).Select(_ => RandomUnit(dimensions, rng)).ToList();
        var spreads = new[] { 0.20, 0.30, 0.40, 0.50, 0.60, 0.70, 0.80, 0.50, 0.90, 0.40, 0.55, 1.20 };
        var vectors = new List<float[]>();
        for (int i = 0; i < spreads.Length; i++)
        {
            var style = styles[i % styles.Count].Select(x => 0.15 * x).ToArray();
            var eventWeight = i is 3 or 8 ? 0.45 : 0;
            vectors.Add(MakeArticle(dimensions, center, spreads[i], style, eventWeight, 12, rng));
        }
        var truth = Enumerable.Repeat(0, vectors.Count).ToList();
        return new ClusteringFixture("A-one-narrative", vectors, truth, truth, Array.Empty<int>(),
            "one narrative, varying wording/events/specificity: expect 1 thread, ARI >= 0.7, over-split <= 0.25");
    }

    public static ClusteringFixture ThreeNarratives(double between, int volume, ulong seed, int dimensions = 64, bool addBridge = false)
    {
        var rng = new SeededRandom(seed);
        var centers = Enumerable.Range(0, 3).Select(k => Center(k, between, dimensions)).ToList();
        var vectors = new List<float[]>();
        var truth = new List<int>();
        for (int k = 0; k < 3; k++)
        {
            for (int i = 0; i < volume; i++)
            {
                var style = RandomUnit(dimensions, rng).Select(x => 0.10 * x).ToArray();
                vectors.Add(MakeArticle(dimensions, centers[k], 0.35, style, 0, 12, rng));
                truth.Add(k);
            }
        }
        if (addBridge)
        {
            var bridge = Unit(centers[0].Zip(centers[1], (a, b) => a + b).ToArray());
            vectors.Add(MakeArticle(dimensions, bridge, 0.10, null, 0, 12, rng));
            truth.Add(-1);
        }
        return new ClusteringFixture(
            $"B-three-narratives-rho{between:F2}-vol{volume}{(addBridge ? "-bridge" : "")}",
            vectors, truth, truth, addBridge ? new[] { vectors.Count - 1 } : Array.Empty<int>(),
            "3 distinct narratives sharing vocabulary: expect 3 threads while rho <= 0.75; " +
            "shared-vocabulary over-merge is the failure under test as rho rises");
    }

    public sealed record StressScenario(
        ClusteringFixture Fixture,
        IReadOnlyList<float[]> CompanyBVectors,
        IReadOnlyList<int> CompanyBTruth,
        IReadOnlyList<int> WireIndices);

    public static StressScenario MixedStress(ulong seed, int dimensions = 64)
    {
        var rng = new SeededRandom(seed);
        var c0 = Center(0, 0.55, dimensions);
        var c1 = Blend(c0, Axis(2, dimensions), 0.78);
        var c2 = Center(3, 0.55, dimensions);
        var c3 = Center(4, 0.55, dimensions);
        var sub = Blend(c0, Axis(12, dimensions), 0.60);

        var vectors = new List<float[]>();
        var thread = new List<int>();
        var family = new List<int>();
        var ambiguous = new List<int>();

        // Broad narrative with a subnarrative (family 0, threads 0 and 1).
        for (int i = 0; i < 10; i++)
        {
            vectors.Add(MakeArticle(dimensions, c0, 0.35 + 0.05 * i, null, 0, 12, rng));
            thread.Add(0);
            family.Add(0);
        }
        for (int i = 0; i < 4; i++)
        {
            vectors.Add(MakeArticle(dimensions, sub, 0.40, null, 0, 12, rng));
            thread.Add(1);
            family.Add(0);
        }
        // Related but distinct claim (thread 2, family 1).
        for (int i = 0; i < 4; i++)
        {
            vectors.Add(MakeArticle(dimensions, c1, 0.35, null, 0, 12, rng));
            thread.Add(2);
            family.Add(1);
        }
        // Syndicated narrative: five exact copies and one paraphrase (thread 3).
        var wireIndices = new List<int>();
        var wire = MakeArticle(dimensions, c2, 0.25, null, 0, 12, rng);
        for (int i = 0; i < 5; i++)
        {
            wireIndices.Add(vectors.Count);
            vectors.Add((float[])wire.Clone());
            thread.Add(3);
            family.Add(2);
        }
        wireIndices.Add(vectors.Count);
        vectors.Add(MakeArticle(dimensions, c2, 0.30, null, 0, 12, rng));
        thread.Add(3);
        family.Add(2);
        // Two outliers, each its own thread.
        for (int i = 0; i < 2; i++)
        {
            vectors.Add(ToFloat(RandomUnit(dimensions, rng)));
            thread.Add(4 + i);
            family.Add(3 + i);
        }
        // Small distinct narrative (thread 6, family 5).
        for (int i = 0; i < 3; i++)
        {
            vectors.Add(MakeArticle(dimensions, c3, 0.35, null, 0, 12, rng));
            thread.Add(6);
            family.Add(5);
        }
        // Two multi-event roundups: genuinely both stories, declared ambiguous.
        for (int i = 0; i < 2; i++)
        {
            var bridge = Unit(c0.Zip(c1, (a, b) => a + b).ToArray());
            vectors.Add(MakeArticle(dimensions, bridge, 0.15, null, 0, 12, rng));
            thread.Add(-1);
            family.Add(-1);
            ambiguous.Add(vectors.Count - 1);
        }

        var fixture = new ClusteringFixture(
            "C-mixed-stress", vectors, thread, family, ambiguous,
            "duplicates collapse, broad family stays one family, outliers not absorbed; " +
            "expect thread ARI >= 0.5 and family ARI >= thread ARI");

        // Second company sharing the broad and syndicated narratives, plus two
        // of its own, so BBM has real shared and specific mass.
        var bVectors = new List<float[]>();
        var bTruth = new List<int>();
        var bCenters = new[] { c0, c2, Center(5, 0.55, dimensions), Center(6, 0.55, dimensions) };
        for (int k = 0; k < bCenters.Length; k++)
            for (int i = 0; i < 5; i++)
            {
                bVectors.Add(MakeArticle(dimensions, bCenters[k], 0.40, null, 0, 12, rng));
                bTruth.Add(k);
            }
        return new StressScenario(fixture, bVectors, bTruth, wireIndices);
    }

    // ---------------------------------------------------------------------
    // Study
    // ---------------------------------------------------------------------

    public static ClusteringReport Run(ulong seed = 20261211UL, int dimensions = 64, int seeds = 10)
    {
        var scenarios = new (string Name, Func<ulong, ClusteringFixture> Build)[]
        {
            ("A-one-narrative", s => OneNarrative(s, dimensions)),
            ("B-rho0.65", s => ThreeNarratives(0.65, 10, s, dimensions)),
            ("B-rho0.75", s => ThreeNarratives(0.75, 10, s, dimensions)),
            ("B-rho0.80", s => ThreeNarratives(0.80, 10, s, dimensions)),
            ("B-rho0.85", s => ThreeNarratives(0.85, 10, s, dimensions)),
            ("B-rho0.75-vol3", s => ThreeNarratives(0.75, 3, s, dimensions)),
            ("B-rho0.75-vol30", s => ThreeNarratives(0.75, 30, s, dimensions)),
            ("B-rho0.75-bridge", s => ThreeNarratives(0.75, 10, s, dimensions, addBridge: true)),
            ("C-mixed-stress", s => MixedStress(s, dimensions).Fixture),
        };

        var datasets = new List<(string Name, ClusteringFixture Fixture)>();
        for (int s = 0; s < seeds; s++)
            foreach (var scenario in scenarios)
                datasets.Add((scenario.Name, scenario.Build(seed + (ulong)s * 1000)));

        var fixtures = datasets
            .GroupBy(d => d.Name)
            .Select(g => FixtureStats(g.First().Fixture))
            .ToList();

        // Methods under comparison. The production row calls the real rule.
        var methods = new (string Name, Func<IReadOnlyList<float[]>, int[]> Apply)[]
        {
            ("average@0.75 (production)", ProductionLabels),
            ("single@0.75", v => BuildHierarchy(v, Linkage.Single, 0.30).LabelsAt(0.75)),
            ("complete@0.75", v => BuildHierarchy(v, Linkage.Complete, 0.30).LabelsAt(0.75)),
            ("average@0.65", v => AverageHierarchy(v).LabelsAt(0.65)),
            ("average@0.85", v => AverageHierarchy(v).LabelsAt(0.85)),
            ("otsu+avg", v => AverageHierarchy(v).LabelsAt(OtsuThreshold(v))),
            ("silhouette+avg", v => AverageHierarchy(v).LabelsAt(SilhouetteThreshold(v))),
            ("two-stage 0.65/0.80", v => TwoStage(v)),
            ("density-mst k5 min3", v => DensityMst(v)),
            ("centered+avg@0.75", v => CenteredAverage(v)),
        };

        var methodScores = new List<MethodScore>();
        foreach (var group in datasets.GroupBy(d => d.Name))
        {
            foreach (var method in methods)
            {
                var runs = group.Select(d =>
                {
                    var labels = method.Apply(d.Fixture.Vectors);
                    var metrics = Metrics(d.Fixture.ThreadLabels, labels);
                    var familyAri = Metrics(d.Fixture.FamilyLabels, labels).Ari;
                    return (metrics, familyAri, largest: LargestShare(labels));
                }).ToList();
                var median = MedianMetrics(runs.Select(r => r.metrics).ToList());
                methodScores.Add(new MethodScore(
                    method.Name, group.Key, median,
                    Median(runs.Select(r => r.familyAri).ToList()),
                    (int)Math.Round(Median(runs.Select(r => (double)r.largest).ToList()))));
            }
        }

        var curves = datasets.GroupBy(d => d.Name).Select(g => Curve(g.Key, g.Select(d => d.Fixture).ToList())).ToList();
        var calibration = Calibrate(seed, dimensions);
        var bbm = BbmImpact(seed, dimensions, seeds);
        var notes = new List<string>
        {
            "Synthetic fixtures only: the exported real corpus (embeddings.txt) is not present on this machine.",
            $"Seeds: base {seed}, one dataset per scenario per seed offset 1000; {seeds} seeds aggregated by median.",
            $"Dimensionality {dimensions}; production threshold {EmbeddingClustering.SimilarityThreshold}.",
            "Threshold sweep reuses one merge hierarchy per dataset; the hierarchy is asserted equal to production at 0.75.",
        };
        return new ClusteringReport(seed, dimensions, seeds, fixtures, methodScores, curves, calibration, bbm, notes);
    }

    // ---------------------------------------------------------------------
    // Real-corpus structural diagnostics (no human labels)
    // ---------------------------------------------------------------------

    // One symbol's structural summary. There is no narrative ground truth in
    // the real corpus, so nothing here is an accuracy score: the production
    // partition is the reference, and the columns measure how other runs move
    // away from it (subsample split/merge, alternative representations).
    public sealed record RealStabilityRow(
        string Symbol, int Articles, int Clusters,
        double MedianSubsampleAri, double MedianSubsampleSplit, double MedianSubsampleMerge,
        double CenteredAri, double DensityAri, double TwoStageAri);

    public sealed record RealThresholdPoint(
        double Threshold, int Clusters, double LargestShare, double SingletonRate, double Silhouette);

    public sealed record RealRepresentationSweep(
        string Representation, IReadOnlyList<RealThresholdPoint> Points);

    public sealed record RealClusteringReport(
        ulong Seed, int SubSamples,
        IReadOnlyList<RealStabilityRow> Stability,
        IReadOnlyList<RealRepresentationSweep> Sweeps,
        IReadOnlyList<string> Notes);

    // Structural-only evaluation on real embeddings. Production average
    // linkage at 0.75 is the reference partition; a subsample re-clusters 80%
    // of each symbol's articles and the shared articles are scored with ARI,
    // over-split and over-merge. No label is inferred, so none of this can say
    // which method is "correct" -- only how stable and how different they are.
    public static RealClusteringReport RunReal(
        IReadOnlyList<CorpusArticle> articles, ulong seed = 20261211UL, int subSamples = 10)
    {
        var bySymbol = articles
            .GroupBy(a => a.Symbol)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var rows = new List<RealStabilityRow>();
        for (int symbolIndex = 0; symbolIndex < bySymbol.Count; symbolIndex++)
        {
            var group = bySymbol[symbolIndex];
            var vectors = group.Select(a => a.Vector).ToList();
            var full = ProductionLabels(vectors);
            var rng = new Random64(seed + 700_000 + (ulong)symbolIndex);

            var aris = new List<double>();
            var splits = new List<double>();
            var merges = new List<double>();
            for (int round = 0; round < subSamples; round++)
            {
                var kept = Enumerable.Range(0, vectors.Count)
                    .Where(_ => rng.NextDouble() < 0.8)
                    .ToList();
                if (kept.Count < 3) continue;
                var subLabels = ProductionLabels(kept.Select(i => vectors[i]).ToList());
                var reference = kept.Select(i => full[i]).ToList();
                aris.Add(StructuralInvariance.AdjustedRandIndex(reference, subLabels));
                splits.Add(OverSplit(reference, subLabels));
                merges.Add(OverMerge(reference, subLabels));
            }

            var centered = ProductionLabels(Corpus.Center(group.ToList()).Select(a => a.Vector).ToList());
            var density = DensityMst(vectors);
            var densityShared = Enumerable.Range(0, vectors.Count).Where(i => density[i] >= 0).ToList();
            var densityAri = densityShared.Count < 2
                ? 0
                : StructuralInvariance.AdjustedRandIndex(
                    densityShared.Select(i => full[i]).ToList(),
                    densityShared.Select(i => density[i]).ToList());
            var twoStage = TwoStage(vectors);
            rows.Add(new RealStabilityRow(
                group.Key, vectors.Count, full.Where(l => l >= 0).Distinct().Count(),
                aris.Count == 0 ? 0 : Median(aris),
                splits.Count == 0 ? 0 : Median(splits),
                merges.Count == 0 ? 0 : Median(merges),
                StructuralInvariance.AdjustedRandIndex(full, centered),
                densityAri,
                StructuralInvariance.AdjustedRandIndex(full, twoStage)));
        }

        var sweeps = new List<RealRepresentationSweep>();
        foreach (var (representation, transform) in new (string, Func<IReadOnlyList<CorpusArticle>, IReadOnlyList<CorpusArticle>>)[]
                 {
                     ("raw", xs => xs),
                     ("centered", xs => Corpus.Center(xs)),
                 })
        {
            var perSymbol = bySymbol
                .Select(g => HierarchySweep(transform(g.ToList()).Select(a => a.Vector).ToList()))
                .ToList();
            var points = new List<RealThresholdPoint>();
            for (int p = 0; p < perSymbol[0].Count; p++)
            {
                var slice = perSymbol.Select(s => s[p]).ToList();
                points.Add(new RealThresholdPoint(
                    slice[0].Threshold,
                    (int)Math.Round(Median(slice.Select(x => (double)x.Clusters).ToList())),
                    Median(slice.Select(x => x.LargestShare).ToList()),
                    Median(slice.Select(x => x.SingletonRate).ToList()),
                    Median(slice.Select(x => x.Silhouette).ToList())));
            }
            sweeps.Add(new RealRepresentationSweep(representation, points));
        }

        var notes = new List<string>
        {
            "Real-corpus structural diagnostics only: the corpus has no human narrative labels, so ARI/F1 against truth are not computed.",
            "Reference partition is production average linkage at its shipped threshold; split/merge and ARI measure deviation from it, not correctness.",
            $"Seeds: base {seed}; one Random64 per symbol (seed + 700000 + symbol index); {subSamples} 80% subsamples per symbol.",
            "Representation sweep thresholds are 0.55..0.95 step 0.01; silhouette uses cosine distance and scores singletons as 0 by convention.",
            "Half-company discrimination in the pooling runner is an identity proxy, not narrative agreement.",
        };
        return new RealClusteringReport(seed, subSamples, rows, sweeps, notes);
    }

    private static List<RealThresholdPoint> HierarchySweep(IReadOnlyList<float[]> vectors)
    {
        var hierarchy = AverageHierarchy(vectors);
        var unit = vectors.Select(Unit).ToList();
        var similarity = new double[unit.Count, unit.Count];
        for (int i = 0; i < unit.Count; i++)
            for (int j = i + 1; j < unit.Count; j++)
                similarity[i, j] = similarity[j, i] = Dot(unit[i], unit[j]);
        var points = new List<RealThresholdPoint>();
        for (var t = ThresholdGridStart; t <= ThresholdGridEnd + 1e-9; t += ThresholdGridStep)
        {
            var labels = hierarchy.LabelsAt(t);
            var nonNoise = labels.Where(l => l >= 0).ToList();
            var clusters = nonNoise.Distinct().Count();
            var largest = nonNoise.Count == 0 ? 0 : nonNoise.GroupBy(l => l).Max(g => g.Count()) / (double)labels.Length;
            var singletons = nonNoise.GroupBy(l => l).Count(g => g.Count() == 1) / (double)labels.Length;
            points.Add(new RealThresholdPoint(
                Math.Round(t, 2), clusters, largest, singletons,
                SilhouetteFromSimilarity(similarity, labels)));
        }
        return points;
    }

    private static double SilhouetteFromSimilarity(double[,] similarity, IReadOnlyList<int> labels)
    {
        int n = labels.Count;
        if (n < 2) return 0;
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            var own = Enumerable.Range(0, n).Where(j => j != i && labels[j] == labels[i]).ToList();
            if (own.Count == 0) continue;
            var a = own.Average(j => 1 - similarity[i, j]);
            var b = double.MaxValue;
            foreach (var group in Enumerable.Range(0, n).Where(j => labels[j] != labels[i]).GroupBy(j => labels[j]))
                b = Math.Min(b, group.Average(j => 1 - similarity[i, j]));
            if (b == double.MaxValue) continue;
            var denom = Math.Max(a, b);
            if (denom > 0) sum += (b - a) / denom;
        }
        return sum / n;
    }

    public static string Summary(RealClusteringReport report)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"real clustering diagnostics: seed {report.Seed}, {report.SubSamples} subsamples/symbol");
        sb.AppendLine();
        sb.AppendLine("STABILITY vs production@0.75 (ARI / over-split / over-merge)");
        foreach (var row in report.Stability.OrderBy(r => r.Symbol, StringComparer.Ordinal))
            sb.AppendLine($"  {row.Symbol,-6} n={row.Articles,3} k={row.Clusters,2}  subsample ARI {row.MedianSubsampleAri:F3} split {row.MedianSubsampleSplit:F3} merge {row.MedianSubsampleMerge:F3}  centered {row.CenteredAri:F3}  density {row.DensityAri:F3}  two-stage {row.TwoStageAri:F3}");
        sb.AppendLine();
        sb.AppendLine("REPRESENTATION SWEEP (median over symbols)");
        foreach (var sweep in report.Sweeps)
        {
            var at075 = sweep.Points.MinBy(p => Math.Abs(p.Threshold - 0.75))!;
            var bestSil = sweep.Points.MaxBy(p => p.Silhouette)!;
            sb.AppendLine($"  {sweep.Representation,-8} @0.75 k {at075.Clusters,2} largest {at075.LargestShare:F2} singleton {at075.SingletonRate:F2} sil {at075.Silhouette:F3} | best silhouette {bestSil.Silhouette:F3}@{bestSil.Threshold:F2} (k {bestSil.Clusters})");
        }
        return sb.ToString();
    }

    private static int[] ProductionLabels(IReadOnlyList<float[]> vectors)
    {
        var clusters = EmbeddingClustering.Cluster(vectors);
        var labels = new int[vectors.Count];
        for (int c = 0; c < clusters.Count; c++)
            foreach (var index in clusters[c]) labels[index] = c;
        return labels;
    }

    private static ThresholdCurve Curve(string name, IReadOnlyList<ClusteringFixture> fixtures)
    {
        var points = new List<ThresholdPoint>();
        for (var t = ThresholdGridStart; t <= ThresholdGridEnd + 1e-9; t += ThresholdGridStep)
        {
            var runs = fixtures.Select(f =>
            {
                var labels = AverageHierarchy(f.Vectors).LabelsAt(t);
                var m = Metrics(f.ThreadLabels, labels);
                return (m, largest: LargestShare(labels));
            }).ToList();
            var metrics = MedianMetrics(runs.Select(r => r.m).ToList());
            points.Add(new ThresholdPoint(
                Math.Round(t, 2), metrics.Ari, metrics.PairF1, metrics.OverSplit, metrics.OverMerge, metrics.Clusters));
        }
        var bestF1 = points.MaxBy(p => p.PairF1)!;
        var bestAri = points.MaxBy(p => p.Ari)!;
        var at075 = points.MinBy(p => Math.Abs(p.Threshold - 0.75))!;
        return new ThresholdCurve(name, points, bestF1.Threshold, bestF1.PairF1, at075.PairF1, at075.Ari, bestAri.Threshold, bestAri.Ari);
    }

    // Calibration on one regime (B), evaluation on held-out seeds and on a
    // different regime (C). No real company/sector/time split is possible
    // without the real corpus, so this is a synthetic transfer check only.
    private static IReadOnlyList<ClusterCalibrationRow> Calibrate(ulong seed, int dimensions)
    {
        var configs = new (string Name, double Rho, int Volume)[]
        {
            ("rho=0.65,vol=10", 0.65, 10),
            ("rho=0.70,vol=10", 0.70, 10),
            ("rho=0.75,vol=10", 0.75, 10),
            ("rho=0.80,vol=10", 0.80, 10),
            ("rho=0.85,vol=10", 0.85, 10),
            ("rho=0.75,vol=5", 0.75, 5),
            ("rho=0.75,vol=20", 0.75, 20),
        };
        var grid = Enumerable.Range(0, 41).Select(i => Math.Round(ThresholdGridStart + i * ThresholdGridStep, 2)).ToList();
        var calibF1 = new Dictionary<string, double[]>();
        var evalF1 = new Dictionary<string, double[]>();
        var evalAri = new Dictionary<string, double[]>();
        foreach (var config in configs)
        {
            var cal = new double[grid.Count];
            var ev1 = new double[grid.Count];
            var evA = new double[grid.Count];
            for (int gi = 0; gi < grid.Count; gi++)
            {
                var calRuns = new List<double>();
                var evalRuns = new List<double>();
                var evalAris = new List<double>();
                for (int s = 0; s < 10; s++)
                {
                    var calFixture = ThreeNarratives(config.Rho, config.Volume, seed + 11 + (ulong)s * 7, dimensions);
                    var calLabels = AverageHierarchy(calFixture.Vectors).LabelsAt(grid[gi]);
                    calRuns.Add(Metrics(calFixture.ThreadLabels, calLabels).PairF1);

                    var evalFixture = ThreeNarratives(config.Rho, config.Volume, seed + 5001 + (ulong)s * 13, dimensions);
                    var evalLabels = AverageHierarchy(evalFixture.Vectors).LabelsAt(grid[gi]);
                    var evalMetrics = Metrics(evalFixture.ThreadLabels, evalLabels);
                    evalRuns.Add(evalMetrics.PairF1);
                    evalAris.Add(evalMetrics.Ari);
                }
                cal[gi] = AnalysisMath.Mean(calRuns);
                ev1[gi] = AnalysisMath.Mean(evalRuns);
                evA[gi] = AnalysisMath.Mean(evalAris);
            }
            calibF1[config.Name] = cal;
            evalF1[config.Name] = ev1;
            evalAri[config.Name] = evA;
        }

        var rows = new List<ClusterCalibrationRow>();
        foreach (var config in configs)
        {
            var cal = calibF1[config.Name];
            var best = Array.IndexOf(cal, cal.Max());
            rows.Add(new ClusterCalibrationRow(
                config.Name, grid[best],
                evalF1[config.Name][best], evalF1[config.Name][Array.IndexOf(grid.ToArray(), 0.75)],
                evalAri[config.Name][best], evalAri[config.Name][Array.IndexOf(grid.ToArray(), 0.75)]));
        }

        // One global threshold: mean calibration F1 across every config.
        var global = new double[grid.Count];
        for (int gi = 0; gi < grid.Count; gi++)
            global[gi] = AnalysisMath.Mean(configs.Select(cfg => calibF1[cfg.Name][gi]).ToList());
        var globalBest = Array.IndexOf(global, global.Max());
        var heldOutF1 = AnalysisMath.Mean(configs.Select(cfg => evalF1[cfg.Name][globalBest]).ToList());
        var heldOutAri = AnalysisMath.Mean(configs.Select(cfg => evalAri[cfg.Name][globalBest]).ToList());
        var fixedIndex = grid.IndexOf(0.75);
        rows.Add(new ClusterCalibrationRow(
            "GLOBAL (calibrated on B)",
            grid[globalBest],
            heldOutF1, AnalysisMath.Mean(configs.Select(cfg => evalF1[cfg.Name][fixedIndex]).ToList()),
            heldOutAri, AnalysisMath.Mean(configs.Select(cfg => evalAri[cfg.Name][fixedIndex]).ToList())));

        // Held-out regime: C, never seen by the calibration.
        for (int s = 0; s < 10; s++)
        {
            var fixture = MixedStress(seed + 9001 + (ulong)s * 17, dimensions).Fixture;
            var hierarchy = AverageHierarchy(fixture.Vectors);
            var atGlobal = Metrics(fixture.ThreadLabels, hierarchy.LabelsAt(grid[globalBest]));
            var at075 = Metrics(fixture.ThreadLabels, hierarchy.LabelsAt(0.75));
            if (s == 0)
                rows.Add(new ClusterCalibrationRow(
                    "HELD-OUT REGIME C", grid[globalBest],
                    atGlobal.PairF1, at075.PairF1, atGlobal.Ari, at075.Ari));
        }
        return rows;
    }

    // How the clustering output propagates into the pooling mechanisms:
    // company A is clustered at each threshold, company B stays at its declared
    // structure, and BBM / mean-pool / hybrid are recomputed. Duplicate copies
    // of the syndicated narrative are added on top to expose weight inflation.
    private static IReadOnlyList<BbmRow> BbmImpact(ulong seed, int dimensions, int seeds)
    {
        var thresholds = new double?[] { null, 0.60, 0.65, 0.70, 0.75, 0.80, 0.85 };
        var rows = new List<BbmRow>();
        foreach (var threshold in thresholds)
        {
            var runs = new List<(int Clusters, double Largest, double Bbm, double Sqrt, double Mean, double Hybrid, double Dup)>();
            for (int s = 0; s < seeds; s++)
            {
                var scenario = MixedStress(seed + 20001 + (ulong)s * 19, dimensions);
                var fixture = scenario.Fixture;
                var labels = threshold is null
                    ? fixture.ThreadLabels.ToArray()
                    : AverageHierarchy(fixture.Vectors).LabelsAt(threshold.Value);
                var a = ToSet("A", fixture.Vectors, labels);
                var b = ToSet("B", scenario.CompanyBVectors, scenario.CompanyBTruth);

                var bbm = new BidirectionalBestMatchMechanism();
                var (dupVectors, dupLabels) = DuplicateArticles(fixture.Vectors, labels, scenario.WireIndices, copies: 3);
                var aDup = ToSet("A-dup", dupVectors, dupLabels);
                runs.Add((
                    labels.Where(l => l >= 0).Distinct().Count(),
                    LargestShare(labels),
                    bbm.Compare(a, b, WeightScheme.Articles).Overall,
                    bbm.Compare(a, b, WeightScheme.SqrtArticles).Overall,
                    new MeanPoolMechanism().Compare(a, b, WeightScheme.Articles).Overall,
                    new HybridRefinementMechanism().Compare(a, b, WeightScheme.Articles).Overall,
                    bbm.Compare(aDup, b, WeightScheme.Articles).Overall));
            }
            rows.Add(new BbmRow(
                threshold,
                (int)Math.Round(Median(runs.Select(r => (double)r.Clusters).ToList())),
                Median(runs.Select(r => r.Largest).ToList()),
                Median(runs.Select(r => r.Bbm).ToList()),
                Median(runs.Select(r => r.Sqrt).ToList()),
                Median(runs.Select(r => r.Mean).ToList()),
                Median(runs.Select(r => r.Hybrid).ToList()),
                Median(runs.Select(r => r.Dup).ToList())));
        }
        return rows;
    }

    // Appends `copies` extra copies of the listed articles, preserving each
    // article's own label. Used to expose how duplicate mass (syndicated
    // copies) moves downstream weights without touching the clustering rule.
    public static (List<float[]> Vectors, int[] Labels) DuplicateArticles(
        IReadOnlyList<float[]> vectors, IReadOnlyList<int> labels, IReadOnlyList<int> indices, int copies)
    {
        var extendedVectors = vectors.ToList();
        var extendedLabels = labels.ToList();
        for (int copy = 0; copy < copies; copy++)
            foreach (var index in indices)
            {
                extendedVectors.Add(vectors[index]);
                extendedLabels.Add(labels[index]);
            }
        return (extendedVectors, extendedLabels.ToArray());
    }

    private static NarrativeSet ToSet(string label, IReadOnlyList<float[]> vectors, IReadOnlyList<int> labels)
    {
        var clusters = new List<NarrativeCluster>();
        foreach (var group in Enumerable.Range(0, labels.Count).Where(i => labels[i] >= 0).GroupBy(i => labels[i]))
        {
            var members = group.Select(i => AnalysisMath.Unit(vectors[i])).ToList();
            var centroid = new double[members[0].Length];
            foreach (var member in members)
                for (int k = 0; k < centroid.Length; k++) centroid[k] += member[k];
            clusters.Add(new NarrativeCluster(centroid, members.Count, members));
        }
        return new NarrativeSet(label, clusters);
    }

    // ---------------------------------------------------------------------
    // Aggregation and helpers
    // ---------------------------------------------------------------------

    private static ClusteringMetrics MedianMetrics(IReadOnlyList<ClusteringMetrics> metrics) => new(
        Median(metrics.Select(m => m.Ari).ToList()),
        Median(metrics.Select(m => m.PairPrecision).ToList()),
        Median(metrics.Select(m => m.PairRecall).ToList()),
        Median(metrics.Select(m => m.PairF1).ToList()),
        Median(metrics.Select(m => m.OverSplit).ToList()),
        Median(metrics.Select(m => m.OverMerge).ToList()),
        (int)Math.Round(Median(metrics.Select(m => (double)m.Clusters).ToList())),
        Median(metrics.Select(m => m.SingletonRate).ToList()),
        Median(metrics.Select(m => m.NoiseRate).ToList()));

    private static double Median(IReadOnlyList<double> xs) => AnalysisMath.Median(xs);

    private static FixtureSummary FixtureStats(ClusteringFixture fixture)
    {
        var unit = fixture.Vectors.Select(Unit).ToList();
        var within = new List<double>();
        var cross = new List<double>();
        for (int i = 0; i < unit.Count; i++)
            for (int j = i + 1; j < unit.Count; j++)
            {
                var sim = Dot(unit[i], unit[j]);
                if (fixture.ThreadLabels[i] < 0 || fixture.ThreadLabels[j] < 0) continue;
                if (fixture.ThreadLabels[i] == fixture.ThreadLabels[j]) within.Add(sim);
                else cross.Add(sim);
            }
        return new FixtureSummary(
            fixture.Name, fixture.Vectors.Count,
            fixture.ThreadLabels.Where(l => l >= 0).Distinct().Count(),
            fixture.FamilyLabels.Where(l => l >= 0).Distinct().Count(),
            within.Count == 0 ? 0 : AnalysisMath.Median(within),
            cross.Count == 0 ? 0 : AnalysisMath.Median(cross),
            cross.Count == 0 ? 0 : cross.Max());
    }

    private static int LargestShare(IReadOnlyList<int> labels)
    {
        var nonNoise = labels.Where(l => l >= 0).ToList();
        return nonNoise.Count == 0 ? 0 : nonNoise.GroupBy(l => l).Max(g => g.Count());
    }

    private static double Silhouette(IReadOnlyList<double[]> unit, IReadOnlyList<int> labels)
    {
        int n = unit.Count;
        if (n < 2) return 0;
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            var own = Enumerable.Range(0, n).Where(j => j != i && labels[j] == labels[i]).ToList();
            if (own.Count == 0) continue; // singleton: s = 0 by convention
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

    private static double[] Center(int narrative, double between, int dimensions)
    {
        var v = new double[dimensions];
        v[0] = Math.Sqrt(between);
        v[1 + narrative % (dimensions - 1)] += Math.Sqrt(1 - between);
        return Unit(v);
    }

    private static double[] Axis(int axis, int dimensions)
    {
        var v = new double[dimensions];
        v[axis % dimensions] = 1;
        return v;
    }

    // Unit vector at cosine `cos` to `a`.
    private static double[] Blend(double[] a, double[] b, double cos)
    {
        var orthogonal = b.Zip(a, (x, y) => x - a.Zip(a, (p, q) => p * q).Sum() * y).ToArray();
        orthogonal = Unit(orthogonal);
        var v = new double[a.Length];
        for (int k = 0; k < v.Length; k++) v[k] = cos * a[k] + Math.Sqrt(1 - cos * cos) * orthogonal[k];
        return Unit(v);
    }

    private static float[] MakeArticle(
        int dimensions, double[] center, double spread, double[]? style,
        double eventWeight, int eventAxis, SeededRandom rng)
    {
        var v = new double[dimensions];
        var scale = spread / Math.Sqrt(dimensions);
        for (int k = 0; k < dimensions; k++) v[k] = center[k] + scale * Gaussian(rng);
        if (style is not null)
            for (int k = 0; k < dimensions; k++) v[k] += style[k];
        if (eventWeight != 0) v[eventAxis % dimensions] += eventWeight;
        return ToFloat(Unit(v));
    }

    private static double[] RandomUnit(int dimensions, SeededRandom rng)
    {
        var v = new double[dimensions];
        for (int k = 0; k < dimensions; k++) v[k] = Gaussian(rng);
        return Unit(v);
    }

    private static double Gaussian(SeededRandom rng)
    {
        var u1 = 1 - rng.NextDouble();
        var u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static float[] ToFloat(double[] v) => v.Select(x => (float)x).ToArray();

    private static double[] Unit(IReadOnlyList<double> v)
    {
        double norm = 0;
        for (int i = 0; i < v.Count; i++) norm += v[i] * v[i];
        norm = Math.Sqrt(norm);
        var unit = new double[v.Count];
        if (norm <= 0) return unit;
        for (int i = 0; i < v.Count; i++) unit[i] = v[i] / norm;
        return unit;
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

    // Compact text summary for the CLI; the JSON report holds every number.
    public static string Summary(ClusteringReport report)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"clustering evaluation: seed {report.Seed}, {report.Dimensions}-d, {report.SeedsPerScenario} seeds/scenario");
        sb.AppendLine();
        sb.AppendLine("FIXTURES");
        foreach (var f in report.Fixtures)
            sb.AppendLine($"  {f.Name,-24} n={f.Articles,3} threads={f.Threads} families={f.Families}  within={f.WithinMedianCosine:F3} cross={f.CrossMedianCosine:F3} maxCross={f.CrossMaxCosine:F3}");
        sb.AppendLine();
        sb.AppendLine("METHODS (median over seeds)");
        foreach (var group in report.Methods.GroupBy(m => m.Fixture))
        {
            sb.AppendLine($"  {group.Key}");
            foreach (var m in group.OrderByDescending(x => x.Metrics.PairF1))
                sb.AppendLine($"    {m.Method,-26} ARI {m.Metrics.Ari,6:F3}  F1 {m.Metrics.PairF1,6:F3}  split {m.Metrics.OverSplit:F3}  merge {m.Metrics.OverMerge:F3}  k {m.Metrics.Clusters,2}");
        }
        sb.AppendLine();
        sb.AppendLine("THRESHOLD CURVES");
        foreach (var c in report.Curves)
            sb.AppendLine($"  {c.Fixture,-24} @0.75 ARI {c.AriAt075:F3} F1 {c.F1At075:F3} | bestF1 {c.BestF1:F3}@{c.BestByF1Threshold:F2} | bestARI {c.BestAri:F3}@{c.BestByAriThreshold:F2}");
        sb.AppendLine();
        sb.AppendLine("CALIBRATION / HELD-OUT");
        foreach (var r in report.Calibration)
            sb.AppendLine($"  {r.Configuration,-24} t* {r.CalibratedThreshold:F2}  held-out F1 {r.HeldOutF1AtCalibrated:F3} (0.75: {r.HeldOutF1At075:F3})  ARI {r.HeldOutAriAtCalibrated:F3} (0.75: {r.HeldOutAriAt075:F3})");
        sb.AppendLine();
        sb.AppendLine("BBM IMPACT (company A clustered vs company B truth)");
        foreach (var r in report.Bbm)
            sb.AppendLine($"  t={(r.Threshold is null ? "truth" : r.Threshold.Value.ToString("F2")),-5} k {r.Clusters,2} largest {r.LargestMassShare,5:F2}  BBM {r.BbmArticles:F3} (sqrt {r.BbmSqrtWeights:F3}, dup {r.BbmWithDuplicates:F3})  mean {r.MeanPool:F3}  hybrid {r.Hybrid:F3}");
        return sb.ToString();
    }
}
