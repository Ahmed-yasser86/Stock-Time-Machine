namespace StockTimeMachine.Evaluation;

// Real-corpus diagnostics on the read-only embedding export. There is no
// narrative ground truth in this corpus, so nothing here is an accuracy
// oracle: half-company pairs measure identity discrimination (a weak proxy),
// subsampling measures stability, and capped cross-company pairs measure the
// rotation null. Every table entry says which representation it used.
public static class RealDataStudy
{
    private const int CalibrationClusterCap = 12;

    public static (CorpusSummary Summary, List<RealRow> Rows) Run(
        StudyOptions options, Action<string>? progress)
    {
        var path = Path.Combine(options.CorpusDir!, "embeddings.txt");
        var articles = Corpus.ReadEmbeddings(path);
        var companies = Corpus.BuildCompanies(articles);
        var nearDuplicates = Corpus.CountNearDuplicates(articles);
        var summary = new CorpusSummary(
            articles.Count,
            companies.Count,
            nearDuplicates,
            companies.Select(c => $"{c.Label}:{c.Clusters.Count}").ToList());
        progress?.Invoke($"real corpus: {articles.Count} articles, {companies.Count} symbols, {nearDuplicates} cross-symbol near-duplicates");

        var rows = new List<RealRow>();
        rows.AddRange(Diagnostics(articles, "", options, includeStability: true, progress));
        var centered = Corpus.Center(articles);
        rows.AddRange(Diagnostics(centered, "-centered", options, includeStability: false, progress));
        return (summary, rows);
    }

    private static List<RealRow> Diagnostics(
        IReadOnlyList<CorpusArticle> articles, string suffix, StudyOptions options,
        bool includeStability, Action<string>? progress)
    {
        var rows = new List<RealRow>();
        var companies = Corpus.BuildCompanies(articles);

        // ---- half-company discrimination (identity, not narrative) --------
        var halfPairs = Corpus.BuildHalfPairs(articles, options.RealHalfSplits, options.Seed);
        int mechanismIndex = 0;
        foreach (var mechanism in MechanismCatalog.All)
        {
            var scores = halfPairs.Select(p => mechanism.Compare(p.A, p.B, WeightScheme.Articles).Overall).ToList();
            var labels = halfPairs.Select(p => p.SameCompany).ToList();
            var auc = EvaluationMetrics.RocAuc(scores, labels);
            var indices = Enumerable.Range(0, halfPairs.Count).ToList();
            var (low, high) = EvaluationMetrics.BootstrapCi(
                indices,
                sample => EvaluationMetrics.RocAuc(
                    sample.Select(i => scores[i]).ToList(), sample.Select(i => labels[i]).ToList()),
                options.BootstrapResamples, 0.95, options.Seed + 120_000 + (ulong)mechanismIndex);
            var ap = EvaluationMetrics.AveragePrecision(scores, labels);
            rows.Add(new RealRow(mechanism.Name, "half-company-auc" + suffix, halfPairs.Count, auc, low, high));
            rows.Add(new RealRow(mechanism.Name, "half-company-ap" + suffix, halfPairs.Count, ap, 0, 0));
            mechanismIndex++;
        }

        // ---- cross-company score scale + stability under an 80% subsample -
        var subsampled = new List<CorpusArticle>();
        if (includeStability)
        {
            var rng = new Random64(options.Seed + 130_000);
            subsampled = articles.Where(_ => rng.NextDouble() < 0.8).ToList();
        }
        var subsampledCompanies = includeStability
            ? Corpus.BuildCompanies(subsampled).ToDictionary(c => c.Label, c => c)
            : new Dictionary<string, NarrativeSet>();
        mechanismIndex = 0;
        foreach (var mechanism in MechanismCatalog.All)
        {
            var baseline = new List<double>();
            for (int i = 0; i < companies.Count; i++)
                for (int j = i + 1; j < companies.Count; j++)
                    baseline.Add(mechanism.Compare(companies[i], companies[j], WeightScheme.Articles).Overall);
            rows.Add(new RealRow(
                mechanism.Name, "cross-company-median-score" + suffix,
                baseline.Count, Stats.Median(baseline), Stats.Quantile(baseline, 0.95), 0));

            if (includeStability)
            {
                var perturbed = new List<double>();
                for (int i = 0; i < companies.Count; i++)
                    for (int j = i + 1; j < companies.Count; j++)
                    {
                        if (!subsampledCompanies.TryGetValue(companies[i].Label, out var a) ||
                            !subsampledCompanies.TryGetValue(companies[j].Label, out var b)) continue;
                        perturbed.Add(mechanism.Compare(a, b, WeightScheme.Articles).Overall);
                    }
                rows.Add(new RealRow(
                    mechanism.Name, "subsample-spearman", baseline.Count,
                    EvaluationMetrics.Spearman(baseline, perturbed), 0, 0));
            }
            mechanismIndex++;
        }

        // ---- coarse label-permutation null on capped cross-company pairs --
        // A rotation null is invalid here: real embeddings lie on a structured
        // manifold, and rotating one company destroys that structure, so every
        // real pair looks extreme (measured median z in the tens to hundreds).
        // The null instead swaps in other companies as the counterpart, which
        // keeps the manifold, at the cost of only a handful of decoys.
        var capped = companies.Select(Cap).ToList();
        var calibrationPairs = new List<(NarrativeSet A, NarrativeSet B)>();
        for (int i = 0; i < capped.Count && calibrationPairs.Count < options.RealCalibrationPairs; i++)
            for (int j = i + 1; j < capped.Count && calibrationPairs.Count < options.RealCalibrationPairs; j++)
                calibrationPairs.Add((capped[i], capped[j]));

        var mechanisms = MechanismCatalog.All;
        var perMechanism = mechanisms.Select(_ => new List<CalibrationResult>()).ToList();
        for (int k = 0; k < calibrationPairs.Count; k++)
        {
            var (a, b) = calibrationPairs[k];
            // Decoys matched on cluster count: a much larger company would get
            // a better best-match for free.
            var decoys = capped
                .Where(c => c.Label != a.Label && c.Label != b.Label)
                .OrderBy(c => Math.Abs(c.Clusters.Count - b.Clusters.Count))
                .Take(5)
                .ToList();
            for (int mi = 0; mi < mechanisms.Count; mi++)
            {
                var mechanism = mechanisms[mi];
                var observed = mechanism.Compare(a, b, WeightScheme.Articles).Overall;
                var nullScores = decoys
                    .SelectMany(d => new[]
                    {
                        mechanism.Compare(a, d, WeightScheme.Articles).Overall,
                        mechanism.Compare(d, b, WeightScheme.Articles).Overall,
                    })
                    .ToList();
                perMechanism[mi].Add(NullCalibration.FromScores(observed, nullScores));
            }
        }
        for (int mi = 0; mi < mechanisms.Count; mi++)
        {
            var results = perMechanism[mi];
            var pValues = results.Select(r => r.PValue).ToList();
            var analytic = results.Select(r => r.AnalyticPValue).ToList();
            var zScores = results.Select(r => r.ZScore).ToList();
            var (ksDistance, ksPValue) = EvaluationMetrics.KsUniform(analytic);
            rows.Add(new RealRow(mechanisms[mi].Name, "decoy-null-median-z" + suffix, results.Count, Stats.Median(zScores), 0, 0));
            rows.Add(new RealRow(mechanisms[mi].Name, "decoy-null-ks-distance" + suffix, results.Count, ksDistance, ksPValue, 0));
            rows.Add(new RealRow(mechanisms[mi].Name, "decoy-null-fpr-at-5pct" + suffix, results.Count,
                EvaluationMetrics.FalsePositiveRate(pValues, 0.05), 0, 0));
        }

        // Rotation null, kept as a reproducible negative result: on real
        // embeddings it is anti-conservative because rotating one company
        // destroys the manifold structure the two companies share. The numbers
        // are produced here rather than quoted from an ad-hoc run.
        var rotationPerMechanism = mechanisms.Select(_ => new List<CalibrationResult>()).ToList();
        for (int k = 0; k < calibrationPairs.Count; k++)
        {
            var rotations = NullCalibration.Rotations(
                calibrationPairs[k].B, options.Permutations, options.Seed + (ulong)(600_000 + k));
            for (int mi = 0; mi < mechanisms.Count; mi++)
            {
                var observed = mechanisms[mi].Compare(calibrationPairs[k].A, calibrationPairs[k].B, WeightScheme.Articles).Overall;
                var nullScores = rotations
                    .Select(rotated => mechanisms[mi].Compare(calibrationPairs[k].A, rotated, WeightScheme.Articles).Overall)
                    .ToList();
                rotationPerMechanism[mi].Add(NullCalibration.FromScores(observed, nullScores));
            }
        }
        for (int mi = 0; mi < mechanisms.Count; mi++)
        {
            var results = rotationPerMechanism[mi];
            var analytic = results.Select(r => r.AnalyticPValue).ToList();
            var zScores = results.Select(r => r.ZScore).ToList();
            var (ksDistance, ksPValue) = EvaluationMetrics.KsUniform(analytic);
            rows.Add(new RealRow(mechanisms[mi].Name, "rotation-null-median-z" + suffix, results.Count, Stats.Median(zScores), 0, 0));
            rows.Add(new RealRow(mechanisms[mi].Name, "rotation-null-ks-distance" + suffix, results.Count, ksDistance, ksPValue, 0));
        }
        progress?.Invoke($"real diagnostics{suffix}: {rows.Count} rows");
        return rows;
    }

    // Keep the largest clusters: calibration is a diagnostic, and the full
    // 60-cluster sets make 99 rotations x 9 mechanisms too expensive for the
    // value it adds. Declared, not hidden.
    private static NarrativeSet Cap(NarrativeSet set)
    {
        if (set.Clusters.Count <= CalibrationClusterCap) return set;
        return set.WithClusters(set.Clusters
            .OrderByDescending(c => c.Count)
            .Take(CalibrationClusterCap)
            .ToList());
    }
}
