using System.Text.Json;

namespace StockTimeMachine.AttributionStudy;

public sealed record AgreementReport(
    int Units,
    int Coders,
    int Ratings,
    int MissingLabels,
    double ObservedAgreement,
    double ChanceAgreement,
    double KrippendorffAlpha,
    double GwetAc1,
    IReadOnlyDictionary<string, double> Prevalence,
    (double Low, double High) UnanimousWilson,
    IReadOnlyList<string> Notes,
    bool SharedModelFamilyLimitation,
    string ValidityStatus);

// Reliability, not truth. Alpha and AC1 say whether coders agree beyond
// chance; they cannot say whether the agreed label is right. Prevalence is
// reported because both statistics are sensitive to it, and `unclear` is
// always missing, never a category.
public static class HybridAgreement
{
    public static AgreementReport Analyze(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var normalized = NormalizeUnclear(units);
        var missing = normalized.Sum(u => u.Count(l => l is null));
        var scored = normalized
            .Select(u => u.Where(l => l is not null).Select(l => l!).ToList())
            .Where(u => u.Count >= 2)
            .ToList();
        var ratings = scored.Sum(u => u.Count);
        var coders = scored.Count == 0 ? 0 : scored.Max(u => u.Count);
        var observed = scored.Count == 0 ? double.NaN : scored.Average(unit =>
        {
            var m = unit.Count;
            var agreeing = unit.GroupBy(x => x, StringComparer.Ordinal).Sum(g => g.Count() * (g.Count() - 1));
            return agreeing / (double)(m * (m - 1));
        });
        var prevalence = scored
            .SelectMany(u => u)
            .GroupBy(x => x, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count() / (double)Math.Max(1, ratings), StringComparer.Ordinal);
        var chance = ChanceAgreement(prevalence);
        var unanimous = scored.Count(u => u.Distinct(StringComparer.Ordinal).Count() == 1);

        return new AgreementReport(
            Units: scored.Count,
            Coders: coders,
            Ratings: ratings,
            MissingLabels: missing,
            ObservedAgreement: observed,
            ChanceAgreement: chance,
            KrippendorffAlpha: KrippendorffAlphaNominal(units),
            GwetAc1: GwetAc1(units),
            Prevalence: prevalence,
            UnanimousWilson: Metrics.Wilson(unanimous, scored.Count),
            Notes: new[]
            {
                "Agreement here is inter-agent reliability, not label validity.",
                "All automated coders may share one model family; high agreement can then be shared bias, so it is not proof of correctness.",
                "Prevalence is reported because chance-corrected agreement is prevalence-sensitive: a dominant category inflates raw agreement and can depress alpha.",
                "`unclear` is treated as missing, never as a category; missing labels lower the effective n.",
                "The Wilson interval is on the share of unanimous units and treats units as independent; it does not account for clustering.",
            },
            SharedModelFamilyLimitation: true,
            ValidityStatus:
                "NOT MEASURED: no external ground truth exists in this sample; agreement cannot establish correctness.");
    }

    public static IReadOnlyList<IReadOnlyList<string?>> NormalizeUnclear(
        IReadOnlyList<IReadOnlyList<string?>> units) =>
        units.Select(unit => (IReadOnlyList<string?>)unit
                .Select(label =>
                    string.IsNullOrWhiteSpace(label) ||
                    string.Equals(label.Trim(), "unclear", StringComparison.OrdinalIgnoreCase)
                        ? null
                        : label.Trim())
                .ToList())
            .ToList();

    public static double KrippendorffAlphaNominal(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var cleaned = Clean(NormalizeUnclear(units));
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

    // Gwet's AC1 for nominal data: p_o is average pairwise agreement and p_e is
    // the prevalence-based chance term, which is far less sensitive to a
    // dominant category than kappa or alpha.
    public static double GwetAc1(IReadOnlyList<IReadOnlyList<string?>> units)
    {
        var cleaned = Clean(NormalizeUnclear(units));
        if (cleaned.Count == 0)
            return double.NaN;
        var categories = cleaned.SelectMany(u => u).Distinct(StringComparer.Ordinal).ToList();
        var q = categories.Count;
        if (q < 2)
            return double.NaN;
        var total = cleaned.Sum(u => u.Count);
        var prevalence = categories.ToDictionary(
            c => c,
            c => cleaned.Sum(u => u.Count(x => string.Equals(x, c, StringComparison.Ordinal))) / (double)total,
            StringComparer.Ordinal);
        var chance = prevalence.Values.Sum(p => p * (1 - p)) / (q - 1);
        var observed = cleaned.Average(unit =>
        {
            var m = unit.Count;
            var agreeing = unit.GroupBy(x => x, StringComparer.Ordinal).Sum(g => g.Count() * (g.Count() - 1));
            return agreeing / (double)(m * (m - 1));
        });
        if (Math.Abs(1 - chance) < 1e-12)
            return Math.Abs(observed - 1) < 1e-12 ? 1.0 : 0.0;
        return (observed - chance) / (1 - chance);
    }

    private static double ChanceAgreement(IReadOnlyDictionary<string, double> prevalence)
    {
        var q = prevalence.Count;
        if (q < 2)
            return double.NaN;
        return prevalence.Values.Sum(p => p * (1 - p)) / (q - 1);
    }

    private static List<List<string>> Clean(IReadOnlyList<IReadOnlyList<string?>> units) =>
        units
            .Select(u => u.Where(l => l is not null).Select(l => l!).ToList())
            .Where(u => u.Count >= 2)
            .ToList();

    private static void Add(Dictionary<(string, string), double> map, (string, string) key, double value) =>
        map[key] = map.GetValueOrDefault(key) + value;
}

// A labels file is a JSON array of units, each an array of coder labels
// (string or null). An object with a "units" property is also accepted, so a
// reviewer can attach their own metadata without changing the shape.
public static class LabelFile
{
    public static IReadOnlyList<IReadOnlyList<string?>> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("units", out var unitsProperty))
            root = unitsProperty;
        if (root.ValueKind != JsonValueKind.Array)
            throw new FormatException("labels must be a JSON array of units (arrays of labels)");
        var units = new List<IReadOnlyList<string?>>();
        foreach (var unit in root.EnumerateArray())
        {
            if (unit.ValueKind != JsonValueKind.Array)
                throw new FormatException("each unit must be an array of labels");
            units.Add(unit.EnumerateArray()
                .Select(label => label.ValueKind == JsonValueKind.Null ? null : label.GetString())
                .ToList());
        }
        return units;
    }
}
