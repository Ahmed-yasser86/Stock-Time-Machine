namespace StockTimeMachine.RealBenchmark.Tests;

public class DeterminismTests
{
    [Fact]
    public void Stable_seed_is_process_independent()
    {
        Assert.Equal(UnitBuilder.Seed64("SENTiVENT|unit-company"), UnitBuilder.Seed64("SENTiVENT|unit-company"));
        Assert.NotEqual(UnitBuilder.Seed64("SENTiVENT|unit-company"), UnitBuilder.Seed64("EDT|unit-company"));
    }

    [Fact]
    public void Two_runs_with_the_same_seed_produce_identical_cis_mdds_and_stress_deltas()
    {
        var directory = Path.Combine(Path.GetTempPath(), "stm-bench-determinism-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            Fixture.Write(directory);
            var options = new BenchmarkOptions(directory, BootstrapResamples: 100, Seed: 424242, IdentityDiagnostic: true);
            var first = BenchmarkRunner.Run(options, _ => { });
            var second = BenchmarkRunner.Run(options, _ => { });

            Assert.Equal(Serialize(first.Metrics), Serialize(second.Metrics));
            Assert.Equal(Serialize(first.Power), Serialize(second.Power));
            Assert.Equal(Serialize(first.Stress), Serialize(second.Stress));
            Assert.Equal(Serialize(first.IdentityDiagnostic), Serialize(second.IdentityDiagnostic));
            Assert.Equal(Serialize(first.Jackknife), Serialize(second.Jackknife));
            Assert.Equal(Serialize(first.SizeControlled), Serialize(second.SizeControlled));
            Assert.Equal(Serialize(first.LabelSensitivity), Serialize(second.LabelSensitivity));
            Assert.Equal(Serialize(first.Temporal), Serialize(second.Temporal));
            Assert.NotEmpty(first.Power);
            // Every primary mechanism pair is contrasted, not just BBM against
            // the two baselines, and the significance flag must agree with the
            // reported paired interval.
            Assert.Contains(first.Power, r => r.Contrast == "bidirectional-best-match-vs-hybrid-refinement");
            Assert.All(first.Power.Where(r => !double.IsNaN(r.AucDiffLow)),
                r => Assert.Equal(r.AucDiffLow > 0 || r.AucDiffHigh < 0, r.Significant));
            Assert.All(first.Power.Where(r => !double.IsNaN(r.AucDiffLow)),
                r => Assert.InRange(r.AucDiff, r.AucDiffLow, r.AucDiffHigh));
            Assert.Contains(first.Power, r => r.Clusters >= 3 && r.Resamples > 0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Serialize<T>(T value) =>
        System.Text.Json.JsonSerializer.Serialize(value, Persistence.Options);

    // Small but complete fixture: six companies, two event-type slices each,
    // disjoint article sets, folds that leave three test companies so the
    // company-level power path is exercised.
    private static class Fixture
    {
        private static readonly string[] Companies = { "C1", "C2", "C3", "C4", "C5", "C6" };
        private static readonly string[] Folds = { "train", "train", "validation", "test", "test", "test" };
        private static readonly string[][] SubtypeProfiles =
        {
            new[] { "Beat", "Miss" },
            new[] { "Beat" },
            new[] { "Miss" },
            new[] { "Beat", "Hold" },
            new[] { "Guidance" },
            new[] { "Beat" },
        };

        public static void Write(string directory)
        {
            var articles = new List<BenchArticle>();
            var units = new List<NarrativeUnit>();
            var store = new ArticleEmbeddingStore(Path.Combine(directory, "embeddings.tsv"));
            int vectorIndex = 0;
            for (int c = 0; c < Companies.Length; c++)
            {
                for (int type = 0; type < 2; type++)
                {
                    var ids = new List<string>();
                    for (int k = 0; k < 2; k++)
                    {
                        var id = $"{Companies[c]}-{type}-{k}";
                        ids.Add(id);
                        var subtype = SubtypeProfiles[c][(type + k) % SubtypeProfiles[c].Length];
                        articles.Add(new BenchArticle(id, SentiventLoader.DatasetName, Companies[c],
                            c % 2 == 0 ? "2016-03-01" : null, $"article {id} about {subtype}",
                            new[] { new HumanEvent(type == 0 ? "FinancialReport" : "Rating", subtype, "positive") },
                            "train"));
                        store.Add(id, Vector(vectorIndex++));
                    }
                    units.Add(new NarrativeUnit(
                        $"u-{Companies[c]}-{type}", SentiventLoader.DatasetName, Companies[c],
                        c % 2 == 0 ? "2016" : null, type == 0 ? "FinancialReport" : "Rating",
                        ids, ids.Select(_ => SubtypeProfiles[c][0]).Distinct().ToList(),
                        new[] { type == 0 ? "FinancialReport" : "Rating" },
                        new[] { "positive" })
                    {
                        CompanyFold = Folds[c],
                        TimeFold = c % 2 == 0 ? "test" : "unavailable",
                    });
                }
            }

            var pairs = new List<GroundTruthPair>();
            for (int i = 0; i < units.Count; i++)
                for (int j = i + 1; j < units.Count; j++)
                {
                    var a = units[i];
                    var b = units[j];
                    if (a.ArticleIds.Intersect(b.ArticleIds).Any()) continue;
                    var subtype = PairSampler.Jaccard(a.Subtypes, b.Subtypes);
                    var type = PairSampler.Jaccard(a.Types, b.Types);
                    var polarity = PairSampler.Jaccard(a.Polarities, b.Polarities);
                    var category = PairSampler.Category(a, b, false, subtype, type, polarity);
                    pairs.Add(new GroundTruthPair(
                        $"p-{i}-{j}", a.Id, b.Id, category, subtype, type, polarity,
                        UnitBuilder.PairSplit(a.CompanyFold, b.CompanyFold),
                        UnitBuilder.PairSplit(a.TimeFold, b.TimeFold)));
                }

            Persistence.WriteJsonl(Path.Combine(directory, "articles.jsonl"), articles);
            Persistence.WriteJsonl(Path.Combine(directory, "units.jsonl"), units);
            Persistence.WriteJsonl(Path.Combine(directory, "pairs.jsonl"), pairs);
            Persistence.WriteJson(Path.Combine(directory, "embedding-run.json"),
                new EmbeddingRunStats("test-model", "test", 0, 0, 0, 0, 0, store.Count, "2026-12-12T00:00:00Z", 8, 1, "fixture"));
        }

        private static float[] Vector(int index)
        {
            var vector = new float[8];
            for (int k = 0; k < vector.Length; k++)
                vector[k] = k == index % 8 ? 1f : 0.001f * (index + 1);
            return vector;
        }
    }
}
