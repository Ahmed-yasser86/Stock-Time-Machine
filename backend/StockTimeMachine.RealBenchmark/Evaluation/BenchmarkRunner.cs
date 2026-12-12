using StockTimeMachine.Evaluation;

namespace StockTimeMachine.RealBenchmark;

public sealed record BenchmarkOptions(
    string ArtifactsDir,
    int BootstrapResamples = 500,
    ulong Seed = 20261211,
    bool IdentityDiagnostic = true);

// Evaluates every pooling mechanism against human-derived pair labels under
// identical conditions. Nothing here reads an embedding to decide a label.
public static class BenchmarkRunner
{
    private static readonly string[] Datasets = { SentiventLoader.DatasetName, SentifmLoader.DatasetName, EdtLoader.DatasetName };

    public static BenchmarkReport Run(BenchmarkOptions options, Action<string> log)
    {
        var dir = options.ArtifactsDir;
        var articles = Persistence.ReadJsonl<BenchArticle>(Path.Combine(dir, "articles.jsonl"));
        var units = Persistence.ReadJsonl<NarrativeUnit>(Path.Combine(dir, "units.jsonl"));
        var pairs = Persistence.ReadJsonl<GroundTruthPair>(Path.Combine(dir, "pairs.jsonl"));
        var store = new ArticleEmbeddingStore(Path.Combine(dir, "embeddings.tsv"));
        var embedding = Persistence.ReadJson<EmbeddingRunStats>(Path.Combine(dir, "embedding-run.json"))
            ?? new EmbeddingRunStats("unknown", "unknown", 0, 0, 0, 0, 0, 0, "");
        var unitById = units.ToDictionary(u => u.Id, StringComparer.Ordinal);
        var articleById = articles.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var mechanisms = MechanismCatalog.All.ToList();

        log($"loaded {articles.Count} articles, {units.Count} units, {pairs.Count} pairs, {store.Count} embeddings");
        var unitSets = units.ToDictionary(
            u => u.Id,
            u => SetBuilder.Build(u.Id, u.ArticleIds.Where(store.Contains).ToList(), store),
            StringComparer.Ordinal);

        var metrics = new List<MechanismMetric>();
        var categories = new List<CategoryScore>();
        foreach (var dataset in Datasets)
        {
            var datasetPairs = pairs.Where(p => unitById[p.UnitA].Dataset == dataset).ToList();
            foreach (var level in new[] { "unit-company", "unit-time", "unit-company-multi", "unit-time-multi" })
                metrics.AddRange(UnitMetrics(dataset, level, datasetPairs, unitById, unitSets, mechanisms, options, log));
            categories.AddRange(CategoryScores(dataset, datasetPairs, unitSets, mechanisms));
        }

        var companyPairs = CompanyPairs(units, store);
        var power = new List<PowerRow>();
        foreach (var dataset in Datasets)
        {
            var subset = companyPairs.Where(p => p.Dataset == dataset).ToList();
            foreach (var mechanism in mechanisms)
            {
                var test = subset.Where(p => p.Split == "test").ToList();
                var validation = subset.Where(p => p.Split == "validation").ToList();
                var scores = test.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList();
                var labels = test.Select(p => p.Positive).ToList();
                var grades = test.Select(p => p.Grade).ToList();
                var threshold = BestThreshold(
                    validation.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList(),
                    validation.Select(p => p.Positive).ToList());
                metrics.Add(MetricFor(mechanism.Name, dataset, "company", "test", "articles",
                    scores, labels, grades, threshold, options,
                    test.Select(p => p.CompanyA).ToList(), test.Select(p => p.CompanyB).ToList()));
                metrics.Add(MetricFor(mechanism.Name, dataset, "company", "all", "articles",
                    subset.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList(),
                    subset.Select(p => p.Positive).ToList(),
                    subset.Select(p => p.Grade).ToList(), threshold, options,
                    subset.Select(p => p.CompanyA).ToList(), subset.Select(p => p.CompanyB).ToList()));
            }
            power.AddRange(PowerAnalysisCompany(dataset, "company-test", subset.Where(p => p.Split == "test").ToList(), mechanisms, options));
            power.AddRange(PowerAnalysisCompany(dataset, "company-all", subset, mechanisms, options));
        }

        foreach (var dataset in Datasets)
        {
            var datasetPairs = pairs.Where(p => unitById[p.UnitA].Dataset == dataset).ToList();
            foreach (var level in new[] { "unit-company", "unit-time", "unit-company-multi", "unit-time-multi" })
                foreach (var split in new[] { "test", "all" })
                    power.AddRange(PowerAnalysis(dataset, level, split, datasetPairs, unitById, unitSets, mechanisms, options,
                        fullContrasts: level == "unit-company" && split == "all"));
        }

        var unitClustering = UnitClustering(units, unitSets, mechanisms);
        var articleClustering = ArticleClustering(articles, store);
        var duplicates = DuplicateSensitivity(pairs, unitById, unitSets, mechanisms);
        var weighting = WeightingSensitivity(pairs, unitById, unitSets, mechanisms);
        var weightingComparison = WeightingComparison(companyPairs, mechanisms, articles, store, options);
        var duplicateInjection = DuplicateInjection(companyPairs, mechanisms, articles, store, options.Seed);
        var bbmAblations = BbmAblationStudy(companyPairs, mechanisms, store, options);
        var stress = StressExperiments(pairs, unitById, unitSets, units, mechanisms, store, options.Seed);
        var identity = options.IdentityDiagnostic
            ? IdentityDiagnostics(articles, store, mechanisms)
            : new List<IdentityDiagnosticRow>();
        var jackknife = JackknifeCompany(companyPairs, mechanisms);
        var sizeControlled = SizeControlledCompany(companyPairs, mechanisms, store);
        var articleCountStrata = ArticleCountStrata(companyPairs, mechanisms);
        var labelSensitivity = LabelSensitivity(companyPairs, articleById, mechanisms);
        var temporal = TemporalAnalysis(companyPairs, mechanisms);
        var embeddingNoise = EmbeddingNoise(articles, store);
        var narrativeCategories = NarrativeCategoryAnalysis(companyPairs, articleById, mechanisms);

        var splits = SplitInventoryRows(units, pairs, unitById);
        var composition = Composition(articles);
        var notes = Notes(articles, units, pairs, companyPairs, embedding);
        log("evaluation complete");
        return new BenchmarkReport(
            DateTime.UtcNow.ToString("o"),
            options.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            embedding.Model,
            embedding.Revision,
            embedding.Chunks,
            embedding.Requests,
            embedding.CacheHits,
            embedding.EstimatedTokens,
            embedding.EstimatedUsd,
            embedding.Dimensions,
            embedding.BatchSize,
            articles.Count,
            units.Count,
            pairs.Count,
            splits,
            metrics,
            categories,
            unitClustering,
            articleClustering,
            duplicates,
            weighting,
            stress,
            power,
            identity,
            notes,
            composition,
            jackknife,
            sizeControlled,
            articleCountStrata,
            labelSensitivity,
            temporal,
            embeddingNoise,
            narrativeCategories,
            weightingComparison,
            duplicateInjection,
            bbmAblations);
    }

    // Composition that can explain a clustering result before any embedding is
    // involved: how many companies, how many articles each, how dense the event
    // annotations are, and how long the texts are.
    private static IReadOnlyList<CompositionRow> Composition(IReadOnlyList<BenchArticle> articles)
    {
        var rows = new List<CompositionRow>();
        foreach (var dataset in Datasets)
        {
            var list = articles.Where(a => a.Dataset == dataset).ToList();
            if (list.Count == 0) continue;
            var byCompany = list.GroupBy(a => a.Company).ToList();
            var perCompany = byCompany.Select(g => g.Count()).OrderBy(x => x).ToList();
            var middle = perCompany.Count / 2;
            var median = perCompany.Count % 2 == 1
                ? perCompany[middle]
                : (perCompany[middle - 1] + perCompany[middle]) / 2.0;
            rows.Add(new CompositionRow(
                dataset, list.Count, byCompany.Count,
                byCompany.Count(g => g.Count() == 1), median, perCompany.Max(),
                list.SelectMany(a => a.Types).Distinct(StringComparer.Ordinal).Count(),
                list.SelectMany(a => a.Subtypes).Distinct(StringComparer.Ordinal).Count(),
                list.Average(a => a.Events.Count),
                list.Average(a => a.Text.Length),
                list.Count(a => a.Date is not null)));
        }
        return rows;
    }

    private static IEnumerable<MechanismMetric> UnitMetrics(
        string dataset, string level, IReadOnlyList<GroundTruthPair> pairs,
        IReadOnlyDictionary<string, NarrativeUnit> unitById,
        IReadOnlyDictionary<string, NarrativeSet> unitSets, IReadOnlyList<ISimilarityMechanism> mechanisms,
        BenchmarkOptions options, Action<string> log)
    {
        var isTime = level.Contains("time", StringComparison.Ordinal);
        var isMulti = level.EndsWith("multi", StringComparison.Ordinal);
        string SplitOf(GroundTruthPair p) => isTime ? p.TimeSplit : p.CompanySplit;

        var relevant = pairs
            .Where(p => SplitOf(p) is "train" or "validation" or "test")
            .Where(p => !isTime || p.TimeSplit != "unavailable")
            .Where(p => p.Category != PairCategory.Duplicate)
            .Where(p => !unitSets[p.UnitA].IsEmpty && !unitSets[p.UnitB].IsEmpty)
            .Where(p => !isMulti || (unitById[p.UnitA].ArticleIds.Count >= 2 && unitById[p.UnitB].ArticleIds.Count >= 2))
            .ToList();
        var test = relevant.Where(p => SplitOf(p) == "test").ToList();
        var validation = relevant.Where(p => SplitOf(p) == "validation").ToList();
        log($"{dataset}/{level}: {test.Count} test pairs ({test.Count(p => p.IsPositive)} positive), {validation.Count} validation pairs");

        foreach (var mechanism in mechanisms)
        {
            var testScores = test.Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList();
            var testLabels = test.Select(p => p.IsPositive).ToList();
            var testGrades = test.Select(p => p.Grade).ToList();
            var threshold = BestThreshold(
                validation.Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList(),
                validation.Select(p => p.IsPositive).ToList());
            yield return MetricFor(mechanism.Name, dataset, level, "test", "articles",
                testScores, testLabels, testGrades, threshold, options,
                test.Select(p => unitById[p.UnitA].Company).ToList(),
                test.Select(p => unitById[p.UnitB].Company).ToList());

            // Descriptive all-pairs row: no model is fitted, and the threshold
            // still comes from validation, so this only tightens the CI.
            yield return MetricFor(mechanism.Name, dataset, level, "all", "articles",
                relevant.Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList(),
                relevant.Select(p => p.IsPositive).ToList(),
                relevant.Select(p => p.Grade).ToList(), threshold, options,
                relevant.Select(p => unitById[p.UnitA].Company).ToList(),
                relevant.Select(p => unitById[p.UnitB].Company).ToList());
        }
    }

    private static IEnumerable<CategoryScore> CategoryScores(
        string dataset, IReadOnlyList<GroundTruthPair> pairs,
        IReadOnlyDictionary<string, NarrativeSet> unitSets, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        foreach (var mechanism in mechanisms)
            foreach (var group in pairs.GroupBy(p => p.Category).OrderBy(g => g.Key))
            {
                var scores = group
                    .Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles))
                    .OrderBy(s => s)
                    .ToList();
                yield return new CategoryScore(mechanism.Name, dataset, group.Key, scores.Count,
                    scores.Count == 0 ? 0 : scores.Average(), Median(scores));
            }
    }

    private static List<CompanyPair> CompanyPairs(IReadOnlyList<NarrativeUnit> units, ArticleEmbeddingStore store)
    {
        var companies = units
            .GroupBy(u => (u.Dataset, u.Company))
            .Select(g =>
            {
                var articleIds = g.SelectMany(u => u.ArticleIds).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
                return new
                {
                    g.Key.Dataset,
                    g.Key.Company,
                    Set = SetBuilder.Build(g.Key.Dataset + ":" + g.Key.Company, articleIds, store),
                    Subtypes = g.SelectMany(u => u.Subtypes).Distinct(StringComparer.Ordinal).ToList(),
                    Polarities = g.SelectMany(u => u.Polarities).Distinct(StringComparer.Ordinal).ToList(),
                    Fold = g.Select(u => u.CompanyFold).GroupBy(f => f).OrderByDescending(x => x.Count()).First().Key,
                    ArticleCount = articleIds.Count,
                    ArticleIds = articleIds,
                    MedianYear = MedianYear(g.Select(u => u.TimeBucket).Where(t => t is not null).Select(t => int.Parse(t![..4], System.Globalization.CultureInfo.InvariantCulture)).ToList()),
                };
            })
            // A one-article company is a single cluster: every pooling
            // mechanism collapses to cosine, so it cannot inform the comparison.
            .Where(c => !c.Set.IsEmpty && c.ArticleCount >= 2)
            .OrderBy(c => c.Dataset, StringComparer.Ordinal)
            .ThenBy(c => c.Company, StringComparer.Ordinal)
            .ToList();

        var pairs = new List<CompanyPair>();
        foreach (var dataset in Datasets)
        {
            var list = companies.Where(c => c.Dataset == dataset).ToList();
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var a = list[i];
                    var b = list[j];
                    var subtype = PairSampler.Jaccard(a.Subtypes, b.Subtypes);
                    var polarity = PairSampler.Jaccard(a.Polarities, b.Polarities);
                    var grade = 0.7 * subtype + 0.3 * polarity;
                    pairs.Add(new CompanyPair(dataset, a.Company, b.Company, a.Set, b.Set,
                        subtype >= 0.5, grade, UnitBuilder.PairSplit(a.Fold, b.Fold),
                        a.ArticleCount, b.ArticleCount, a.ArticleIds, b.ArticleIds, a.MedianYear, b.MedianYear));
                }
        }

        // Keep every company pair in validation/test, cap the large train pool.
        return pairs
            .GroupBy(p => (p.Dataset, p.Split, p.Positive))
            .SelectMany(g => g
                .OrderBy(p => UnitBuilder.Hash8(p.A.Label + "|" + p.B.Label), StringComparer.Ordinal)
                .Take(g.Key.Split == "train" ? 250 : 400))
            .ToList();
    }

    private sealed record CompanyPair(
        string Dataset, string CompanyA, string CompanyB, NarrativeSet A, NarrativeSet B,
        bool Positive, double Grade, string Split,
        int ArticleCountA = 0, int ArticleCountB = 0,
        IReadOnlyList<string>? ArticleIdsA = null, IReadOnlyList<string>? ArticleIdsB = null,
        int? MedianYearA = null, int? MedianYearB = null);

    private static MechanismMetric MetricFor(
        string mechanism, string dataset, string level, string split, string weighting,
        IReadOnlyList<double> scores, IReadOnlyList<bool> labels, IReadOnlyList<double> grades,
        double threshold, BenchmarkOptions options,
        IReadOnlyList<string>? clusterA = null, IReadOnlyList<string>? clusterB = null)
    {
        bool bothClasses = labels.Any(l => l) && labels.Any(l => !l);
        double auc = bothClasses ? EvaluationMetrics.RocAuc(scores, labels) : double.NaN;
        double low = double.NaN, high = double.NaN;
        if (bothClasses)
        {
            if (clusterA is not null && clusterB is not null)
            {
                (low, high) = ClusterBootstrapCi(
                    clusterA, clusterB, scores, labels,
                    options.BootstrapResamples, 0.95,
                    options.Seed + UnitBuilder.Seed64(dataset + "|" + level + "|" + split));
            }
            else
            {
                var indices = Enumerable.Range(0, scores.Count).ToList();
                var (l, h) = EvaluationMetrics.BootstrapCi(
                    indices,
                    sample => EvaluationMetrics.RocAuc(
                        sample.Select(i => scores[i]).ToList(), sample.Select(i => labels[i]).ToList()),
                    options.BootstrapResamples, 0.95,
                    options.Seed + UnitBuilder.Seed64(dataset + "|" + level));
                low = l;
                high = h;
            }
        }
        var (precision, recall, f1) = Prf(scores, labels, threshold);
        var clusters = clusterA is null || clusterB is null
            ? 0
            : clusterA.Concat(clusterB).Distinct(StringComparer.Ordinal).Count();
        return new MechanismMetric(
            mechanism, dataset, level, split, weighting, scores.Count, labels.Count(l => l),
            auc, low, high,
            labels.Any(l => l) ? EvaluationMetrics.AveragePrecision(scores, labels) : double.NaN,
            grades.Distinct().Count() > 1 ? EvaluationMetrics.Spearman(scores, grades) : double.NaN,
            threshold, precision, recall, f1,
            clusters, clusters);
    }

    // Cluster bootstrap over companies: companies are resampled with
    // replacement and a pair is included when both of its companies are
    // present. Pairs sharing a company are not independent, so resampling
    // pairs would understate the uncertainty of company-level estimates.
    public static (double Low, double High) ClusterBootstrapCi(
        IReadOnlyList<string> clusterA, IReadOnlyList<string> clusterB,
        IReadOnlyList<double> scores, IReadOnlyList<bool> labels,
        int resamples, double confidence, ulong seed)
    {
        if (clusterA.Count != scores.Count || clusterB.Count != scores.Count) throw new ArgumentException("cluster ids differ in length");
        var clusters = clusterA.Concat(clusterB).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (clusters.Count < 3) return (double.NaN, double.NaN);
        var random = new Random64(seed);
        var values = new List<double>(resamples);
        var sample = new string[clusters.Count];
        for (int r = 0; r < resamples; r++)
        {
            for (int i = 0; i < sample.Length; i++) sample[i] = clusters[random.NextInt(clusters.Count)];
            var present = sample.ToHashSet(StringComparer.Ordinal);
            var selected = Enumerable.Range(0, scores.Count)
                .Where(i => present.Contains(clusterA[i]) && present.Contains(clusterB[i]))
                .ToList();
            var sampledLabels = selected.Select(i => labels[i]).ToList();
            if (!sampledLabels.Any(l => l) || !sampledLabels.Any(l => !l)) continue;
            values.Add(EvaluationMetrics.RocAuc(selected.Select(i => scores[i]).ToList(), sampledLabels));
        }
        if (values.Count < Math.Max(20, resamples / 4)) return (double.NaN, double.NaN);
        var alpha = (1 - confidence) / 2;
        return (Quantile(values, alpha), Quantile(values, 1 - alpha));
    }

    private static double Quantile(IReadOnlyList<double> values, double q)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        if (sorted.Length == 0) return double.NaN;
        var position = q * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return lower == upper ? sorted[lower] : sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }

    public static double Score(ISimilarityMechanism mechanism, NarrativeSet a, NarrativeSet b, WeightScheme scheme) =>
        a.IsEmpty || b.IsEmpty ? 0 : mechanism.Compare(a, b, scheme).Overall;

    public static double BestThreshold(IReadOnlyList<double> scores, IReadOnlyList<bool> labels)
    {
        if (labels.Count == 0 || !labels.Any(l => l) || labels.All(l => l)) return 0.5;
        double best = 0.5, bestF1 = double.NegativeInfinity;
        foreach (var threshold in scores.Distinct().OrderByDescending(s => s))
        {
            var (_, _, f1) = Prf(scores, labels, threshold);
            if (f1 > bestF1)
            {
                bestF1 = f1;
                best = threshold;
            }
        }
        return best;
    }

    public static (double Precision, double Recall, double F1) Prf(
        IReadOnlyList<double> scores, IReadOnlyList<bool> labels, double threshold)
    {
        int tp = 0, fp = 0, fn = 0;
        for (int i = 0; i < scores.Count; i++)
        {
            var predicted = scores[i] >= threshold;
            if (predicted && labels[i]) tp++;
            else if (predicted) fp++;
            else if (labels[i]) fn++;
        }
        var precision = tp + fp == 0 ? 0 : tp / (double)(tp + fp);
        var recall = tp + fn == 0 ? 0 : tp / (double)(tp + fn);
        var f1 = precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall);
        return (precision, recall, f1);
    }

    // Every mechanism compared in paired company-cluster bootstrap. The order
    // is fixed so the contrast labels do not depend on catalog order.
    private static readonly string[] PrimaryMechanisms =
    {
        "mean-pool", "bidirectional-best-match", "hybrid-refinement", "weighted-jaccard",
    };

    // Paired bootstrap standard error of the AUC difference. With a two-sided
    // 5% test and 80% power the minimum detectable difference is about
    // (1.96 + 0.84) * SE = 2.8 * SE. This is an AUC-only statement; F1 power is
    // lower because it also depends on the chosen threshold.
    private static IReadOnlyList<PowerRow> PowerAnalysis(
        string dataset, string level, string split, IReadOnlyList<GroundTruthPair> pairs,
        IReadOnlyDictionary<string, NarrativeUnit> unitById,
        IReadOnlyDictionary<string, NarrativeSet> unitSets, IReadOnlyList<ISimilarityMechanism> mechanisms,
        BenchmarkOptions options, bool fullContrasts)
    {
        var isTime = level.Contains("time", StringComparison.Ordinal);
        var isMulti = level.EndsWith("multi", StringComparison.Ordinal);
        var relevant = pairs
            .Where(p => split == "all" || (isTime ? p.TimeSplit : p.CompanySplit) == "test")
            .Where(p => !isTime || p.TimeSplit != "unavailable")
            .Where(p => p.Category != PairCategory.Duplicate)
            .Where(p => !unitSets[p.UnitA].IsEmpty && !unitSets[p.UnitB].IsEmpty)
            .Where(p => !isMulti || (unitById[p.UnitA].ArticleIds.Count >= 2 && unitById[p.UnitB].ArticleIds.Count >= 2))
            .ToList();
        var labels = relevant.Select(p => p.IsPositive).ToList();
        if (relevant.Count < 5 || !labels.Any(l => l) || !labels.Any(l => !l))
            return Array.Empty<PowerRow>();
        var names = fullContrasts
            ? PrimaryMechanisms
            : new[] { "bidirectional-best-match", "mean-pool" };
        var scores = names
            .Select(name => mechanisms.FirstOrDefault(m => m.Name == name))
            .Where(m => m is not null)
            .ToDictionary(m => m!.Name, m => relevant.Select(p => Score(m!, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList());
        return PairedPower(dataset, level + "-" + split, labels, scores,
            relevant.Select(p => unitById[p.UnitA].Company).ToList(),
            relevant.Select(p => unitById[p.UnitB].Company).ToList(),
            options, 700_000);
    }

    private static IReadOnlyList<PowerRow> PowerAnalysisCompany(
        string dataset, string label, IReadOnlyList<CompanyPair> subset,
        IReadOnlyList<ISimilarityMechanism> mechanisms, BenchmarkOptions options)
    {
        var labels = subset.Select(p => p.Positive).ToList();
        if (subset.Count < 5 || !labels.Any(l => l) || !labels.Any(l => !l))
            return Array.Empty<PowerRow>();
        var scores = PrimaryMechanisms
            .Select(name => mechanisms.FirstOrDefault(m => m.Name == name))
            .Where(m => m is not null)
            .ToDictionary(m => m!.Name, m => subset.Select(p => Score(m!, p.A, p.B, WeightScheme.Articles)).ToList());
        return PairedPower(dataset, label, labels, scores,
            subset.Select(p => p.CompanyA).ToList(), subset.Select(p => p.CompanyB).ToList(),
            options, 800_000);
    }

    // Paired company-cluster bootstrap for every pair of the mechanisms in
    // `scores`. Each company is resampled once and a pair enters the resample
    // only when both of its companies are present, so pairs that share a
    // company are never treated as independent. One draw scores every
    // mechanism on the same resampled pairs, which keeps the differences paired.
    private static IReadOnlyList<PowerRow> PairedPower(
        string dataset, string level, IReadOnlyList<bool> labels,
        IReadOnlyDictionary<string, List<double>> scores,
        IReadOnlyList<string> clusterA, IReadOnlyList<string> clusterB,
        BenchmarkOptions options, int salt)
    {
        var names = scores.Keys.OrderBy(n => n, StringComparer.Ordinal).ToList();
        if (names.Count < 2 || labels.Count < 5) return Array.Empty<PowerRow>();
        var index = names.Select((n, i) => (n, i)).ToDictionary(t => t.n, t => t.i, StringComparer.Ordinal);
        var contrasts = new List<(string A, string B, int IA, int IB)>();
        for (int i = 0; i < names.Count; i++)
            for (int j = i + 1; j < names.Count; j++)
                contrasts.Add((names[i], names[j], i, j));
        var companies = clusterA.Concat(clusterB).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (companies.Count < 3) return Array.Empty<PowerRow>();
        var random = new Random64(options.Seed + (ulong)salt + UnitBuilder.Seed64(dataset + "|" + level + "|" + string.Join(",", names)));
        var diffs = contrasts.Select(_ => new List<double>(options.BootstrapResamples)).ToList();
        var sample = new string[companies.Count];
        var aucs = new double[names.Count];
        for (int r = 0; r < options.BootstrapResamples; r++)
        {
            for (int i = 0; i < sample.Length; i++) sample[i] = companies[random.NextInt(companies.Count)];
            var present = sample.ToHashSet(StringComparer.Ordinal);
            var selected = Enumerable.Range(0, labels.Count)
                .Where(i => present.Contains(clusterA[i]) && present.Contains(clusterB[i]))
                .ToList();
            var sampledLabels = selected.Select(i => labels[i]).ToList();
            if (!sampledLabels.Any(l => l) || sampledLabels.All(l => l)) continue;
            for (int k = 0; k < names.Count; k++)
                aucs[k] = EvaluationMetrics.RocAuc(selected.Select(i => scores[names[k]][i]).ToList(), sampledLabels);
            for (int c = 0; c < contrasts.Count; c++)
                diffs[c].Add(aucs[contrasts[c].IA] - aucs[contrasts[c].IB]);
        }
        var rows = new List<PowerRow>();
        for (int c = 0; c < contrasts.Count; c++)
        {
            var (a, b, _, _) = contrasts[c];
            var aucA = EvaluationMetrics.RocAuc(scores[a], labels);
            var aucB = EvaluationMetrics.RocAuc(scores[b], labels);
            var usable = diffs[c];
            var mean = usable.Count == 0 ? double.NaN : usable.Average();
            // All-zero paired differences carry no variance information; a
            // zero SE would falsely read as infinite power.
            var se = usable.Count < 2 || usable.All(d => d == 0)
                ? double.NaN
                : Math.Sqrt(usable.Sum(d => (d - mean) * (d - mean)) / (usable.Count - 1));
            var low = usable.Count == 0 ? double.NaN : Quantile(usable, 0.025);
            var high = usable.Count == 0 ? double.NaN : Quantile(usable, 0.975);
            rows.Add(new PowerRow(dataset, level, $"{a}-vs-{b}", labels.Count, aucA, aucB, aucA - aucB, se, 2.8 * se,
                low, high, usable.Count > 0 && (low > 0 || high < 0), companies.Count, usable.Count,
                aucB == 0 ? double.NaN : (aucA - aucB) / aucB));
        }
        return rows;
    }

    private static IReadOnlyList<ClusteringRow> UnitClustering(
        IReadOnlyList<NarrativeUnit> units, IReadOnlyDictionary<string, NarrativeSet> unitSets,
        IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var rows = new List<ClusteringRow>();
        foreach (var dataset in Datasets)
        {
            var list = units
                .Where(u => u.Dataset == dataset && u.Types.Count > 0 && !unitSets[u.Id].IsEmpty)
                .OrderBy(u => u.Id, StringComparer.Ordinal)
                .ToList();
            if (list.Count < 3) continue;
            foreach (var (referenceName, selector) in new (string, Func<NarrativeUnit, string>)[]
                     {
                         ("primary-event-type", u => u.Types[0]),
                         ("company", u => u.Company),
                     })
            {
                var references = list.Select(selector).ToList();
                var referenceIndex = references.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
                    .Select((x, i) => (x, i)).ToDictionary(t => t.x, t => t.i, StringComparer.Ordinal);
                var reference = references.Select(r => referenceIndex[r]).ToList();
                foreach (var mechanism in mechanisms)
                {
                    var similarity = new double[list.Count, list.Count];
                    for (int i = 0; i < list.Count; i++)
                        for (int j = i + 1; j < list.Count; j++)
                            similarity[i, j] = similarity[j, i] = Score(mechanism, unitSets[list[i].Id], unitSets[list[j].Id], WeightScheme.Articles);
                    var predicted = ClusteringMetrics.AverageLinkageToK(similarity, referenceIndex.Count).ToList();
                    rows.Add(new ClusteringRow(mechanism.Name, dataset, referenceName, list.Count,
                        referenceIndex.Count,
                        StructuralInvariance.AdjustedRandIndex(reference, predicted),
                        ClusteringMetrics.NormalizedMutualInformation(reference, predicted)));
                }
            }
        }
        return rows;
    }

    private static IReadOnlyList<ArticleClusteringRow> ArticleClustering(
        IReadOnlyList<BenchArticle> articles, ArticleEmbeddingStore store)
    {
        var rows = new List<ArticleClusteringRow>();
        foreach (var dataset in Datasets)
        {
            var list = articles
                .Where(a => a.Dataset == dataset && store.Contains(a.Id) && a.Events.Count > 0)
                .OrderBy(a => a.Id, StringComparer.Ordinal)
                .ToList();
            if (list.Count < 3) continue;
            var vectors = list.Select(a => store[a.Id]).ToList();
            var clusters = EmbeddingClustering.Cluster(vectors);
            var predicted = new int[list.Count];
            for (int c = 0; c < clusters.Count; c++)
                foreach (var index in clusters[c]) predicted[index] = c;
            foreach (var (name, referenceText) in new[]
                     {
                         ("event-signature", (Func<BenchArticle, string>)(a => string.Join("+", a.Subtypes))),
                         ("company", a => a.Company),
                     })
            {
                var raw = list.Select(referenceText).ToList();
                var index = raw.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
                    .Select((x, i) => (x, i)).ToDictionary(t => t.x, t => t.i, StringComparer.Ordinal);
                var reference = raw.Select(r => index[r]).ToList();
                rows.Add(new ArticleClusteringRow(dataset, name, list.Count, clusters.Count, index.Count,
                    StructuralInvariance.AdjustedRandIndex(reference, predicted.ToList()),
                    ClusteringMetrics.NormalizedMutualInformation(reference, predicted.ToList())));
            }
        }
        return rows;
    }

    private static IReadOnlyList<DuplicateRow> DuplicateSensitivity(
        IReadOnlyList<GroundTruthPair> pairs, IReadOnlyDictionary<string, NarrativeUnit> unitById,
        IReadOnlyDictionary<string, NarrativeSet> unitSets, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var rows = new List<DuplicateRow>();
        foreach (var dataset in Datasets)
        {
            var list = pairs.Where(p => unitById[p.UnitA].Dataset == dataset).ToList();
            foreach (var mechanism in mechanisms)
            {
                var allScores = list.Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList();
                var allLabels = list.Select(p => p.IsPositive || p.Category == PairCategory.Duplicate).ToList();
                var without = Enumerable.Range(0, list.Count).Where(i => list[i].Category != PairCategory.Duplicate).ToList();
                var withoutScores = without.Select(i => allScores[i]).ToList();
                var withoutLabels = without.Select(i => allLabels[i]).ToList();
                var aucAll = allLabels.Any(l => l) && allLabels.Any(l => !l) ? EvaluationMetrics.RocAuc(allScores, allLabels) : double.NaN;
                var aucWithout = withoutLabels.Any(l => l) && withoutLabels.Any(l => !l)
                    ? EvaluationMetrics.RocAuc(withoutScores, withoutLabels) : double.NaN;
                var duplicateScores = Enumerable.Range(0, list.Count).Where(i => list[i].Category == PairCategory.Duplicate)
                    .Select(i => allScores[i]).ToList();
                var equivalent = Enumerable.Range(0, list.Count)
                    .Where(i => list[i].Category == PairCategory.Equivalent)
                    .Select(i => allScores[i]).ToList();
                rows.Add(new DuplicateRow(mechanism.Name, dataset, aucAll, aucWithout,
                    aucWithout - aucAll, duplicateScores.Count,
                    duplicateScores.Count == 0 ? double.NaN : duplicateScores.Average(),
                    equivalent.Count == 0 ? double.NaN : equivalent.Average()));
            }
        }
        return rows;
    }

    private static IReadOnlyList<WeightingRow> WeightingSensitivity(
        IReadOnlyList<GroundTruthPair> pairs, IReadOnlyDictionary<string, NarrativeUnit> unitById,
        IReadOnlyDictionary<string, NarrativeSet> unitSets, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var bbm = mechanisms.First(m => m.Name == "bidirectional-best-match");
        var rows = new List<WeightingRow>();
        foreach (var dataset in Datasets)
        {
            var list = pairs.Where(p => unitById[p.UnitA].Dataset == dataset && p.Category != PairCategory.Duplicate).ToList();
            var articles = list.Select(p => Score(bbm, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList();
            var sqrt = list.Select(p => Score(bbm, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.SqrtArticles)).ToList();
            var labels = list.Select(p => p.IsPositive).ToList();
            var aucArticles = labels.Any(l => l) && labels.Any(l => !l) ? EvaluationMetrics.RocAuc(articles, labels) : double.NaN;
            var aucSqrt = labels.Any(l => l) && labels.Any(l => !l) ? EvaluationMetrics.RocAuc(sqrt, labels) : double.NaN;
            rows.Add(new WeightingRow(bbm.Name, dataset,
                EvaluationMetrics.Spearman(articles, sqrt), aucArticles, aucSqrt, aucSqrt - aucArticles));
        }
        return rows;
    }

    // Company-level weighting evidence for BBM. Articles is the production
    // weight (cluster article count); SqrtArticles compresses repeated
    // (duplicate) mass; Equal ignores size entirely. Intervals resample
    // companies, and the AUC differences are paired on the same resample.
    private static IReadOnlyList<WeightingComparisonRow> WeightingComparison(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms,
        IReadOnlyList<BenchArticle> articles, ArticleEmbeddingStore store, BenchmarkOptions options)
    {
        var bbm = mechanisms.First(m => m.Name == "bidirectional-best-match");
        var duplicates = DuplicateIndex.Build(articles);
        var articlesPerGroup = duplicates.Groups.ToDictionary(g => g.Key, g => g.Count());
        int DuplicateArticles(IReadOnlyList<string>? ids) =>
            ids is null ? 0 : ids.Count(id => duplicates.GroupOf(id) >= 0 && articlesPerGroup[duplicates.GroupOf(id)] > 1);
        var rows = new List<WeightingComparisonRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            var scopes = new (string Name, List<CompanyPair> Items)[]
            {
                ("company-all", list),
                ("duplicate-touching", list.Where(p => DuplicateArticles(p.ArticleIdsA) > 0 || DuplicateArticles(p.ArticleIdsB) > 0).ToList()),
                ("unequal-volume", list.Where(p =>
                {
                    var low = Math.Max(1, Math.Min(p.ArticleCountA, p.ArticleCountB));
                    var high = Math.Max(p.ArticleCountA, p.ArticleCountB);
                    return high / (double)low > 3;
                }).ToList()),
            };
            foreach (var (scope, items) in scopes)
            {
                var labels = items.Select(p => p.Positive).ToList();
                if (items.Count < 5 || !labels.Any(l => l) || labels.All(l => l)) continue;
                var clusterA = items.Select(p => p.CompanyA).ToList();
                var clusterB = items.Select(p => p.CompanyB).ToList();
                var clusters = clusterA.Concat(clusterB).Distinct(StringComparer.Ordinal).Count();
                var byScheme = new Dictionary<WeightScheme, List<double>>
                {
                    [WeightScheme.Articles] = items.Select(p => Score(bbm, p.A, p.B, WeightScheme.Articles)).ToList(),
                    [WeightScheme.SqrtArticles] = items.Select(p => Score(bbm, p.A, p.B, WeightScheme.SqrtArticles)).ToList(),
                    [WeightScheme.Equal] = items.Select(p => Score(bbm, p.A, p.B, WeightScheme.Equal)).ToList(),
                };
                var seed = options.Seed + UnitBuilder.Seed64(dataset + "|weighting|" + scope);
                (double Low, double High) Ci(WeightScheme scheme) => ClusterBootstrapCi(
                    clusterA, clusterB, byScheme[scheme], labels, options.BootstrapResamples, 0.95, seed + (ulong)scheme);
                var articlesCi = Ci(WeightScheme.Articles);
                var sqrtCi = Ci(WeightScheme.SqrtArticles);
                var equalCi = Ci(WeightScheme.Equal);
                var sqrtDelta = ClusterBootstrapDeltaCi(
                    clusterA, clusterB, byScheme[WeightScheme.SqrtArticles], byScheme[WeightScheme.Articles],
                    labels, options.BootstrapResamples, 0.95, seed + 101);
                var equalDelta = ClusterBootstrapDeltaCi(
                    clusterA, clusterB, byScheme[WeightScheme.Equal], byScheme[WeightScheme.Articles],
                    labels, options.BootstrapResamples, 0.95, seed + 202);
                var aucArticles = EvaluationMetrics.RocAuc(byScheme[WeightScheme.Articles], labels);
                var aucSqrt = EvaluationMetrics.RocAuc(byScheme[WeightScheme.SqrtArticles], labels);
                var aucEqual = EvaluationMetrics.RocAuc(byScheme[WeightScheme.Equal], labels);
                rows.Add(new WeightingComparisonRow(
                    dataset, scope, items.Count, labels.Count(l => l), clusters,
                    aucArticles, articlesCi.Low, articlesCi.High,
                    aucSqrt, sqrtCi.Low, sqrtCi.High,
                    aucEqual, equalCi.Low, equalCi.High,
                    sqrtDelta.Mean, sqrtDelta.Low, sqrtDelta.High, sqrtDelta.Low > 0 || sqrtDelta.High < 0,
                    equalDelta.Mean, equalDelta.Low, equalDelta.High, equalDelta.Low > 0 || equalDelta.High < 0,
                    EvaluationMetrics.Spearman(byScheme[WeightScheme.Articles], byScheme[WeightScheme.SqrtArticles]),
                    EvaluationMetrics.Spearman(byScheme[WeightScheme.Articles], byScheme[WeightScheme.Equal])));
            }
        }
        return rows;
    }

    // Paired company-cluster bootstrap for the AUC difference of two scorings
    // of the same pairs. One resample scores both schemes on the same pairs.
    internal static (double Low, double High, double Mean) ClusterBootstrapDeltaCi(
        IReadOnlyList<string> clusterA, IReadOnlyList<string> clusterB,
        IReadOnlyList<double> scoresA, IReadOnlyList<double> scoresB, IReadOnlyList<bool> labels,
        int resamples, double confidence, ulong seed)
    {
        var clusters = clusterA.Concat(clusterB).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (clusters.Count < 3) return (double.NaN, double.NaN, double.NaN);
        var random = new Random64(seed);
        var values = new List<double>(resamples);
        var sample = new string[clusters.Count];
        for (int r = 0; r < resamples; r++)
        {
            for (int i = 0; i < sample.Length; i++) sample[i] = clusters[random.NextInt(clusters.Count)];
            var present = sample.ToHashSet(StringComparer.Ordinal);
            var selected = Enumerable.Range(0, labels.Count)
                .Where(i => present.Contains(clusterA[i]) && present.Contains(clusterB[i]))
                .ToList();
            var sampledLabels = selected.Select(i => labels[i]).ToList();
            if (!sampledLabels.Any(l => l) || !sampledLabels.Any(l => !l)) continue;
            values.Add(
                EvaluationMetrics.RocAuc(selected.Select(i => scoresA[i]).ToList(), sampledLabels)
                - EvaluationMetrics.RocAuc(selected.Select(i => scoresB[i]).ToList(), sampledLabels));
        }
        if (values.Count < Math.Max(20, resamples / 4)) return (double.NaN, double.NaN, double.NaN);
        var alpha = (1 - confidence) / 2;
        return (Quantile(values, alpha), Quantile(values, 1 - alpha), values.Average());
    }

    // Duplicate stress on the company sets:
    //  - injected: the largest narrative of one side is repeated, which is the
    //    shape of wire-copy inflation (one story many rows);
    //  - real: the company set built from all article ids vs one representative
    //    per text-duplicate group.
    // Reported per weight scheme so the decision is a measured comparison.
    private static IReadOnlyList<DuplicateInjectionRow> DuplicateInjection(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms,
        IReadOnlyList<BenchArticle> articles, ArticleEmbeddingStore store, ulong seed)
    {
        var bbm = mechanisms.First(m => m.Name == "bidirectional-best-match");
        var duplicates = DuplicateIndex.Build(articles);
        var schemes = new[] { WeightScheme.Articles, WeightScheme.SqrtArticles, WeightScheme.Equal };
        var rows = new List<DuplicateInjectionRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).Take(300).ToList();
            if (list.Count < 5) continue;
            var labels = list.Select(p => p.Positive).ToList();
            if (!labels.Any(l => l) || labels.All(l => l)) continue;
            foreach (var scheme in schemes)
            {
                var baseline = list.Select(p => Score(bbm, p.A, p.B, scheme)).ToList();
                var merged = list.Select(p => Score(bbm, InflateLargestNarrative(p.A, separate: false), p.B, scheme)).ToList();
                rows.Add(InflationRow(dataset, scheme.ToString(), "injected-merged-duplicates", list, labels, baseline, merged));
                var separateInjection = list.Select(p => Score(bbm, InflateLargestNarrative(p.A, separate: true), p.B, scheme)).ToList();
                rows.Add(InflationRow(dataset, scheme.ToString(), "injected-separate-duplicates", list, labels, baseline, separateInjection));

                var raw = list.Select(p => Score(bbm, p.A, p.B, scheme)).ToList();
                var deduped = list.Select(p => Score(bbm,
                    SetBuilder.Build(p.CompanyA + "#dedup", Representatives(p.ArticleIdsA, duplicates), store), p.B,
                    scheme)).ToList();
                rows.Add(InflationRow(dataset, scheme.ToString(), "real-duplicates", list, labels, deduped, raw));
            }
        }
        return rows;
    }

    private static DuplicateInjectionRow InflationRow(
        string dataset, string scheme, string experiment, IReadOnlyList<CompanyPair> list,
        IReadOnlyList<bool> labels, IReadOnlyList<double> baseline, IReadOnlyList<double> changed)
    {
        var deltas = baseline.Zip(changed, (b, c) => c - b).ToList();
        var positive = Enumerable.Range(0, list.Count).Where(i => labels[i]).Select(i => deltas[i]).ToList();
        var negative = Enumerable.Range(0, list.Count).Where(i => !labels[i]).Select(i => deltas[i]).ToList();
        return new DuplicateInjectionRow(
            dataset, scheme, experiment, list.Count, labels.Count(l => l),
            positive.Count == 0 ? double.NaN : positive.Average(),
            negative.Count == 0 ? double.NaN : negative.Average(),
            deltas.Select(Math.Abs).Average(),
            EvaluationMetrics.Spearman(baseline, changed),
            EvaluationMetrics.RocAuc(baseline, labels),
            EvaluationMetrics.RocAuc(changed, labels));
    }

    private static NarrativeSet InflateLargestNarrative(NarrativeSet set, bool separate)
    {
        if (set.IsEmpty) return set;
        var clusters = set.Clusters.ToList();
        var index = Enumerable.Range(0, clusters.Count).OrderByDescending(i => clusters[i].Count).First();
        var largest = clusters[index];
        var copies = (int)Math.Clamp(Math.Round(largest.Count), 1, 5);
        if (separate)
        {
            for (int i = 0; i < copies; i++)
                clusters.Add(new NarrativeCluster(largest.Vector, 1, largest.Members));
        }
        else
        {
            // Duplicates of one story normally land in the same cluster, so
            // their mass raises that cluster's count rather than its number.
            clusters[index] = new NarrativeCluster(largest.Vector, largest.Count + copies, largest.Members);
        }
        return set.WithClusters(clusters);
    }

    private static IReadOnlyList<string> Representatives(IReadOnlyList<string>? ids, DuplicateIndex duplicates)
    {
        if (ids is null) return Array.Empty<string>();
        var seen = new HashSet<int>();
        var keep = new List<string>();
        foreach (var id in ids)
        {
            var group = duplicates.GroupOf(id);
            if (group >= 0 && !seen.Add(group)) continue;
            keep.Add(id);
        }
        return keep;
    }


    // Pre-registered BBM design variants, all scored on the same company pairs
    // and compared with paired company-cluster bootstrap intervals. Nothing is
    // selected on the test split; the row is descriptive evidence over the whole
    // corpus and a variant is only accepted when its interval excludes zero.
    private static IReadOnlyList<BbmAblationRow> BbmAblationStudy(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms,
        ArticleEmbeddingStore store, BenchmarkOptions options)
    {
        var bbm = mechanisms.First(m => m.Name == "bidirectional-best-match");
        var hybrid = mechanisms.FirstOrDefault(m => m.Name == "hybrid-refinement");
        var rows = new List<BbmAblationRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            var labels = list.Select(p => p.Positive).ToList();
            if (list.Count < 5 || !labels.Any(l => l) || labels.All(l => l)) continue;
            var clusterA = list.Select(p => p.CompanyA).ToList();
            var clusterB = list.Select(p => p.CompanyB).ToList();
            var clusters = clusterA.Concat(clusterB).Distinct(StringComparer.Ordinal).Count();
            var baseline = list.Select(p => Score(bbm, p.A, p.B, WeightScheme.Articles)).ToList();
            var variants = new List<(string Name, Func<CompanyPair, double> Score)>
            {
                ("bbm-sqrt-weight", p => Score(bbm, p.A, p.B, WeightScheme.SqrtArticles)),
                ("bbm-equal-weight", p => Score(bbm, p.A, p.B, WeightScheme.Equal)),
                ("bbm-floor-0.30", p => Bbm(p.A, p.B, WeightScheme.Articles, floor: 0.30)),
                ("bbm-floor-0.50", p => Bbm(p.A, p.B, WeightScheme.Articles, floor: 0.50)),
                ("bbm-arithmetic", p => Bbm(p.A, p.B, WeightScheme.Articles, combine: "arithmetic")),
                ("bbm-min-directed", p => Bbm(p.A, p.B, WeightScheme.Articles, combine: "min")),
                ("bbm-one-to-one", p => BbmOneToOne(p.A, p.B, WeightScheme.Articles)),
                ("bbm-article-level", p => Score(bbm,
                    ArticleLevelSet(p.CompanyA + "#articles", p.ArticleIdsA, store),
                    ArticleLevelSet(p.CompanyB + "#articles", p.ArticleIdsB, store),
                    WeightScheme.Articles)),
                ("bbm-medoid", p => Score(bbm, MedoidSet(p.A), MedoidSet(p.B), WeightScheme.Articles)),
            };
            if (hybrid is not null)
                variants.Add(("hybrid-refinement", p => Score(hybrid, p.A, p.B, WeightScheme.Articles)));
            foreach (var (name, score) in variants)
            {
                var scores = list.Select(score).ToList();
                var seed = options.Seed + UnitBuilder.Seed64(dataset + "|ablation|" + name);
                var (low, high) = ClusterBootstrapCi(
                    clusterA, clusterB, scores, labels, options.BootstrapResamples, 0.95, seed);
                var delta = ClusterBootstrapDeltaCi(
                    clusterA, clusterB, scores, baseline, labels, options.BootstrapResamples, 0.95, seed + 7);
                rows.Add(new BbmAblationRow(
                    dataset, name, list.Count, labels.Count(l => l), clusters,
                    EvaluationMetrics.RocAuc(scores, labels), low, high,
                    delta.Mean, delta.Low, delta.High, delta.Low > 0 || delta.High < 0,
                    EvaluationMetrics.Spearman(scores, baseline)));
            }
        }
        return rows;
    }

    // BBM with a configurable weak-match floor and directed-score combination.
    private static double Bbm(
        NarrativeSet a, NarrativeSet b, WeightScheme scheme,
        double floor = 0, string combine = "harmonic")
    {
        if (a.IsEmpty || b.IsEmpty) return 0;
        var p = NormalizedWeights(a, scheme);
        var q = NormalizedWeights(b, scheme);
        int n = a.Clusters.Count, m = b.Clusters.Count;
        double aSide = 0, bSide = 0;
        for (int i = 0; i < n; i++)
        {
            double best = 0;
            for (int j = 0; j < m; j++)
            {
                var cos = Dot(a.Clusters[i].Vector, b.Clusters[j].Vector);
                if (cos >= floor) best = Math.Max(best, cos);
            }
            aSide += p[i] * best;
        }
        for (int j = 0; j < m; j++)
        {
            double best = 0;
            for (int i = 0; i < n; i++)
            {
                var cos = Dot(a.Clusters[i].Vector, b.Clusters[j].Vector);
                if (cos >= floor) best = Math.Max(best, cos);
            }
            bSide += q[j] * best;
        }
        var overall = combine switch
        {
            "arithmetic" => (aSide + bSide) / 2,
            "min" => Math.Min(aSide, bSide),
            _ => aSide + bSide <= 0 ? 0 : 2 * aSide * bSide / (aSide + bSide),
        };
        return Math.Clamp(overall, 0, 1);
    }

    // Greedy one-to-one matching by cosine: each narrative can be matched once,
    // so a single counterpart cannot serve many clusters on the other side.
    private static double BbmOneToOne(NarrativeSet a, NarrativeSet b, WeightScheme scheme)
    {
        if (a.IsEmpty || b.IsEmpty) return 0;
        var p = NormalizedWeights(a, scheme);
        var q = NormalizedWeights(b, scheme);
        var candidates = new List<(int I, int J, double Cos)>();
        for (int i = 0; i < a.Clusters.Count; i++)
            for (int j = 0; j < b.Clusters.Count; j++)
                candidates.Add((i, j, Dot(a.Clusters[i].Vector, b.Clusters[j].Vector)));
        var usedA = new bool[a.Clusters.Count];
        var usedB = new bool[b.Clusters.Count];
        double shared = 0;
        foreach (var (i, j, cos) in candidates.OrderByDescending(c => c.Cos))
        {
            if (cos < 0.5 || usedA[i] || usedB[j]) continue;
            usedA[i] = usedB[j] = true;
            shared += Math.Min(p[i], q[j]) * cos;
        }
        return Math.Clamp(shared, 0, 1);
    }

    // One narrative per article: no clustering step, so the comparison measures
    // what clustering loses rather than what BBM does with its output.
    private static NarrativeSet ArticleLevelSet(string label, IReadOnlyList<string>? ids, ArticleEmbeddingStore store)
    {
        if (ids is null) return new NarrativeSet(label, Array.Empty<NarrativeCluster>());
        var clusters = ids
            .Where(store.Contains)
            .Select(id =>
            {
                var unit = SetBuilder.Unit(store[id]);
                return new NarrativeCluster(unit, 1, new[] { unit });
            })
            .ToList();
        return new NarrativeSet(label, clusters);
    }

    // Replace each centroid with its most central member (medoid).
    private static NarrativeSet MedoidSet(NarrativeSet set)
    {
        if (set.IsEmpty) return set;
        var clusters = new List<NarrativeCluster>();
        foreach (var cluster in set.Clusters)
        {
            if (cluster.Members is not { Count: > 1 } members)
            {
                clusters.Add(cluster);
                continue;
            }
            var best = 0;
            var bestScore = double.NegativeInfinity;
            for (int i = 0; i < members.Count; i++)
            {
                var sum = 0.0;
                for (int j = 0; j < members.Count; j++)
                    if (i != j) sum += Dot(members[i], members[j]);
                if (sum > bestScore)
                {
                    bestScore = sum;
                    best = i;
                }
            }
            clusters.Add(new NarrativeCluster(members[best], cluster.Count, cluster.Members));
        }
        return set.WithClusters(clusters);
    }

    private static double[] NormalizedWeights(NarrativeSet set, WeightScheme scheme)
    {
        var weights = set.Clusters.Select(c => c.Weight(scheme)).ToArray();
        var total = weights.Sum();
        if (total <= 0)
            return Enumerable.Repeat(1.0 / Math.Max(1, weights.Length), weights.Length).ToArray();
        for (int i = 0; i < weights.Length; i++) weights[i] /= total;
        return weights;
    }

    private static double Dot(double[] a, double[] b)
    {
        double sum = 0;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++) sum += a[i] * b[i];
        return sum;
    }

    // Three perturbations that the plain accuracy table cannot show:
    //  - a near-duplicate cluster appended to one side (does the score move?),
    //  - the two halves of one human narrative (does the mechanism still see
    //    them as the same story?),
    //  - equivalent vs merely related event pairs (does pooling collapse
    //    distinct narratives into one blob?).
    private static IReadOnlyList<StressRow> StressExperiments(
        IReadOnlyList<GroundTruthPair> pairs, IReadOnlyDictionary<string, NarrativeUnit> unitById,
        IReadOnlyDictionary<string, NarrativeSet> unitSets, IReadOnlyList<NarrativeUnit> units,
        IReadOnlyList<ISimilarityMechanism> mechanisms, ArticleEmbeddingStore store, ulong seed)
    {
        var rows = new List<StressRow>();
        foreach (var dataset in Datasets)
        {
            var test = pairs
                .Where(p => unitById[p.UnitA].Dataset == dataset && p.CompanySplit == "test" && p.Category != PairCategory.Duplicate)
                .Where(p => !unitSets[p.UnitA].IsEmpty && !unitSets[p.UnitB].IsEmpty)
                .OrderBy(p => p.Id, StringComparer.Ordinal)
                .Take(300)
                .ToList();
            foreach (var mechanism in mechanisms)
            {
                var rng = new Random64(seed + UnitBuilder.Seed64(dataset + "|" + mechanism.Name));
                var baseline = new List<double>();
                var perturbed = new List<double>();
                foreach (var pair in test)
                {
                    var a = unitSets[pair.UnitA];
                    var b = unitSets[pair.UnitB];
                    baseline.Add(Score(mechanism, a, b, WeightScheme.Articles));
                    perturbed.Add(Score(mechanism, AugmentWithNearDuplicate(a, rng), b, WeightScheme.Articles));
                }
                var deltas = baseline.Zip(perturbed, (x, y) => y - x).ToList();
                rows.Add(new StressRow(mechanism.Name, dataset, "near-duplicate-augmentation", test.Count,
                    deltas.Count == 0 ? double.NaN : deltas.Average(),
                    deltas.Count == 0 ? double.NaN : deltas.Select(Math.Abs).Average(),
                    EvaluationMetrics.Spearman(baseline, perturbed),
                    baseline.Count == 0 ? double.NaN : baseline.Average(), double.NaN));

                var halfScores = new List<double>();
                foreach (var unit in units.Where(u => u.Dataset == dataset && u.ArticleIds.Count >= 2))
                {
                    var ids = unit.ArticleIds.OrderBy(id => UnitBuilder.Hash8(id), StringComparer.Ordinal).ToList();
                    var cut = ids.Count / 2;
                    var first = SetBuilder.Build(unit.Id + "#a", ids.Take(cut).ToList(), store);
                    var second = SetBuilder.Build(unit.Id + "#b", ids.Skip(cut).ToList(), store);
                    halfScores.Add(Score(mechanism, first, second, WeightScheme.Articles));
                }
                rows.Add(new StressRow(mechanism.Name, dataset, "identical-half-mean-score", halfScores.Count,
                    double.NaN, double.NaN, double.NaN,
                    halfScores.Count == 0 ? double.NaN : halfScores.Average(), double.NaN));

                var equivalents = test.Where(p => p.Category == PairCategory.Equivalent)
                    .Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList();
                var related = test.Where(p => p.Category == PairCategory.RelatedButDistinct)
                    .Select(p => Score(mechanism, unitSets[p.UnitA], unitSets[p.UnitB], WeightScheme.Articles)).ToList();
                var separation = equivalents.Concat(related).ToList();
                var separationLabels = Enumerable.Repeat(true, equivalents.Count)
                    .Concat(Enumerable.Repeat(false, related.Count)).ToList();
                rows.Add(new StressRow(mechanism.Name, dataset, "equivalent-vs-related", separation.Count,
                    equivalents.Count == 0 || related.Count == 0 ? double.NaN : equivalents.Average() - related.Average(),
                    double.NaN, double.NaN,
                    related.Count == 0 ? double.NaN : related.Average(),
                    separationLabels.Any(l => l) && separationLabels.Any(l => !l)
                        ? EvaluationMetrics.RocAuc(separation, separationLabels) : double.NaN));
            }
        }
        return rows;
    }

    private static NarrativeSet AugmentWithNearDuplicate(NarrativeSet set, Random64 rng)
    {
        if (set.IsEmpty) return set;
        var largest = set.Clusters.OrderByDescending(c => c.Count).First();
        var v = largest.Vector;
        var noise = new double[v.Length];
        for (int i = 0; i < noise.Length; i++) noise[i] = rng.NextGaussian();
        var projection = 0.0;
        for (int i = 0; i < v.Length; i++) projection += noise[i] * v[i];
        for (int i = 0; i < v.Length; i++) noise[i] -= projection * v[i];
        var norm = Math.Sqrt(noise.Sum(x => x * x));
        var near = new double[v.Length];
        for (int i = 0; i < v.Length; i++)
            near[i] = norm <= 0 ? v[i] : v[i] + 0.25 * noise[i] / norm;
        var clusters = set.Clusters.ToList();
        clusters.Add(new NarrativeCluster(near, largest.Count));
        return set.WithClusters(clusters);
    }

    // Reproduces the old half-company identity proxy deliberately, to show it
    // saturates and is not the benchmark. Positive = two halves of one company.
    private static IReadOnlyList<IdentityDiagnosticRow> IdentityDiagnostics(
        IReadOnlyList<BenchArticle> articles, ArticleEmbeddingStore store, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var rows = new List<IdentityDiagnosticRow>();
        foreach (var dataset in Datasets)
        {
            var byCompany = articles
                .Where(a => a.Dataset == dataset && store.Contains(a.Id))
                .GroupBy(a => a.Company)
                .Where(g => g.Count() >= 4)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToList();
            var halves = new List<(NarrativeSet A, NarrativeSet B, bool Same)>();
            var firstHalves = new Dictionary<string, NarrativeSet>(StringComparer.Ordinal);
            foreach (var group in byCompany)
            {
                var ids = group.Select(a => a.Id)
                    .OrderBy(id => UnitBuilder.Hash8(id), StringComparer.Ordinal)
                    .ToList();
                var cut = ids.Count / 2;
                var first = SetBuilder.Build(group.Key + "#a", ids.Take(cut).ToList(), store);
                var second = SetBuilder.Build(group.Key + "#b", ids.Skip(cut).ToList(), store);
                firstHalves[group.Key] = first;
                halves.Add((first, second, true));
            }
            var companies = firstHalves.Keys.OrderBy(x => x, StringComparer.Ordinal).ToList();
            for (int i = 0; i < companies.Count; i++)
                for (int j = i + 1; j < companies.Count; j++)
                    halves.Add((firstHalves[companies[i]], firstHalves[companies[j]], false));
            foreach (var mechanism in mechanisms)
            {
                var scores = halves.Select(h => Score(mechanism, h.A, h.B, WeightScheme.Articles)).ToList();
                var labels = halves.Select(h => h.Same).ToList();
                rows.Add(new IdentityDiagnosticRow(dataset, mechanism.Name, halves.Count, labels.Count(l => l),
                    labels.Any(l => l) && labels.Any(l => !l) ? EvaluationMetrics.RocAuc(scores, labels) : double.NaN));
            }
        }
        return rows;
    }

    private static IReadOnlyList<SplitInventory> SplitInventoryRows(
        IReadOnlyList<NarrativeUnit> units, IReadOnlyList<GroundTruthPair> pairs,
        IReadOnlyDictionary<string, NarrativeUnit> unitById)
    {
        var rows = new List<SplitInventory>();
        foreach (var dataset in Datasets)
        {
            var datasetUnits = units.Where(u => u.Dataset == dataset).ToList();
            var datasetPairs = pairs.Where(p => unitById[p.UnitA].Dataset == dataset).ToList();
            foreach (var split in new[] { "train", "validation", "test" })
            {
                var company = datasetPairs.Where(p => p.CompanySplit == split).ToList();
                rows.Add(new SplitInventory(dataset, "company-" + split,
                    datasetUnits.Count(u => u.CompanyFold == split), company.Count,
                    company.Count(p => p.IsPositive),
                    company.GroupBy(p => p.Category).ToDictionary(g => g.Key.ToString(), g => g.Count())));
                var time = datasetPairs.Where(p => p.TimeSplit == split).ToList();
                rows.Add(new SplitInventory(dataset, "time-" + split,
                    datasetUnits.Count(u => u.TimeFold == split), time.Count,
                    time.Count(p => p.IsPositive),
                    time.GroupBy(p => p.Category).ToDictionary(g => g.Key.ToString(), g => g.Count())));
            }
        }
        return rows;
    }

    private static IReadOnlyList<string> Notes(
        IReadOnlyList<BenchArticle> articles, IReadOnlyList<NarrativeUnit> units,
        IReadOnlyList<GroundTruthPair> pairs, IReadOnlyList<CompanyPair> companyPairs,
        EmbeddingRunStats embedding)
    {
        var notes = new List<string>
        {
            "SENTiVENT (GillesJacobs/sentivent, CC-BY-4.0): 288 expert-annotated documents about 30 S&P 500 companies, 18 event types / 42 subtypes, document-level event and implicit-sentiment annotations. Company is recovered from the stable id prefix; no ticker column is released.",
            "SENTiFM (SentiFM company-specific economic news event dataset, OSF node enu2k, Jacobs et al. ECONLP 2018): 497 English economic-news documents with expert human company, event and event-attribute (brat) annotations, 2004-2013 in the released file names (the paper describes a 2004-2014 collection). Company is the human is_about_company subject. Dates come from the corpus file names, not from human annotations. The OSF node declares no license, so it is used locally for research only and not redistributed.",
            "EDT (Trade the Event, ACL 2021 Findings; HF mirror agungpambudi/corporate-event-detection): token-level human event annotations, 11 event types. The HF card declares no license; the original GitHub repository also has none, so it is used locally for research only and not redistributed.",
            "FNSPID (Zdong104/FNSPID -> FNSPID_Financial_News_Dataset, data on HF Zihan1004/FNSPID): investigated but not acquired. It is 15.7M news records and 29.7M prices (multi-GB), its sentiment is automatically produced, and it carries no human narrative annotation, so it cannot ground narrative-similarity labels. Disk budget is ~0.7 GB.",
            "SENTiVENT has no publication-date field in the released unified view (raw XMI metadata carries no date either); dates are extracted from article text when present. Time-disjoint evaluation is therefore reported for EDT, and company-disjoint evaluation for both. A pair is assigned to a fold only when both units belong to that fold; cross-fold pairs are excluded.",
            "EDT ticker and date are derived from article text by explicit regexes (exchange-qualified ticker; dateline date). They are metadata, not human labels. Multi-company releases use the first ticker. Unmapped documents are excluded from units.",
            "EDT company-level rows are descriptive only, never company-level evidence: 146 of the 150 sampled EDT companies have a single article (154 articles), so every pooling mechanism collapses to plain cosine there. EDT contributes event-level (unit) evidence only.",
            "The company-level contrast is the SENTiVENT and SENTiFM comparison. SENTiFM has many articles per company across 2004-2013 but its aggregate subtype Jaccard label is sparse (few positive company pairs); the label-sensitivity table is reported alongside it so a ranking is not read from a single threshold.",
            $"Text-embedded articles: {articles.Count}; narrative units: {units.Count}; sampled pairs: {pairs.Count}; company pairs: {companyPairs.Count}.",
            "Pair labels: duplicate = text 5-gram Jaccard >= 0.8 or exact normalized text; identical = same company and same human subtype+polarity set; equivalent = same human subtype+polarity set across companies; partial = subtype Jaccard >= 0.5; related-distinct = shared event type only; unrelated = no shared event type.",
            "Primary binary positive = identical/equivalent/partial; related-distinct and unrelated are negative. Duplicates and split-half identity are reported separately so the benchmark cannot be won by duplicate inflation.",
            $"Embedding: {embedding.Model} ({embedding.Revision}), production-compatible 1000-character chunking and mean pooling; {embedding.Chunks} chunks, {embedding.Requests} requests, {embedding.CacheHits} cache hits, ~{embedding.EstimatedTokens:F0} tokens, ~${embedding.EstimatedUsd:F4} at $0.20/M tokens.",
            "Thresholds for Precision/Recall/F1 are selected on the validation split only; AUC/AP/Spearman are threshold-free. Bootstrap CIs resample companies with replacement (company-cluster) for every row that carries company ids, so pairs sharing a company are not treated as independent. Effective n is the number of distinct companies: a conservative independent-unit count, not a variance-based design-effect ESS.",
        };
        return notes;
    }

    private static double Median(IReadOnlyList<double> sorted)
    {
        if (sorted.Count == 0) return double.NaN;
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static int? MedianYear(IReadOnlyList<int> years)
    {
        if (years.Count == 0) return null;
        var sorted = years.OrderBy(y => y).ToList();
        return sorted[sorted.Count / 2];
    }

    // Leave-one-company-out influence: how much each company moves a paired AUC
    // contrast. A contrast that only exists because of one company is not
    // generalisation evidence, however large its bootstrap interval is.
    private static IReadOnlyList<JackknifeRow> JackknifeCompany(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var names = PrimaryMechanisms.Where(n => mechanisms.Any(m => m.Name == n)).ToList();
        var rows = new List<JackknifeRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            var labels = list.Select(p => p.Positive).ToList();
            if (list.Count < 5 || !labels.Any(l => l) || labels.All(l => l)) continue;
            var scores = names.ToDictionary(n => n,
                n => list.Select(p => Score(mechanisms.First(m => m.Name == n), p.A, p.B, WeightScheme.Articles)).ToList());
            var companies = list.SelectMany(p => new[] { p.CompanyA, p.CompanyB })
                .Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
            for (int i = 0; i < names.Count; i++)
                for (int j = i + 1; j < names.Count; j++)
                {
                    var (a, b) = (names[i], names[j]);
                    var full = EvaluationMetrics.RocAuc(scores[a], labels) - EvaluationMetrics.RocAuc(scores[b], labels);
                    var diffs = new List<(string Company, double Diff)>();
                    foreach (var company in companies)
                    {
                        var keep = Enumerable.Range(0, list.Count)
                            .Where(k => list[k].CompanyA != company && list[k].CompanyB != company).ToList();
                        var keptLabels = keep.Select(k => labels[k]).ToList();
                        if (!keptLabels.Any(l => l) || keptLabels.All(l => l)) continue;
                        var d = EvaluationMetrics.RocAuc(keep.Select(k => scores[a][k]).ToList(), keptLabels)
                            - EvaluationMetrics.RocAuc(keep.Select(k => scores[b][k]).ToList(), keptLabels);
                        diffs.Add((company, d));
                    }
                    if (diffs.Count == 0) continue;
                    var most = diffs.OrderByDescending(d => Math.Abs(d.Diff - full)).First();
                    rows.Add(new JackknifeRow(dataset, "company-all", $"{a}-vs-{b}", companies.Count,
                        full, diffs.Min(d => d.Diff), diffs.Max(d => d.Diff),
                        diffs.Count(d => Math.Sign(d.Diff) != Math.Sign(full)), most.Company, most.Diff));
                }
        }
        return rows;
    }

    // Cap both companies at `cap` articles, repeat with different deterministic
    // subsamples, and average the AUC. This separates a mechanism's real
    // ranking advantage from an advantage that only comes from one side
    // dominating the set size.
    private static IReadOnlyList<SizeControlledRow> SizeControlledCompany(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms,
        ArticleEmbeddingStore store)
    {
        var names = PrimaryMechanisms.Where(n => mechanisms.Any(m => m.Name == n)).ToList();
        var rows = new List<SizeControlledRow>();
        const int repeats = 20;
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            var labels = list.Select(p => p.Positive).ToList();
            if (list.Count < 5 || !labels.Any(l => l) || labels.All(l => l)) continue;
            foreach (var cap in new[] { 2, 3, 5, 10 })
            {
                var perMechanism = names.ToDictionary(n => n, _ => new List<double>());
                for (int repeat = 0; repeat < repeats; repeat++)
                {
                    var sets = list.Select(p =>
                    {
                        var a = SetBuilder.Build(p.CompanyA + "#cap", Cap(p.ArticleIdsA, cap, repeat, p.CompanyA), store);
                        var b = SetBuilder.Build(p.CompanyB + "#cap", Cap(p.ArticleIdsB, cap, repeat, p.CompanyB), store);
                        return (A: a, B: b);
                    }).ToList();
                    foreach (var name in names)
                    {
                        var mechanism = mechanisms.First(m => m.Name == name);
                        var scores = sets.Select(s => Score(mechanism, s.A, s.B, WeightScheme.Articles)).ToList();
                        perMechanism[name].Add(EvaluationMetrics.RocAuc(scores, labels));
                    }
                }
                var bbm = perMechanism.TryGetValue("bidirectional-best-match", out var bbmValues) && bbmValues.Count > 0
                    ? bbmValues.Average() : double.NaN;
                foreach (var name in names)
                {
                    var values = perMechanism[name];
                    var mean = values.Average();
                    var sd = values.Count < 2 ? double.NaN : Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
                    rows.Add(new SizeControlledRow(dataset, cap, name, list.Count, mean, sd, mean - bbm));
                }
            }
        }
        return rows;
    }

    private static IReadOnlyList<string> Cap(
        IReadOnlyList<string>? ids, int cap, int repeat, string company)
    {
        if (ids is null) return Array.Empty<string>();
        return ids
            .OrderBy(id => UnitBuilder.Hash8($"{repeat}|{company}|{id}"), StringComparer.Ordinal)
            .Take(cap)
            .ToList();
    }

    private static IReadOnlyList<ArticleCountStratumRow> ArticleCountStrata(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var names = PrimaryMechanisms.Where(n => mechanisms.Any(m => m.Name == n)).ToList();
        var rows = new List<ArticleCountStratumRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            foreach (var group in list.GroupBy(p => Stratum(p.ArticleCountA, p.ArticleCountB)))
            {
                var labels = group.Select(p => p.Positive).ToList();
                if (labels.Count < 5 || !labels.Any(l => l) || labels.All(l => l)) continue;
                foreach (var name in names)
                {
                    var mechanism = mechanisms.First(m => m.Name == name);
                    var scores = group.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList();
                    rows.Add(new ArticleCountStratumRow(dataset, group.Key, name, group.Count(), labels.Count(l => l),
                        EvaluationMetrics.RocAuc(scores, labels),
                        group.Average(p => Math.Min(p.ArticleCountA, p.ArticleCountB)),
                        group.Average(p => Math.Max(p.ArticleCountA, p.ArticleCountB))));
                }
            }
        }
        return rows;
    }

    private static string Stratum(int a, int b)
    {
        var low = Math.Max(1, Math.Min(a, b));
        var high = Math.Max(a, b);
        var ratio = high / (double)low;
        return ratio <= 1.5 ? "balanced" : ratio <= 3 ? "moderate" : "unequal";
    }

    // Alternative company-level label definitions. The primary definition is
    // the pre-existing subtype Jaccard >= 0.5; the others show whether the
    // mechanism ranking depends on that one threshold.
    private static IReadOnlyList<LabelSensitivityRow> LabelSensitivity(
        IReadOnlyList<CompanyPair> companyPairs,
        IReadOnlyDictionary<string, BenchArticle> articleById,
        IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var names = PrimaryMechanisms.Where(n => mechanisms.Any(m => m.Name == n)).ToList();
        var rows = new List<LabelSensitivityRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            if (list.Count < 5) continue;
            var definitions = new List<(string Name, Func<CompanyPair, bool> Positive)>
            {
                ("subtype-jaccard-0.5", p => p.Positive),
                ("subtype-jaccard-0.7", p => PairSampler.Jaccard(Subtypes(p, articleById, true), Subtypes(p, articleById, false)) >= 0.7),
                ("type-overlap", p => PairSampler.Jaccard(Types(p, articleById, true), Types(p, articleById, false)) > 0),
                ("article-match-0.5", p => HasArticleMatch(p, articleById, 0.5)),
                ("grade-0.6", p => p.Grade >= 0.6),
            };
            foreach (var (definition, positive) in definitions)
            {
                var labels = list.Select(positive).ToList();
                if (!labels.Any(l => l) || labels.All(l => l)) continue;
                var scored = names.Select(n =>
                {
                    var mechanism = mechanisms.First(m => m.Name == n);
                    var scores = list.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList();
                    return (Name: n, Auc: EvaluationMetrics.RocAuc(scores, labels));
                }).OrderByDescending(x => x.Auc).ToList();
                for (int rank = 0; rank < scored.Count; rank++)
                    rows.Add(new LabelSensitivityRow(dataset, definition, scored[rank].Name, list.Count,
                        labels.Count(l => l), scored[rank].Auc, rank + 1));
            }
        }
        return rows;
    }

    private static IReadOnlyList<string> Subtypes(CompanyPair pair, IReadOnlyDictionary<string, BenchArticle> articleById, bool first) =>
        (first ? pair.ArticleIdsA : pair.ArticleIdsB)!
            .Where(articleById.ContainsKey)
            .SelectMany(id => articleById[id].Subtypes)
            .Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();

    private static IReadOnlyList<string> Types(CompanyPair pair, IReadOnlyDictionary<string, BenchArticle> articleById, bool first) =>
        (first ? pair.ArticleIdsA : pair.ArticleIdsB)!
            .Where(articleById.ContainsKey)
            .SelectMany(id => articleById[id].Types)
            .Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();

    private static bool HasArticleMatch(
        CompanyPair pair, IReadOnlyDictionary<string, BenchArticle> articleById, double threshold)
    {
        var a = pair.ArticleIdsA!.Where(articleById.ContainsKey).Select(id => articleById[id]).ToList();
        var b = pair.ArticleIdsB!.Where(articleById.ContainsKey).Select(id => articleById[id]).ToList();
        foreach (var x in a)
            foreach (var y in b)
                if (PairSampler.Jaccard(x.Subtypes, y.Subtypes) >= threshold) return true;
        return false;
    }

    // Pairs grouped by the distance between the two companies' median article
    // years. A mechanism that only works when the two narratives are
    // contemporaneous is not a general narrative matcher.
    private static IReadOnlyList<TemporalRow> TemporalAnalysis(
        IReadOnlyList<CompanyPair> companyPairs, IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var names = PrimaryMechanisms.Where(n => mechanisms.Any(m => m.Name == n)).ToList();
        var rows = new List<TemporalRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            foreach (var group in list.GroupBy(p => TemporalBucket(p.MedianYearA, p.MedianYearB)))
            {
                var labels = group.Select(p => p.Positive).ToList();
                foreach (var name in names)
                {
                    var mechanism = mechanisms.First(m => m.Name == name);
                    var scores = group.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList();
                    rows.Add(new TemporalRow(dataset, group.Key, name, group.Count(), labels.Count(l => l),
                        labels.Any(l => l) && labels.Any(l => !l) ? EvaluationMetrics.RocAuc(scores, labels) : double.NaN,
                        scores.Average()));
                }
            }
        }
        return rows;
    }

    // Generalisation across narrative categories: pairs whose companies share
    // no event type, some event type, or most of their event-type vocabulary.
    // The binary label stays the subtype-overlap definition, so this measures
    // where each mechanism works, not what the label is.
    private static IReadOnlyList<NarrativeCategoryRow> NarrativeCategoryAnalysis(
        IReadOnlyList<CompanyPair> companyPairs,
        IReadOnlyDictionary<string, BenchArticle> articleById,
        IReadOnlyList<ISimilarityMechanism> mechanisms)
    {
        var names = PrimaryMechanisms.Where(n => mechanisms.Any(m => m.Name == n)).ToList();
        var rows = new List<NarrativeCategoryRow>();
        foreach (var dataset in Datasets)
        {
            var list = companyPairs.Where(p => p.Dataset == dataset).ToList();
            foreach (var group in list.GroupBy(p =>
                     {
                         var jaccard = PairSampler.Jaccard(Types(p, articleById, true), Types(p, articleById, false));
                         return jaccard == 0 ? "no-shared-type" : jaccard <= 0.5 ? "partial-type" : "shared-type";
                     }))
            {
                var labels = group.Select(p => p.Positive).ToList();
                if (labels.Count < 5 || !labels.Any(l => l) || labels.All(l => l)) continue;
                foreach (var name in names)
                {
                    var mechanism = mechanisms.First(m => m.Name == name);
                    var scores = group.Select(p => Score(mechanism, p.A, p.B, WeightScheme.Articles)).ToList();
                    rows.Add(new NarrativeCategoryRow(dataset, group.Key, name, group.Count(),
                        labels.Count(l => l), EvaluationMetrics.RocAuc(scores, labels)));
                }
            }
        }
        return rows;
    }

    private static string TemporalBucket(int? a, int? b)
    {
        if (a is null || b is null) return "unknown";
        var distance = Math.Abs(a.Value - b.Value);
        return distance == 0 ? "same-year" : distance <= 2 ? "1-2y" : distance <= 5 ? "3-5y" : "6y+";
    }

    // Identical text should embed identically. The spread of cosines inside
    // duplicate groups is the measured noise floor of the embedding pipeline,
    // so mechanism differences smaller than it are not interpretable.
    private static IReadOnlyList<EmbeddingNoiseRow> EmbeddingNoise(
        IReadOnlyList<BenchArticle> articles, ArticleEmbeddingStore store)
    {
        var byId = articles.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var duplicates = DuplicateIndex.Build(articles);
        var rows = new List<EmbeddingNoiseRow>();
        foreach (var dataset in Datasets)
        {
            var cosines = new List<double>();
            var groups = 0;
            foreach (var group in duplicates.Groups.Where(g => g.Count() > 1))
            {
                var ids = group.Where(store.Contains)
                    .Where(id => byId[id].Dataset == dataset)
                    .OrderBy(id => id, StringComparer.Ordinal).ToList();
                if (ids.Count < 2) continue;
                groups++;
                for (int i = 0; i < ids.Count; i++)
                    for (int j = i + 1; j < ids.Count; j++)
                        cosines.Add(Cosine(store[ids[i]], store[ids[j]]));
            }
            if (cosines.Count == 0) continue;
            rows.Add(new EmbeddingNoiseRow(dataset, groups, cosines.Count, cosines.Average(), cosines.Min()));
        }
        return rows;
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        return na <= 0 || nb <= 0 ? double.NaN : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }
}
