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

    private static double BandChangeShare(IReadOnlyList<double> baseline, IReadOnlyList<double> perturbed)
    {
        if (baseline.Count == 0) return 0;
        int changed = 0;
        for (int i = 0; i < baseline.Count; i++)
            if (Band(baseline[i]) != Band(perturbed[i])) changed++;
        return (double)changed / baseline.Count;
    }
}
