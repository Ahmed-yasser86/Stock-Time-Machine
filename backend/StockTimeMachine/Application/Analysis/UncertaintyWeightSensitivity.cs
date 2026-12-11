namespace StockTimeMachine;

// One window's Decision Context components, in the production order
// (coverage, conflict, instability), each with its measured/unavailable state.
public sealed record UncertaintyInput(
    double Coverage, bool CoverageMeasured,
    double Conflict, bool ConflictMeasured,
    double Instability, bool InstabilityMeasured);

// A reweighting of the composite and how the population responded to it.
public sealed record WeightPerturbation(
    string Label,
    double Coverage,
    double Conflict,
    double Instability,
    double Spearman,
    double BandChangeShare);

public sealed record WeightSensitivityResult(
    int Windows,
    int LatinSamples,
    double BaselineMedianScore,
    IReadOnlyList<WeightPerturbation> OneAtATime,
    double LatinSpearmanMin,
    double LatinSpearmanMean,
    double LatinBandChangeShare,
    double LatinMaxScoreRange);

// Sensitivity analysis of the dc-v1 composite (0.35/0.35/0.30). Diagnostic
// only: it never changes the production weights. It answers "how much do the
// score and its low/medium/high band depend on the weights being exactly
// these?" under one-at-a-time +/-25% moves and a seeded Latin hypercube over
// the same range. The production Confidence grade is a function of measured
// component count, not of the weights, so it cannot move here.
public static class UncertaintyWeightSensitivity
{
    public const double CoverageWeight = 0.35;
    public const double ConflictWeight = 0.35;
    public const double InstabilityWeight = 0.30;
    public const double Perturbation = 0.25;
    public const int DefaultLatinSamples = 1000;
    public const ulong DefaultSeed = 20261211;

    // Same renormalization as DecisionContextCalculator: average only over
    // measured components; nothing measured reads maximally uncertain.
    public static double Score(UncertaintyInput input, IReadOnlyList<double> weights)
    {
        var values = new[] { input.Coverage, input.Conflict, input.Instability };
        var measured = new[] { input.CoverageMeasured, input.ConflictMeasured, input.InstabilityMeasured };
        double wSum = 0, weighted = 0;
        for (int i = 0; i < 3; i++)
        {
            if (!measured[i]) continue;
            wSum += weights[i];
            weighted += weights[i] * values[i];
        }
        return wSum == 0 ? 100 : weighted / wSum * 100;
    }

    public static string Band(double score) =>
        score < 100.0 / 3 ? "low" : score < 200.0 / 3 ? "medium" : "high";

    public static WeightSensitivityResult Run(
        IReadOnlyList<UncertaintyInput> windows,
        int latinSamples = DefaultLatinSamples,
        ulong seed = DefaultSeed)
    {
        var production = new[] { CoverageWeight, ConflictWeight, InstabilityWeight };
        var baseline = windows.Select(w => Score(w, production)).ToArray();

        var oneAtATime = new List<WeightPerturbation>();
        foreach (var (name, dim) in new[] { ("coverage", 0), ("conflict", 1), ("instability", 2) })
            foreach (var factor in new[] { 1 - Perturbation, 1 + Perturbation })
            {
                var weights = (double[])production.Clone();
                weights[dim] *= factor;
                var perturbed = windows.Select(w => Score(w, weights)).ToArray();
                oneAtATime.Add(new WeightPerturbation(
                    $"{name}{(factor < 1 ? "-" : "+")}{Perturbation * 100:0}%",
                    weights[0], weights[1], weights[2],
                    AnalysisMath.Spearman(baseline, perturbed),
                    BandChangeShare(baseline, perturbed)));
            }

        var lower = production.Select(w => w * (1 - Perturbation)).ToArray();
        var upper = production.Select(w => w * (1 + Perturbation)).ToArray();
        var samples = Resampling.LatinHypercube(3, latinSamples, lower, upper, new SeededRandom(seed));
        var spearmans = new double[latinSamples];
        int bandChanges = 0;
        var minScore = Enumerable.Repeat(double.MaxValue, windows.Count).ToArray();
        var maxScore = Enumerable.Repeat(double.MinValue, windows.Count).ToArray();
        for (int s = 0; s < samples.Length; s++)
        {
            var weights = samples[s];
            var perturbed = windows.Select(w => Score(w, weights)).ToArray();
            spearmans[s] = AnalysisMath.Spearman(baseline, perturbed);
            for (int i = 0; i < windows.Count; i++)
            {
                if (Band(perturbed[i]) != Band(baseline[i])) bandChanges++;
                minScore[i] = Math.Min(minScore[i], perturbed[i]);
                maxScore[i] = Math.Max(maxScore[i], perturbed[i]);
            }
        }
        var maxRange = windows.Count == 0 ? 0 : Enumerable.Range(0, windows.Count).Max(i => maxScore[i] - minScore[i]);
        return new WeightSensitivityResult(
            windows.Count, latinSamples,
            windows.Count == 0 ? 0 : AnalysisMath.Median(baseline),
            oneAtATime,
            spearmans.Min(), AnalysisMath.Mean(spearmans),
            windows.Count == 0 ? 0 : (double)bandChanges / (windows.Count * latinSamples),
            maxRange);
    }

    // Rebuilds many real Decision Context inputs from one live window: every
    // rolling sub-window of the given lengths ending at index >= firstEnd.
    // Coverage and instability are recomputed from the window's own prices and
    // evidence; conflict defaults to the live value because per-article scores
    // are not stored in the window. The production Confidence grade depends on
    // component count, not on the weights, so it cannot move under reweighting.
    public static List<UncertaintyInput> RollingInputs(
        MovesWindow window,
        IReadOnlyList<int>? lengths = null,
        int? conflictOverride = null,
        int firstEnd = 29)
    {
        var prices = window.WindowPrices.OrderBy(p => p.Date).ToList();
        var inputs = new List<UncertaintyInput>();
        if (prices.Count < firstEnd + 1) return inputs;
        var conflict = conflictOverride ?? window.Uncertainty?.Components
            .FirstOrDefault(c => c.Name == "evidence-conflict")?.Value ?? 0;
        foreach (var length in lengths ?? new[] { 20, 25, 30, 35, 40, 45 })
            for (int end = firstEnd; end < prices.Count; end++)
            {
                int start = end - length + 1;
                if (start < 0) continue;
                var slice = prices.GetRange(start, length);
                var dates = slice.Select(p => p.Date).ToHashSet();
                var evidence = window.EvidenceByDate
                    .Where(kv => DateOnly.TryParse(kv.Key, out var d) && dates.Contains(d))
                    .Select(kv => kv.Value)
                    .ToList();
                var unavailable = evidence.SelectMany(e => e.UnavailableLayers)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                int tradingDays = slice.Count;
                var layers = new List<(string Name, bool Unavailable, int Days)>
                {
                    ("regulatory", unavailable.Contains("regulatory"), evidence.SelectMany(e => e.Filings).Select(f => DateOnly.FromDateTime(f.FiledAt)).Distinct().Count()),
                    ("news", unavailable.Contains("news"), evidence.SelectMany(e => e.News).Select(n => DateOnly.FromDateTime(n.PublishedAt)).Distinct().Count()),
                    ("social", unavailable.Contains("social"), evidence.SelectMany(e => e.Social).Select(s => DateOnly.FromDateTime(s.CreatedAt)).Distinct().Count()),
                    ("market", false, slice.Count > 0 ? 1 : 0),
                };
                var measured = layers.Where(l => !l.Unavailable).ToList();
                if (measured.Count == 0) continue;
                var completeness = measured.Average(l => l.Name == "market" ? 1.0 : (double)l.Days / tradingDays);
                var summary = WindowStatistics.Summarize(slice);
                var instability = Math.Clamp(0.6 * Math.Clamp(summary.Volatility / 50, 0, 1)
                    + 0.4 * Math.Clamp(Math.Abs((double)summary.MaxDrawdownPct) / 25, 0, 1), 0, 1);
                inputs.Add(new UncertaintyInput(1 - completeness, true, conflict, true, instability, true));
            }
        return inputs;
    }

    private static double BandChangeShare(IReadOnlyList<double> baseline, IReadOnlyList<double> perturbed)
    {
        if (baseline.Count == 0) return 0;
        int changed = 0;
        for (int i = 0; i < baseline.Count; i++)
            if (Band(baseline[i]) != Band(perturbed[i])) changed++;
        return (double)changed / baseline.Count;
    }
}
