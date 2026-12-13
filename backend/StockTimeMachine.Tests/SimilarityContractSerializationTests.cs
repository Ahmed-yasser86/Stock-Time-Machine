using System.Text.Json;
using Xunit;
using StockTimeMachine;
using StockTimeMachine.Web.Models.Dto;

namespace StockTimeMachine.Tests;

// The flag-off guarantee at the API boundary: when the contract is absent the
// property is not serialized at all, so the existing response is unchanged.
// The contract itself must serialize as data, not as computed helpers.
public class SimilarityContractSerializationTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static CrossThreadPairDto Pair(SimilarityContract? dimensions) => new(
        "AAPL", "Apple thread", "MSFT", "Microsoft thread",
        0.71, 0.64, 0.5, 0.5, 0.9, 0.8,
        new[] { "ai" },
        new[] { new CrossThreadArticleDto("a1", "A", "https://a") },
        new[] { new CrossThreadArticleDto("b1", "B", "https://b") },
        0.02, 0.04, true, dimensions);

    private static SimilarityContract Contract() => new PerDimensionSimilarity(
            new LexicalEventFamilyExtractor())
        .Build(new[]
        {
            new ThreadSimilarityInput(
                "AAPL", "MSFT",
                new[] { new ThreadMember("a1", "Apple earnings revenue beat", "") },
                new[] { new ThreadMember("b1", "Microsoft profit margin grows", "") },
                new[] { 0.8, 0.6 },
                0.7),
        }, includeEventLayer: true)
        .Single();

    [Fact]
    public void FlagOff_OmitsDimensionsEntirely()
    {
        var json = JsonSerializer.Serialize(Pair(null), Web);

        Assert.DoesNotContain("\"dimensions\"", json);
        Assert.Contains("\"bestMatch\"", json);
    }

    [Fact]
    public void FlagOn_SerializesTheContractAsData()
    {
        var json = JsonSerializer.Serialize(Pair(Contract()), Web);
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.TryGetProperty("dimensions", out var dimensions));
        Assert.True(dimensions.TryGetProperty("company", out _));
        Assert.True(dimensions.TryGetProperty("event", out _));
        Assert.True(dimensions.TryGetProperty("topical", out _));
        Assert.True(dimensions.TryGetProperty("narrative", out _));
        Assert.True(dimensions.TryGetProperty("version", out _));

        var company = dimensions.GetProperty("company");
        Assert.True(company.TryGetProperty("nullPercentile", out _));
        Assert.True(company.TryGetProperty("coverage", out _));
        Assert.True(company.TryGetProperty("n", out _));
        Assert.True(company.TryGetProperty("explanation", out _));
        // Computed helpers are methods, not serialized fields.
        Assert.False(company.TryGetProperty("scored", out _));
        Assert.False(dimensions.TryGetProperty("all", out _));
    }

    [Fact]
    public void ShippedConfiguration_DefaultsEveryFlagOff()
    {
        var root = FindRepoRoot();
        using var doc = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root, "backend", "StockTimeMachine.Web", "appsettings.json")));
        var similarity = doc.RootElement.GetProperty("Similarity");

        Assert.False(ReadBool(similarity.GetProperty("PerDimensionContract")));
        Assert.False(ReadBool(similarity.GetProperty("SymbolicEventLayer")));
        Assert.False(ReadBool(similarity.GetProperty("EventRerank")));
    }

    // appsettings stores flags as strings ("false"); accept both shapes.
    private static bool ReadBool(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => bool.Parse(element.GetString()!),
        _ => throw new InvalidOperationException($"Not a boolean: {element.ValueKind}"),
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "backend", "StockTimeMachine", "StockTimeMachine.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate the repository root");
    }
}
