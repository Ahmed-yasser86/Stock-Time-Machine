using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StockTimeMachine.AttributionStudy;

internal static class HybridHash
{
    public static string Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

// One stratum of the human-adjudicated sample: company x cluster size x
// knowability. The key is explicit so the allocation is reproducible and a
// coverage gap is visible rather than implicit.
public sealed record StratumKey(string Company, string ClusterSize, string Knowability)
{
    public override string ToString() => $"{Company}|{ClusterSize}|{Knowability}";
}

public sealed record StratumQuota(StratumKey Key, int Population, int Quota);

// The documented sampling plan. It carries the minimum sample-size argument
// and its assumptions next to the allocation, so a reader can recompute the
// precision claim instead of trusting a number.
public sealed record SamplingPlan(
    int Target,
    int PopulationSize,
    IReadOnlyList<StratumQuota> Strata,
    string MinimumSampleJustification,
    string ExpectedHumanHours,
    IReadOnlyList<string> Assumptions)
{
    private const double AssumedDesignEffect = 1.2;
    private const double AssumedProvenanceShare = 0.30;
    private const double AssumedUnclearShare = 0.15;
    private const double SecondRaterShare = 0.20;
    private const double AdjudicationHours = 2.0;

    public static StratumKey KeyOf(PacketItem item)
    {
        var cluster = item.ClusterSize <= 1 ? "1" : item.ClusterSize <= 3 ? "2-3" : "4+";
        // Knowable here means the packet can decide narrative membership from
        // pre-event evidence: a title and a known publication date. URL is a
        // provenance asset, not narrative identity, so it does not decide this.
        var knowability = item.PublishedDate is not null && !string.IsNullOrWhiteSpace(item.Title)
            ? "knowable"
            : "unknowable";
        return new StratumKey(item.Symbol, cluster, knowability);
    }

    public static SamplingPlan Build(IReadOnlyList<PacketItem> population, int target = 100)
    {
        var wanted = Math.Min(Math.Max(0, target), population.Count);
        var groups = population
            .GroupBy(KeyOf)
            .OrderBy(g => g.Key.ToString(), StringComparer.Ordinal)
            .Select(g => (Key: g.Key, Count: g.Count()))
            .ToList();

        var quotas = new int[groups.Count];
        if (groups.Count > 0 && wanted > 0)
        {
            var exact = groups
                .Select(g => wanted * (double)g.Count / population.Count)
                .ToArray();
            for (var i = 0; i < groups.Count; i++)
                quotas[i] = (int)Math.Floor(exact[i]);
            var order = Enumerable.Range(0, groups.Count)
                .OrderByDescending(i => exact[i] - quotas[i])
                .ThenBy(i => groups[i].Key.ToString(), StringComparer.Ordinal)
                .ToList();
            var assigned = quotas.Sum();
            var k = 0;
            while (assigned < wanted)
            {
                quotas[order[k % order.Count]]++;
                assigned++;
                k++;
            }
        }

        var strata = groups
            .Select((g, i) => new StratumQuota(g.Key, g.Count, quotas[i]))
            .ToList();

        return new SamplingPlan(
            wanted, population.Count, strata,
            Justify(wanted), EstimateHours(wanted), AssumptionsList());
    }

    // Worst-case binomial precision at p = 0.5, inflated by a stated design
    // effect because several items share one case. Nothing here is measured;
    // it is an a-priori calculation with the assumptions written down.
    private static string Justify(int n)
    {
        const double z = 1.96;
        const double p = 0.5;
        const double margin = 0.10;
        var variance = p * (1 - p);
        var withoutClustering = z * z * variance / (margin * margin);
        var nominal = n == 0 ? double.NaN : z * Math.Sqrt(variance / n);
        var effective = n / AssumedDesignEffect;
        var clustered = n == 0 ? double.NaN : z * Math.Sqrt(variance / effective);
        return
            $"target n = {n}. Worst-case binary proportion (p = 0.5) at 95% confidence (z = 1.96): " +
            $"+/-{Percent(nominal)} nominal. Items are clustered inside cases, so with an assumed design effect of " +
            $"{AssumedDesignEffect.ToString("0.0", CultureInfo.InvariantCulture)} the effective n is " +
            $"{effective.ToString("0.0", CultureInfo.InvariantCulture)} and the half-width is +/-{Percent(clustered)}. " +
            $"{Math.Ceiling(withoutClustering)} items is the minimum for +/-10% without clustering; " +
            $"{Math.Ceiling(withoutClustering * AssumedDesignEffect)} with it. {n} is the approved budget and is " +
            $"reported honestly at +/-{Percent(clustered)} under clustering. Krippendorff's alpha is unstable below " +
            "roughly 30 units per compared stratum, so any stratum quota below 30 is a stated limitation, not a " +
            "hidden one. `unclear` answers are analyzed as missing, which lowers the effective n for agreement.";
    }

    private static string EstimateHours(int n)
    {
        var primaryMinutes = n * 3.0
            + n * AssumedProvenanceShare * 4.0
            + n * AssumedUnclearShare * 5.0;
        var secondRaterMinutes = n * SecondRaterShare * 3.0;
        var primaryHours = primaryMinutes / 60.0;
        var total = primaryHours + secondRaterMinutes / 60.0 + AdjudicationHours;
        return
            $"about {total.ToString("0.0", CultureInfo.InvariantCulture)} human hours: " +
            $"{primaryHours.ToString("0.0", CultureInfo.InvariantCulture)} h for the primary rater " +
            $"({n} items x 3 min for the binary question, ~{Percent(AssumedProvenanceShare)} provenance " +
            $"follow-ups x 4 min, ~{Percent(AssumedUnclearShare)} unclear adjudications x 5 min), " +
            $"{(secondRaterMinutes / 60.0).ToString("0.0", CultureInfo.InvariantCulture)} h for a " +
            $"{Percent(SecondRaterShare)} second-rater sample, " +
            $"{AdjudicationHours.ToString("0.0", CultureInfo.InvariantCulture)} h adjudication meeting. " +
            "These are estimates from stated per-item times, not measurements.";
    }

    private static IReadOnlyList<string> AssumptionsList() => new[]
    {
        "p = 0.5 is the worst case for a binary proportion; a more prevalent label gives a narrower interval.",
        "95% confidence with the normal approximation (z = 1.96); the Wilson interval is used where a proportion is reported.",
        "design effect 1.2 because several items share one case; independent items would give the nominal half-width.",
        "`knowable` means the item has a title and a known published date; `unknowable` means it is undated or untitled.",
        "cluster size buckets are 1, 2-3 and 4+ documents.",
        "`unclear` is treated as missing, not as a category, so it never enters prevalence or agreement denominators.",
        "human timings are per-item estimates that must be replaced by measured times after the first review session.",
    };

    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Hybrid attribution sampling plan");
        sb.AppendLine();
        sb.AppendLine($"Population: {PopulationSize} pre-event items. Target: {Target}.");
        sb.AppendLine();
        sb.AppendLine("## Minimum sample-size justification");
        sb.AppendLine();
        sb.AppendLine(MinimumSampleJustification);
        sb.AppendLine();
        sb.AppendLine("## Expected human effort");
        sb.AppendLine();
        sb.AppendLine(ExpectedHumanHours);
        sb.AppendLine();
        sb.AppendLine("## Assumptions");
        sb.AppendLine();
        foreach (var assumption in Assumptions)
            sb.AppendLine("- " + assumption);
        sb.AppendLine();
        sb.AppendLine("## Stratified allocation");
        sb.AppendLine();
        sb.AppendLine("| company | cluster size | knowability | population | quota |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var stratum in Strata)
            sb.AppendLine(
                $"| {stratum.Key.Company} | {stratum.Key.ClusterSize} | {stratum.Key.Knowability} | " +
                $"{stratum.Population} | {stratum.Quota} |");
        sb.AppendLine();
        sb.AppendLine("A quota of 0 is a reported coverage gap, never a silently dropped stratum.");
        return sb.ToString().TrimEnd();
    }

    private static string Percent(double value) =>
        double.IsNaN(value) ? "n/a" : (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

// Deterministic stratified selection: within a stratum, items are ranked by
// SHA-256(seed|itemId), so the same seed reproduces the same packet and a
// different seed reshuffles it. This is sampling for human review, not a
// random-number generator with hidden state.
public static class HybridSampler
{
    public static string Rank(string seed, string itemId) => HybridHash.Hex($"{seed}|{itemId}");

    public static IReadOnlyList<PacketItem> Select(
        IReadOnlyList<PacketItem> population, SamplingPlan plan, string seed)
    {
        if (population.Count == 0)
            return Array.Empty<PacketItem>();
        var byKey = population
            .GroupBy(SamplingPlan.KeyOf)
            .ToDictionary(g => g.Key, g => g.ToList());
        var selected = new List<PacketItem>();
        foreach (var stratum in plan.Strata)
        {
            if (stratum.Quota <= 0 || !byKey.TryGetValue(stratum.Key, out var items))
                continue;
            selected.AddRange(items
                .OrderBy(i => Rank(seed, i.ItemId), StringComparer.Ordinal)
                .ThenBy(i => i.ItemId, StringComparer.Ordinal)
                .Take(stratum.Quota));
        }
        return selected.OrderBy(i => i.ItemId, StringComparer.Ordinal).ToList();
    }
}
