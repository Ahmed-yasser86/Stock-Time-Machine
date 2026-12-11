using StockTimeMachine.Evaluation;

namespace StockTimeMachine.Evaluation.Tests;

public class SyntheticTests
{
    [Fact]
    public void Generate_IsDeterministicForASeed()
    {
        var spec = new SyntheticSpec("det", Companies: 6, Seed: 42);
        var first = SyntheticCorpusGenerator.Generate(spec);
        var second = SyntheticCorpusGenerator.Generate(spec);
        Assert.Equal(first.Companies.Count, second.Companies.Count);
        for (int c = 0; c < first.Companies.Count; c++)
        {
            Assert.Equal(first.Companies[c].Set.Clusters.Count, second.Companies[c].Set.Clusters.Count);
            Assert.Equal(first.Companies[c].PrototypeMass, second.Companies[c].PrototypeMass);
            for (int k = 0; k < first.Companies[c].Set.Clusters.Count; k++)
                Assert.Equal(
                    first.Companies[c].Set.Clusters[k].Vector,
                    second.Companies[c].Set.Clusters[k].Vector);
        }
    }

    [Fact]
    public void SharedMass_IsBoundedSymmetricAndOneForSelf()
    {
        var corpus = SyntheticCorpusGenerator.Generate(new SyntheticSpec("bounds", Companies: 5, Seed: 9));
        for (int i = 0; i < corpus.Companies.Count; i++)
        {
            Assert.Equal(1.0, SyntheticCorpus.SharedMass(corpus.Companies[i], corpus.Companies[i]), 9);
            for (int j = 0; j < corpus.Companies.Count; j++)
            {
                var shared = SyntheticCorpus.SharedMass(corpus.Companies[i], corpus.Companies[j]);
                Assert.InRange(shared, 0, 1);
                Assert.Equal(shared, SyntheticCorpus.SharedMass(corpus.Companies[j], corpus.Companies[i]), 12);
            }
        }
    }

    [Fact]
    public void NoCopyingMeansNoSharedPrototype()
    {
        // With zero copy probability every prototype belongs to one company.
        var corpus = SyntheticCorpusGenerator.Generate(
            new SyntheticSpec("disjoint", Companies: 6, SharedPrototypeProbability: 0, Seed: 3));
        for (int i = 0; i < corpus.Companies.Count; i++)
            for (int j = i + 1; j < corpus.Companies.Count; j++)
                Assert.Equal(0.0, SyntheticCorpus.SharedMass(corpus.Companies[i], corpus.Companies[j]), 12);
    }

    [Fact]
    public void InsufficientDataScenario_ExistsAndHasOneClusterPerCompany()
    {
        var spec = SyntheticCorpusGenerator.Scenarios.SingleOrDefault(s => s.Name == "insufficient-data");
        Assert.NotNull(spec);
        var corpus = SyntheticCorpusGenerator.Generate(spec!);
        Assert.All(corpus.Companies, company => Assert.Single(company.Set.Clusters));
        Assert.All(corpus.Companies, company => Assert.Single(company.PrototypeMass));
        for (int i = 0; i < corpus.Companies.Count; i++)
            for (int j = i + 1; j < corpus.Companies.Count; j++)
                Assert.InRange(SyntheticCorpus.SharedMass(corpus.Companies[i], corpus.Companies[j]), 0, 1);
    }

    [Fact]
    public void PositiveLabel_IsTheThresholdedSharedMass()
    {
        var corpus = SyntheticCorpusGenerator.Generate(new SyntheticSpec("labels", Companies: 6, Seed: 5));
        for (int i = 0; i < corpus.Companies.Count; i++)
            for (int j = i + 1; j < corpus.Companies.Count; j++)
                Assert.Equal(
                    SyntheticCorpus.SharedMass(corpus.Companies[i], corpus.Companies[j]) >= SyntheticCorpus.PositiveThreshold,
                    SyntheticCorpus.IsSharedNarrative(corpus.Companies[i], corpus.Companies[j]));
    }
}
