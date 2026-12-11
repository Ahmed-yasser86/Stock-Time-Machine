namespace StockTimeMachine.Evaluation;

// Synthetic corpus with known ground truth. Companies are built from
// narrative prototypes in embedding space; a prototype can belong to more
// than one company (controlled by SharedPrototypeProbability), and every
// cluster records which prototype mass it carries. The oracle shared mass of
// a pair is the intersection of the two normalized prototype measures,
//   S(A,B) = sum_p min(mass_A(p), mass_B(p)),
// which is exactly the quantity a similarity score should track.
public sealed record SyntheticSpec(
    string Name,
    int Companies = 10,
    int Dim = 64,
    int MinThemes = 2,
    int MaxThemes = 5,
    int MinClustersPerTheme = 1,
    int MaxClustersPerTheme = 3,
    double SharedPrototypeProbability = 0.5,
    double NoiseSpread = 0.15,
    double SizeImbalance = 1.0,
    double OutlierShare = 0.0,
    double DuplicateShare = 0.0,
    double VolumeSpread = 0.5,
    bool BroadTheme = false,
    bool Asymmetric = false,
    ulong Seed = 20261211);

public sealed class SyntheticCompany
{
    public string Label { get; set; } = "";
    public NarrativeSet Set { get; set; } = new("", Array.Empty<NarrativeCluster>());
    public IReadOnlyDictionary<int, double> PrototypeMass { get; set; } = new Dictionary<int, double>();
}

public sealed class SyntheticCorpus
{
    public required string Name { get; init; }
    public required IReadOnlyList<SyntheticCompany> Companies { get; init; }

    public static double SharedMass(SyntheticCompany a, SyntheticCompany b)
    {
        double shared = 0;
        foreach (var (prototype, mass) in a.PrototypeMass)
            if (b.PrototypeMass.TryGetValue(prototype, out var other))
                shared += Math.Min(mass, other);
        return shared;
    }

    public const double PositiveThreshold = 0.05;

    public static bool IsSharedNarrative(SyntheticCompany a, SyntheticCompany b) =>
        SharedMass(a, b) >= PositiveThreshold;
}

public static class SyntheticCorpusGenerator
{
    public static IReadOnlyList<SyntheticSpec> Scenarios { get; } = new[]
    {
        new SyntheticSpec("balanced"),
        new SyntheticSpec("sparse-overlap", SharedPrototypeProbability: 0.15, Seed: 20261212),
        new SyntheticSpec("dense-overlap", SharedPrototypeProbability: 0.85, Seed: 20261213),
        new SyntheticSpec("noisy", NoiseSpread: 0.45, Seed: 20261214),
        new SyntheticSpec("many-clusters", MinThemes: 4, MaxThemes: 8, MaxClustersPerTheme: 4, Seed: 20261215),
        new SyntheticSpec("imbalanced", SizeImbalance: 2.0, VolumeSpread: 1.5, Seed: 20261216),
        new SyntheticSpec("duplicates-outliers", DuplicateShare: 0.3, OutlierShare: 0.3, Seed: 20261217),
        new SyntheticSpec("asymmetric", Asymmetric: true, Seed: 20261218),
        new SyntheticSpec("tiny-noisy-clusters", MinClustersPerTheme: 1, MaxClustersPerTheme: 1, NoiseSpread: 0.4, Seed: 20261219),
        new SyntheticSpec("no-overlap", SharedPrototypeProbability: 0.0, Seed: 20261220),
        new SyntheticSpec("broad-vs-distinct", BroadTheme: true, Seed: 20261221),
        // Deliberately starved: one theme, one cluster, one member per company,
        // high noise. The oracle must stay defined when there is almost nothing.
        new SyntheticSpec("insufficient-data", MinThemes: 1, MaxThemes: 1,
            MinClustersPerTheme: 1, MaxClustersPerTheme: 1, NoiseSpread: 0.4,
            VolumeSpread: 0.1, SharedPrototypeProbability: 0.4, Seed: 20261222),
    };

    public static SyntheticCorpus Generate(SyntheticSpec spec)
    {
        var rng = new Random64(spec.Seed);
        var prototypes = new List<double[]>();
        var used = new List<int>();
        var companies = new List<SyntheticCompany>();

        for (int c = 0; c < spec.Companies; c++)
        {
            int themeCount = rng.NextInt(spec.MaxThemes - spec.MinThemes + 1) + spec.MinThemes;
            if (spec.Asymmetric && c % 2 == 1) themeCount = Math.Max(1, themeCount / 2);
            var themes = new List<int>();
            for (int t = 0; t < themeCount; t++)
            {
                int prototype;
                if (used.Count > 0 && rng.NextDouble() < spec.SharedPrototypeProbability)
                {
                    prototype = used[rng.NextInt(used.Count)];
                }
                else
                {
                    prototype = prototypes.Count;
                    prototypes.Add(RandomUnit(rng, spec.Dim));
                }
                if (!themes.Contains(prototype)) themes.Add(prototype);
                used.Add(prototype);
            }

            var clusters = new List<NarrativeCluster>();
            var clusterAttribution = new List<Dictionary<int, double>>();
            double volume = Math.Exp(rng.NextGaussian(0, spec.VolumeSpread));
            foreach (var prototype in themes)
            {
                int clusterCount = rng.NextInt(spec.MaxClustersPerTheme - spec.MinClustersPerTheme + 1)
                    + spec.MinClustersPerTheme;
                for (int k = 0; k < clusterCount; k++)
                {
                    double count = volume * (1 + Math.Floor(Math.Exp(rng.NextGaussian(0, spec.SizeImbalance))));
                    var target = Math.Clamp(1 - Math.Abs(rng.NextGaussian(0, spec.NoiseSpread)), 0.3, 0.999);
                    var (centroid, members) = MakeCluster(rng, prototypes[prototype], target, (int)Math.Min(count, 8), spec.Dim);
                    clusters.Add(new NarrativeCluster(centroid, count, members));
                    clusterAttribution.Add(new Dictionary<int, double> { [prototype] = 1 });
                }
            }

            // Outliers: an unrelated prototype with a real article count. They
            // are attributed to that prototype, so an accidental overlap is
            // truthfully shared rather than hidden.
            if (rng.NextDouble() < spec.OutlierShare)
            {
                int prototype = prototypes.Count;
                prototypes.Add(RandomUnit(rng, spec.Dim));
                double count = volume * (1 + Math.Floor(Math.Exp(rng.NextGaussian(0, spec.SizeImbalance))));
                var (centroid, members) = MakeCluster(rng, prototypes[prototype], 0.9, 2, spec.Dim);
                clusters.Add(new NarrativeCluster(centroid, count, members));
                clusterAttribution.Add(new Dictionary<int, double> { [prototype] = 1 });
            }

            if (clusters.Count > 0 && rng.NextDouble() < spec.DuplicateShare)
            {
                int source = rng.NextInt(clusters.Count);
                clusters.Add(new NarrativeCluster(clusters[source].Vector, clusters[source].Count));
                clusterAttribution.Add(clusterAttribution[source]);
            }

            var attribution = new Dictionary<int, double>();
            for (int i = 0; i < clusters.Count; i++)
                foreach (var (prototype, share) in clusterAttribution[i])
                    attribution[prototype] = attribution.GetValueOrDefault(prototype) + clusters[i].Count * share;
            var total = attribution.Values.Sum();
            var mass = total <= 0
                ? attribution.ToDictionary(kv => kv.Key, _ => 0.0)
                : attribution.ToDictionary(kv => kv.Key, kv => kv.Value / total);
            companies.Add(new SyntheticCompany
            {
                Label = $"{spec.Name}-{c}",
                Set = new NarrativeSet($"{spec.Name}-{c}", clusters),
                PrototypeMass = mass,
            });
        }

        if (spec.BroadTheme && companies.Count >= 2)
            AddBroadNarrative(rng, companies[0], companies[1], prototypes, spec.Dim);

        return new SyntheticCorpus { Name = spec.Name, Companies = companies };
    }

    // Company A gets one broad cluster that mixes several of B's narratives.
    // Its mass is attributed proportionally to those prototypes, so the
    // oracle still knows how much of it is genuinely shared.
    private static void AddBroadNarrative(
        Random64 rng, SyntheticCompany a, SyntheticCompany b, List<double[]> prototypes, int dim)
    {
        var targets = b.PrototypeMass.OrderByDescending(kv => kv.Value).Take(3).Select(kv => kv.Key).ToList();
        if (targets.Count == 0) return;
        var centroid = new double[dim];
        foreach (var prototype in targets)
            for (int k = 0; k < dim; k++) centroid[k] += prototypes[prototype][k];
        centroid = Vectors.Unit(centroid);

        var extra = new Dictionary<int, double>();
        double count = 4;
        foreach (var prototype in targets) extra[prototype] = count / targets.Count;
        var merged = new Dictionary<int, double>(a.PrototypeMass);
        var totalOld = a.PrototypeMass.Values.Sum();
        var totalNew = totalOld + count;
        foreach (var (prototype, mass) in merged.ToList())
            merged[prototype] = mass * totalOld / totalNew;
        foreach (var (prototype, mass) in extra)
            merged[prototype] = merged.GetValueOrDefault(prototype) + mass / totalNew;

        var clusters = a.Set.Clusters.ToList();
        clusters.Add(new NarrativeCluster(centroid, count));
        a.Set = a.Set.WithClusters(clusters);
        a.PrototypeMass = merged;
    }

    private static (double[] Centroid, IReadOnlyList<double[]> Members) MakeCluster(
        Random64 rng, double[] prototype, double targetCosine, int memberCount, int dim)
    {
        var members = new List<double[]>();
        for (int i = 0; i < Math.Max(memberCount, 1); i++)
        {
            var noise = RandomUnit(rng, dim);
            var cosine = Math.Clamp(targetCosine + rng.NextGaussian(0, 0.05), 0.2, 0.999);
            var member = new double[dim];
            for (int k = 0; k < dim; k++)
                member[k] = prototype[k] * cosine + Math.Sqrt(1 - cosine * cosine) * noise[k];
            members.Add(Vectors.Unit(member));
        }
        var mean = new double[dim];
        foreach (var member in members)
            for (int k = 0; k < dim; k++) mean[k] += member[k];
        return (Vectors.Unit(mean), members);
    }

    private static double[] RandomUnit(Random64 rng, int dim)
    {
        var v = new double[dim];
        for (int i = 0; i < dim; i++) v[i] = rng.NextGaussian();
        return Vectors.Unit(v);
    }
}
