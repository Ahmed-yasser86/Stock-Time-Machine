using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Proves the brief cache spends one generation per distinct (model, prompt):
// repeats hit, any changed input/model/version misses, and failures or empty
// briefs are never cached.
public class BriefCacheTests
{
    // Counting fake at the generation seam: no HTTP, just how many briefs were
    // actually generated.
    private sealed class CountingGemini : IGeminiClient
    {
        public int Generations { get; private set; }
        public string SummaryModel { get; set; } = "model-a";
        public ClusterBrief? Result { get; set; } = new()
        {
            Summary = "Stub summary.",
            KeyPoints = new List<string> { "Stub point [1]." },
            Model = "model-a",
        };

        public bool IsEnabled => true;
        public string EmbeddingModel => "stub-embed";

        public Task<ClusterBrief?> SummarizeClusterAsync(string prompt, CancellationToken ct = default)
        {
            Generations++;
            if (Result is null)
                return Task.FromResult<ClusterBrief?>(null);
            return Task.FromResult<ClusterBrief?>(new ClusterBrief
            {
                Summary = Result.Summary,
                KeyPoints = new List<string>(Result.KeyPoints),
                Model = Result.Model,
            });
        }

        public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default) =>
            throw new InvalidOperationException("not used");
        public Task<IReadOnlyList<NoteIssue>> ReviewNoteAsync(string prompt, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<NoteIssue>>(Array.Empty<NoteIssue>());
        public Task<IReadOnlyList<RelevanceVerdict>> ClassifyRelevanceAsync(string prompt, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RelevanceVerdict>>(Array.Empty<RelevanceVerdict>());
        public Task<string?> GenerateJsonAsync(string prompt, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);
    }

    private static CachingGeminiClient Sut(CountingGemini inner) =>
        new(inner, NullLogger<CachingGeminiClient>.Instance);

    [Fact]
    public async Task Summarize_SamePromptTwice_GeneratesOnce()
    {
        var inner = new CountingGemini();
        var sut = Sut(inner);

        var first = await sut.SummarizeClusterAsync("same prompt");
        var second = await sut.SummarizeClusterAsync("same prompt");

        Assert.Equal(1, inner.Generations);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first!.Summary, second!.Summary);
    }

    [Fact]
    public async Task Summarize_ChangedPrompt_Misses()
    {
        var inner = new CountingGemini();
        var sut = Sut(inner);

        await sut.SummarizeClusterAsync("prompt one");
        await sut.SummarizeClusterAsync("prompt two");

        Assert.Equal(2, inner.Generations);
    }

    [Fact]
    public async Task Summarize_ChangedModel_Misses()
    {
        var inner = new CountingGemini();
        var sut = Sut(inner);

        await sut.SummarizeClusterAsync("same prompt");
        inner.SummaryModel = "model-b";
        await sut.SummarizeClusterAsync("same prompt");

        Assert.Equal(2, inner.Generations);
    }

    [Fact]
    public async Task Summarize_NullBrief_NotCached()
    {
        var inner = new CountingGemini { Result = null };
        var sut = Sut(inner);

        Assert.Null(await sut.SummarizeClusterAsync("same prompt"));
        Assert.Null(await sut.SummarizeClusterAsync("same prompt"));

        Assert.Equal(2, inner.Generations);
    }

    [Fact]
    public async Task Summarize_EmptyBrief_NotCached()
    {
        var inner = new CountingGemini
        {
            Result = new ClusterBrief { Summary = "  ", KeyPoints = new List<string>(), Model = "model-a" },
        };
        var sut = Sut(inner);

        await sut.SummarizeClusterAsync("same prompt");
        await sut.SummarizeClusterAsync("same prompt");

        Assert.Equal(2, inner.Generations);
    }

    [Fact]
    public async Task Summarize_CachedBrief_MutatingReturnDoesNotCorruptCache()
    {
        var inner = new CountingGemini();
        var sut = Sut(inner);

        var first = await sut.SummarizeClusterAsync("same prompt");
        first!.Model += "+gist";
        first.KeyPoints.Add("caller mutation");

        var second = await sut.SummarizeClusterAsync("same prompt");

        Assert.Equal(1, inner.Generations);
        Assert.Equal("model-a", second!.Model);
        Assert.DoesNotContain("caller mutation", second.KeyPoints);
    }

    [Fact]
    public void CacheKey_ModelVersionPrompt_AllSensitive()
    {
        var baseline = CachingGeminiClient.CacheKey("model-a", CachingGeminiClient.PromptVersion, "prompt");

        Assert.Equal(baseline, CachingGeminiClient.CacheKey("model-a", CachingGeminiClient.PromptVersion, "prompt"));
        Assert.NotEqual(baseline, CachingGeminiClient.CacheKey("model-b", CachingGeminiClient.PromptVersion, "prompt"));
        Assert.NotEqual(baseline, CachingGeminiClient.CacheKey("model-a", "brief-v2", "prompt"));
        Assert.NotEqual(baseline, CachingGeminiClient.CacheKey("model-a", CachingGeminiClient.PromptVersion, "prompt two"));
    }
}
