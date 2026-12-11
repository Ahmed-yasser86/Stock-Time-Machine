using System.Diagnostics;

namespace StockTimeMachine.Evaluation;

public sealed record StudyOptions(
    string? CorpusDir = null,
    int Permutations = 99,
    int BootstrapResamples = 200,
    int CostRepeats = 50,
    int RealHalfSplits = 5,
    int RealCalibrationPairs = 8,
    ulong Seed = 20261211);

// One synthetic company pair with its oracle.
internal sealed record StudyPair(NarrativeSet A, NarrativeSet B, bool Positive, double Truth);

// Orchestrates the pooling study. Every experiment is a pure function of the
// seeded generators and the corpus, so the JSON report is reproducible.
public static class PoolingStudy
{
    public static StudyReport Run(StudyOptions options, Action<string>? progress = null)
    {
        var notes = new List<string>();
        var corpora = SyntheticCorpusGenerator.Scenarios
            .Select(SyntheticCorpusGenerator.Generate)
            .ToList();
        var byScenario = corpora.ToDictionary(c => c.Name, c => Pairs(c).ToList());
        progress?.Invoke($"synthetic corpora: {corpora.Count}, pairs: {byScenario.Values.Sum(p => p.Count)}");

        var accuracy = Accuracy(byScenario, options, progress);
        var calibration = Calibration(byScenario, options, progress);
        var invariance = Invariance(corpora, options, progress);
        var stability = Stability(corpora, options, progress);
        var cost = Cost(options, progress);
        var sensitivity = Sensitivity(byScenario, progress);
        var rankStability = RankStability(byScenario, options, progress);
        var (edges, ranks) = EdgeCaseStudy.Run();

        CorpusSummary? realCorpus = null;
        var real = new List<RealRow>();
        if (options.CorpusDir is not null)
        {
            var embeddingsPath = Path.Combine(options.CorpusDir, "embeddings.txt");
            if (File.Exists(embeddingsPath))
            {
                (realCorpus, real) = RealDataStudy.Run(options, progress);
            }
            else
            {
                notes.Add($"real corpus not found at {embeddingsPath}; synthetic evidence only");
            }
        }

        notes.Add("Synthetic oracle: shared mass = sum over prototypes of min(normalized mass); positive label at >= 0.05.");
        notes.Add("Mean-pool and MMD do not decompose into shared/specific mass; their Shared/Specific are null.");
        notes.Add("Synthetic null: a random orthogonal transform (coordinate-pair rotations) of the counterpart company, preserving its cluster count, sizes and internal geometry.");
        notes.Add("Real-corpus null: count-matched decoy companies (rotation rows are reported separately because rotation is invalid on the real manifold).");
        notes.Add("BH uses the fitted-normal tail from median/MAD z; the empirical p floor 1/(B+1) cannot survive BH over 120 tests. Empirical p is still reported and drives the FPR.");
        notes.Add("Calibrated similarity is 1 - p: a frequentist tail probability, not a posterior probability.");
        return new StudyReport(
            options.Permutations, options.BootstrapResamples, options.Seed,
            accuracy, calibration, invariance, stability, cost, sensitivity, rankStability, edges, ranks, realCorpus, real, notes);
    }

    private static IEnumerable<StudyPair> Pairs(SyntheticCorpus corpus)
    {
        for (int i = 0; i < corpus.Companies.Count; i++)
            for (int j = i + 1; j < corpus.Companies.Count; j++)
            {
                var a = corpus.Companies[i];
                var b = corpus.Companies[j];
                var truth = SyntheticCorpus.SharedMass(a, b);
                yield return new StudyPair(a.Set, b.Set, truth >= SyntheticCorpus.PositiveThreshold, truth);
            }
    }

    // ---- accuracy oracle -------------------------------------------------
    private static List<AccuracyRow> Accuracy(
        IReadOnlyDictionary<string, List<StudyPair>> byScenario, StudyOptions options, Action<string>? progress)
    {
        var rows = new List<AccuracyRow>();
        int scenarioIndex = 0;
        foreach (var (scenario, pairs) in byScenario.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            int mechanismIndex = 0;
            foreach (var mechanism in MechanismCatalog.All)
            {
                var scores = pairs.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList();
                var labels = pairs.Select(p => p.Positive).ToList();
                var truths = pairs.Select(p => p.Truth).ToList();
                rows.Add(Row(mechanism.Name, scenario, scores, labels, truths, options,
                    options.Seed + (ulong)(scenarioIndex * 1000 + mechanismIndex)));
                mechanismIndex++;
            }
            scenarioIndex++;
        }

        // Pooled across scenarios: one row per mechanism over every pair.
        var pooled = byScenario.Values.SelectMany(p => p).ToList();
        int pooledIndex = 0;
        foreach (var mechanism in MechanismCatalog.All)
        {
            var scores = pooled.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList();
            var labels = pooled.Select(p => p.Positive).ToList();
            var truths = pooled.Select(p => p.Truth).ToList();
            rows.Add(Row(mechanism.Name, "pooled", scores, labels, truths, options,
                options.Seed + 900_000 + (ulong)pooledIndex));
            pooledIndex++;
        }
        progress?.Invoke($"accuracy rows: {rows.Count}");
        return rows;
    }

    private static AccuracyRow Row(
        string mechanism, string scenario, List<double> scores, List<bool> labels, List<double> truths,
        StudyOptions options, ulong seed)
    {
        bool bothClasses = labels.Any(l => l) && labels.Any(l => !l);
        bool truthVaries = truths.Distinct().Count() > 1;
        var auc = bothClasses ? EvaluationMetrics.RocAuc(scores, labels) : (double?)null;
        double? low = null, high = null;
        if (bothClasses)
        {
            var indices = Enumerable.Range(0, scores.Count).ToList();
            var (l, h) = EvaluationMetrics.BootstrapCi(
                indices,
                sample => EvaluationMetrics.RocAuc(
                    sample.Select(i => scores[i]).ToList(), sample.Select(i => labels[i]).ToList()),
                options.BootstrapResamples, 0.95, seed);
            low = l;
            high = h;
        }
        return new AccuracyRow(
            mechanism, scenario, scores.Count, labels.Count(l => l),
            auc, low, high,
            labels.Any(l => l) ? EvaluationMetrics.AveragePrecision(scores, labels) : null,
            truthVaries ? EvaluationMetrics.Spearman(scores, truths) : null);
    }

    // ---- null calibration ------------------------------------------------
    private static List<CalibrationRow> Calibration(
        IReadOnlyDictionary<string, List<StudyPair>> byScenario, StudyOptions options, Action<string>? progress)
    {
        var chosen = new List<StudyPair>();
        foreach (var pairs in byScenario.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value))
        {
            chosen.AddRange(pairs.Where(p => p.Positive).Take(6));
            chosen.AddRange(pairs.Where(p => !p.Positive).Take(6));
        }

        var mechanisms = MechanismCatalog.All;
        var perMechanism = mechanisms.Select(_ => new List<CalibrationResult>()).ToList();
        for (int k = 0; k < chosen.Count; k++)
        {
            // One set of rotated null companies per pair, evaluated by every
            // mechanism: the null is shared, only the scoring differs.
            var rotations = NullCalibration.Rotations(
                chosen[k].B, options.Permutations, options.Seed + (ulong)(500_000 + k));
            for (int mi = 0; mi < mechanisms.Count; mi++)
            {
                var observed = mechanisms[mi].Compare(chosen[k].A, chosen[k].B, WeightScheme.Articles).Overall;
                var nullScores = rotations
                    .Select(rotated => mechanisms[mi].Compare(chosen[k].A, rotated, WeightScheme.Articles).Overall)
                    .ToList();
                perMechanism[mi].Add(NullCalibration.FromScores(observed, nullScores));
            }
        }

        var rows = new List<CalibrationRow>();
        var labels = chosen.Select(p => p.Positive).ToList();
        for (int mi = 0; mi < mechanisms.Count; mi++)
        {
            var results = perMechanism[mi];
            var calibrated = results.Select(r => 1 - r.PValue).ToList();
            var (ece, _) = EvaluationMetrics.Reliability(calibrated, labels);
            var nullAnalytic = results.Where((_, i) => !labels[i]).Select(r => r.AnalyticPValue).ToList();
            var (ksDistance, ksPValue) = EvaluationMetrics.KsUniform(nullAnalytic);
            var nullPValues = results.Where((_, i) => !labels[i]).Select(r => r.PValue).ToList();
            var analytic = results.Select(r => r.AnalyticPValue).ToList();
            var adjusted = EvaluationMetrics.BhAdjust(analytic);
            var discoveries = Enumerable.Range(0, chosen.Count).Where(i => adjusted[i] <= 0.05).ToList();
            var trueDiscoveries = discoveries.Count(i => labels[i]);
            var positiveZ = results.Where((_, i) => labels[i]).Select(r => r.ZScore).ToList();
            var nullZ = results.Where((_, i) => !labels[i]).Select(r => r.ZScore).ToList();
            var positiveP = results.Where((_, i) => labels[i]).Select(r => r.PValue).ToList();
            var positiveAnalytic = results.Where((_, i) => labels[i]).Select(r => r.AnalyticPValue).ToList();

            rows.Add(new CalibrationRow(
                mechanisms[mi].Name, chosen.Count, options.Permutations,
                EvaluationMetrics.Brier(calibrated, labels), ece, ksDistance, ksPValue,
                EvaluationMetrics.FalsePositiveRate(nullPValues, 0.05),
                discoveries.Count, trueDiscoveries,
                discoveries.Count == 0 ? 0 : (discoveries.Count - trueDiscoveries) / (double)discoveries.Count,
                Stats.Median(positiveZ), Stats.Median(nullZ),
                Stats.Median(positiveP), Stats.Median(positiveAnalytic),
                results.Count(r => r.Degenerate)));
        }
        progress?.Invoke($"calibrated pairs: {chosen.Count} x {options.Permutations} rotations");
        return rows;
    }

    // ---- invariances -----------------------------------------------------
    private static List<InvarianceRow> Invariance(
        IReadOnlyList<SyntheticCorpus> corpora, StudyOptions options, Action<string>? progress)
    {
        var rows = new List<InvarianceRow>();
        int mechanismIndex = 0;
        foreach (var mechanism in MechanismCatalog.All)
        {
            var rng = new Random64(options.Seed + 40_000 + (ulong)mechanismIndex);
            double permutationMax = 0;
            var splitDeltas = new List<double>();
            var noiseDeltas = new List<double>();
            var reassignDeltas = new List<double>();

            foreach (var corpus in corpora.Take(3))
            {
                foreach (var pair in Pairs(corpus).Take(6))
                {
                    var baseline = mechanism.Compare(pair.A, pair.B, WeightScheme.Articles).Overall;

                    var shuffled = pair.A.Clusters.ToList();
                    rng.Shuffle(shuffled);
                    var shuffledB = pair.B.Clusters.ToList();
                    rng.Shuffle(shuffledB);
                    permutationMax = Math.Max(permutationMax,
                        Math.Abs(mechanism.Compare(pair.A.WithClusters(shuffled), pair.B.WithClusters(shuffledB),
                            WeightScheme.Articles).Overall - baseline));

                    splitDeltas.Add(Math.Abs(mechanism.Compare(SplitLargest(pair.A), pair.B, WeightScheme.Articles).Overall - baseline));

                    var noise = new double[64];
                    for (int d = 0; d < noise.Length; d++) noise[d] = rng.NextGaussian();
                    var total = pair.A.Clusters.Sum(c => c.Count);
                    var noisy = pair.A.WithClusters(pair.A.Clusters
                        .Append(new NarrativeCluster(noise, Math.Max(total * 0.1, 1))).ToList());
                    noiseDeltas.Add(mechanism.Compare(noisy, pair.B, WeightScheme.Articles).Overall - baseline);

                    reassignDeltas.Add(Math.Abs(mechanism.Compare(Reassign(pair.A), pair.B, WeightScheme.Articles).Overall - baseline));
                }
            }

            var balanced = corpora.First(c => c.Name == "balanced");
            var weightsPairs = Pairs(balanced).ToList();
            var articles = weightsPairs.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList();
            var sqrt = weightsPairs.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.SqrtArticles).Overall).ToList();

            rows.Add(new InvarianceRow(
                mechanism.Name, permutationMax,
                Stats.Median(splitDeltas), Stats.Median(noiseDeltas), Stats.Median(reassignDeltas),
                EvaluationMetrics.Spearman(articles, sqrt)));
            mechanismIndex++;
        }
        progress?.Invoke($"invariance rows: {rows.Count}");
        return rows;
    }

    // ---- stability -------------------------------------------------------
    private static List<StabilityRow> Stability(
        IReadOnlyList<SyntheticCorpus> corpora, StudyOptions options, Action<string>? progress)
    {
        var corpus = corpora.First(c => c.Name == "balanced");
        var pairs = Pairs(corpus).ToList();
        var rows = new List<StabilityRow>();
        int mechanismIndex = 0;
        foreach (var mechanism in MechanismCatalog.All)
        {
            var baseline = pairs.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList();
            var rng = new Random64(options.Seed + 60_000 + (ulong)mechanismIndex);
            var subSample = new List<double>();
            var dropCluster = new List<double>();
            var reassign = new List<double>();
            for (int repetition = 0; repetition < 10; repetition++)
            {
                subSample.Add(Agreement(baseline, pairs, mechanism, p => (
                    SubSample(p.A, rng, 0.2), SubSample(p.B, rng, 0.2))));
                dropCluster.Add(Agreement(baseline, pairs, mechanism, p => (
                    DropOne(p.A, rng), DropOne(p.B, rng))));
                reassign.Add(Agreement(baseline, pairs, mechanism, p => (
                    Reassign(p.A), Reassign(p.B))));
            }
            rows.Add(new StabilityRow(
                mechanism.Name,
                Stats.Mean(subSample), Stats.Mean(dropCluster), Stats.Mean(reassign)));
            mechanismIndex++;
        }
        progress?.Invoke($"stability rows: {rows.Count}");
        return rows;
    }

    private static double Agreement(
        List<double> baseline, List<StudyPair> pairs, ISimilarityMechanism mechanism,
        Func<StudyPair, (NarrativeSet, NarrativeSet)> perturb)
    {
        var perturbed = new List<double>();
        foreach (var pair in pairs)
        {
            var (a, b) = perturb(pair);
            perturbed.Add(mechanism.Compare(a, b, WeightScheme.Articles).Overall);
        }
        return EvaluationMetrics.Spearman(baseline, perturbed);
    }

    private static NarrativeSet SplitLargest(NarrativeSet set)
    {
        if (set.IsEmpty) return set;
        int largest = 0;
        for (int i = 1; i < set.Clusters.Count; i++)
            if (set.Clusters[i].Count > set.Clusters[largest].Count) largest = i;
        var clusters = set.Clusters.ToList();
        var source = clusters[largest];
        clusters.RemoveAt(largest);

        IReadOnlyList<double[]> firstMembers;
        IReadOnlyList<double[]> secondMembers;
        if (source.Members is { Count: > 1 })
        {
            int cut = source.Members.Count / 2;
            firstMembers = source.Members.Take(cut).ToList();
            secondMembers = source.Members.Skip(cut).ToList();
        }
        else
        {
            firstMembers = new List<double[]> { source.Vector };
            secondMembers = new List<double[]> { source.Vector };
        }
        clusters.Add(new NarrativeCluster(source.Vector, source.Count / 2, firstMembers));
        clusters.Add(new NarrativeCluster(source.Vector, source.Count - source.Count / 2, secondMembers));
        return set.WithClusters(clusters);
    }

    private static NarrativeSet Reassign(NarrativeSet set)
    {
        if (set.Clusters.Count < 2) return set;
        var clusters = set.Clusters.ToList();
        int largest = 0;
        for (int i = 1; i < clusters.Count; i++)
            if (clusters[i].Count > clusters[largest].Count) largest = i;
        int target = largest == 0 ? 1 : 0;
        var moved = clusters[largest].Count * 0.2;
        clusters[largest] = new NarrativeCluster(
            clusters[largest].Vector, clusters[largest].Count - moved, clusters[largest].Members);
        clusters[target] = new NarrativeCluster(
            clusters[target].Vector, clusters[target].Count + moved, clusters[target].Members);
        return set.WithClusters(clusters);
    }

    private static NarrativeSet SubSample(NarrativeSet set, Random64 rng, double drop)
    {
        var kept = set.Clusters.Where(_ => rng.NextDouble() >= drop).ToList();
        if (kept.Count == 0 && set.Clusters.Count > 0) kept.Add(set.Clusters[0]);
        return set.WithClusters(kept);
    }

    private static NarrativeSet DropOne(NarrativeSet set, Random64 rng)
    {
        if (set.Clusters.Count <= 1) return set;
        var clusters = set.Clusters.ToList();
        clusters.RemoveAt(rng.NextInt(clusters.Count));
        return set.WithClusters(clusters);
    }

    // ---- computational cost ---------------------------------------------
    private static List<CostRow> Cost(StudyOptions options, Action<string>? progress)
    {
        var rows = new List<CostRow>();
        var sizes = new[] { 2, 4, 8, 16, 32, 64 };
        int mechanismIndex = 0;
        foreach (var mechanism in MechanismCatalog.All)
        {
            var rng = new Random64(options.Seed + 80_000 + (ulong)mechanismIndex);
            var points = new List<CostPoint>();
            foreach (var n in sizes)
            {
                var a = RandomSet(rng, n);
                var b = RandomSet(rng, n);
                mechanism.Compare(a, b, WeightScheme.Articles); // warm-up
                int repeats = n <= 8 ? 400 : n <= 32 ? 100 : 20;
                var watch = Stopwatch.StartNew();
                for (int r = 0; r < repeats; r++) mechanism.Compare(a, b, WeightScheme.Articles);
                watch.Stop();
                var microseconds = watch.Elapsed.TotalMilliseconds * 1000 / repeats;
                points.Add(new CostPoint(n, microseconds));
            }
            var xs = points.Select(p => Math.Log(p.Clusters)).ToList();
            var ys = points.Select(p => Math.Log(Math.Max(p.Microseconds, 1e-9))).ToList();
            var meanX = Stats.Mean(xs.ToArray());
            var meanY = Stats.Mean(ys.ToArray());
            double numerator = 0, denominator = 0;
            for (int i = 0; i < xs.Count; i++)
            {
                numerator += (xs[i] - meanX) * (ys[i] - meanY);
                denominator += (xs[i] - meanX) * (xs[i] - meanX);
            }
            rows.Add(new CostRow(mechanism.Name, points, denominator <= 0 ? 0 : numerator / denominator));
            mechanismIndex++;
        }
        progress?.Invoke($"cost rows: {rows.Count}");
        return rows;
    }

    // ---- bootstrap rank stability ---------------------------------------
    private static List<RankStabilityRow> RankStability(
        IReadOnlyDictionary<string, List<StudyPair>> byScenario, StudyOptions options, Action<string>? progress)
    {
        var pooled = byScenario.Values.SelectMany(p => p).ToList();
        var mechanisms = MechanismCatalog.All;
        var scores = mechanisms
            .Select(m => pooled.Select(p => m.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList())
            .ToList();
        var labels = pooled.Select(p => p.Positive).ToList();
        var truths = pooled.Select(p => p.Truth).ToList();

        var rows = new List<RankStabilityRow>();
        foreach (var metric in new[] { "auc", "spearman-with-truth" })
        {
            double Statistic(List<double> s, IEnumerable<int> indices)
            {
                var idx = indices.ToList();
                var selected = idx.Select(i => s[i]).ToList();
                if (metric == "auc")
                    return labels.Any(l => l) && labels.Any(l => !l)
                        ? EvaluationMetrics.RocAuc(selected, idx.Select(i => labels[i]).ToList())
                        : 0;
                return EvaluationMetrics.Spearman(selected, idx.Select(i => truths[i]).ToList());
            }

            var all = Enumerable.Range(0, pooled.Count).ToList();
            var full = mechanisms.Select((_, mi) => Statistic(scores[mi], all)).ToList();
            var random = new Random64(options.Seed + 200_000 + (metric == "auc" ? 0UL : 1UL));
            var taus = new List<double>();
            for (int r = 0; r < options.BootstrapResamples; r++)
            {
                var sample = new int[pooled.Count];
                for (int i = 0; i < sample.Length; i++) sample[i] = random.NextInt(pooled.Count);
                var boot = mechanisms.Select((_, mi) => Statistic(scores[mi], sample)).ToList();
                taus.Add(EvaluationMetrics.KendallTau(full, boot));
            }
            rows.Add(new RankStabilityRow(metric, options.BootstrapResamples, Stats.Median(taus), Stats.Quantile(taus, 0.05)));
        }
        progress?.Invoke($"rank stability rows: {rows.Count}");
        return rows;
    }

    // ---- parameter sensitivity ------------------------------------------
    private static List<SensitivityRow> Sensitivity(
        IReadOnlyDictionary<string, List<StudyPair>> byScenario, Action<string>? progress)
    {
        var pooled = byScenario.Values.SelectMany(p => p).ToList();
        var labels = pooled.Select(p => p.Positive).ToList();
        var truths = pooled.Select(p => p.Truth).ToList();
        var rows = new List<SensitivityRow>();
        foreach (var penalty in new[] { 0.02, 0.05, 0.1, 0.2, 0.5 })
            rows.Add(SensitivityRowFor(new UnbalancedOtMechanism { Penalty = penalty }, "penalty", penalty, pooled, labels, truths));
        foreach (var epsilon in new[] { 0.02, 0.05, 0.1, 0.2 })
        {
            rows.Add(SensitivityRowFor(new SinkhornMechanism { Epsilon = epsilon }, "epsilon", epsilon, pooled, labels, truths));
            rows.Add(SensitivityRowFor(new UnbalancedOtMechanism { Epsilon = epsilon }, "epsilon", epsilon, pooled, labels, truths));
        }
        foreach (var mass in new[] { 0.25, 0.5, 0.75 })
            rows.Add(SensitivityRowFor(new PartialOtMechanism { TransportedMass = mass }, "transported-mass", mass, pooled, labels, truths));
        foreach (var penalty in new[] { 0.1, 0.2, 0.3, 0.5 })
            rows.Add(SensitivityRowFor(new PartialOtMechanism { UnmatchedPenalty = penalty }, "unmatched-penalty", penalty, pooled, labels, truths));
        progress?.Invoke($"sensitivity rows: {rows.Count}");
        return rows;
    }

    private static SensitivityRow SensitivityRowFor(
        ISimilarityMechanism mechanism, string parameter, double value,
        List<StudyPair> pooled, List<bool> labels, List<double> truths)
    {
        var scores = pooled.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList();
        var auc = labels.Any(l => l) && labels.Any(l => !l)
            ? EvaluationMetrics.RocAuc(scores, labels) : 0;
        var rho = truths.Distinct().Count() > 1
            ? EvaluationMetrics.Spearman(scores, truths) : 0;
        return new SensitivityRow(
            mechanism.Name, parameter, value, auc, rho,
            EdgeCaseStudy.OneMatchingNarrativeScore(mechanism),
            EdgeCaseStudy.BroadVsDistinctScore(mechanism));
    }

    private static NarrativeSet RandomSet(Random64 rng, int clusters)
    {
        var list = new List<NarrativeCluster>();
        for (int i = 0; i < clusters; i++)
        {
            var v = new double[64];
            for (int d = 0; d < v.Length; d++) v[d] = rng.NextGaussian();
            list.Add(new NarrativeCluster(v, rng.NextInt(5) + 1));
        }
        return new NarrativeSet("random", list);
    }
}
