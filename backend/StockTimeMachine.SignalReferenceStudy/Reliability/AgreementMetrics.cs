namespace StockTimeMachine.SignalReferenceStudy;

// Reliability of the reviewer panel. Krippendorff's alpha (nominal) is the
// gate metric; Fleiss' kappa and observed pairwise agreement are reported as
// secondary views. All three treat missing labels as missing, not as a
// category.
public static class AgreementMetrics
{
    public static double KrippendorffAlphaNominal(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var cleaned = Clean(units);
        if (cleaned.Count == 0)
            return double.NaN;

        var coincidence = new Dictionary<(string, string), double>();
        foreach (var unit in cleaned)
        {
            var m = unit.Count;
            var counts = unit
                .GroupBy(x => x, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            foreach (var (c, nc) in counts)
            {
                Add(coincidence, (c, c), nc * (nc - 1) / (double)(m - 1));
                foreach (var (k, nk) in counts)
                {
                    if (!string.Equals(c, k, StringComparison.Ordinal))
                        Add(coincidence, (c, k), nc * nk / (double)(m - 1));
                }
            }
        }

        var marginals = coincidence
            .GroupBy(kv => kv.Key.Item1, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value), StringComparer.Ordinal);
        var n = marginals.Values.Sum();
        if (n <= 1)
            return double.NaN;

        double observed = 0;
        double expected = 0;
        foreach (var c in marginals.Keys)
        {
            foreach (var k in marginals.Keys)
            {
                if (string.Equals(c, k, StringComparison.Ordinal))
                    continue;
                observed += coincidence.GetValueOrDefault((c, k));
                expected += marginals[c] * marginals[k] / (n - 1);
            }
        }
        if (expected == 0)
            return observed == 0 ? 1.0 : 0.0;
        return 1 - observed / expected;
    }

    public static double FleissKappa(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var cleaned = Clean(units);
        if (cleaned.Count == 0)
            return double.NaN;

        double agreementSum = 0;
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        double assignments = 0;
        foreach (var unit in cleaned)
        {
            var n = unit.Count;
            var counts = unit.GroupBy(x => x, StringComparer.Ordinal).Select(g => g.Count()).ToList();
            agreementSum += (counts.Sum(c => (double)c * c) - n) / (n * (n - 1.0));
            foreach (var group in unit.GroupBy(x => x, StringComparer.Ordinal))
            {
                totals[group.Key] = totals.GetValueOrDefault(group.Key) + group.Count();
                assignments += group.Count();
            }
        }

        var observed = agreementSum / cleaned.Count;
        var expected = totals.Values.Sum(v => Math.Pow(v / assignments, 2));
        if (Math.Abs(1 - expected) < 1e-12)
            return Math.Abs(observed - 1) < 1e-12 ? 1.0 : 0.0;
        return (observed - expected) / (1 - expected);
    }

    public static double ObservedAgreement(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var cleaned = Clean(units);
        if (cleaned.Count == 0)
            return double.NaN;
        double sum = 0;
        foreach (var unit in cleaned)
        {
            var n = unit.Count;
            var agreeingPairs = unit
                .GroupBy(x => x, StringComparer.Ordinal)
                .Sum(g => g.Count() * (g.Count() - 1) / 2.0);
            sum += agreeingPairs / (n * (n - 1) / 2.0);
        }
        return sum / cleaned.Count;
    }

    private static List<List<string>> Clean(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var cleaned = new List<List<string>>();
        if (units is null)
            return cleaned;
        foreach (var unit in units)
        {
            if (unit is null)
                continue;
            var labels = unit
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l!)
                .ToList();
            if (labels.Count >= 2)
                cleaned.Add(labels);
        }
        return cleaned;
    }

    private static void Add(Dictionary<(string, string), double> map, (string, string) key, double value) =>
        map[key] = map.GetValueOrDefault(key) + value;
}
