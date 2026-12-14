using Xunit;
using Microsoft.Extensions.Logging.Abstractions;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Expansion follows the selected source: Cloud by default and for
// "gdelt-cloud", the public Project API only when "gdelt" is explicit, and no
// range search at all for sources that do not offer one.
public class RoutedRangeNewsSearcherTests
{
    private sealed class RecordingSearcher : IRangeNewsSearcher
    {
        public int Calls { get; private set; }
        public Task<IReadOnlyList<NewsArticle>> SearchRangeAsync(
            string query, string symbol, DateOnly fromDay, DateOnly toDay, DateOnly cutoffDate,
            int maxRows, string? newsSource = null, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<NewsArticle>>(Array.Empty<NewsArticle>());
        }
    }

    private static (RoutedRangeNewsSearcher Sut, RecordingSearcher Project, RecordingSearcher Cloud) Build()
    {
        var project = new RecordingSearcher();
        var cloud = new RecordingSearcher();
        var sut = new RoutedRangeNewsSearcher(
            project, cloud, NullLogger<RoutedRangeNewsSearcher>.Instance);
        return (sut, project, cloud);
    }

    private static Task Call(RoutedRangeNewsSearcher sut, string? source) =>
        sut.SearchRangeAsync("q", "MSFT", new DateOnly(2026, 5, 1), new DateOnly(2026, 6, 15),
            new DateOnly(2026, 6, 15), 20, source);

    [Fact]
    public async Task CloudSource_UsesOnlyTheCloudTransport()
    {
        var (sut, project, cloud) = Build();
        await Call(sut, "gdelt-cloud");
        Assert.Equal(1, cloud.Calls);
        Assert.Equal(0, project.Calls);
    }

    [Fact]
    public async Task MissingSource_DefaultsToCloud()
    {
        var (sut, project, cloud) = Build();
        await Call(sut, null);
        Assert.Equal(1, cloud.Calls);
        Assert.Equal(0, project.Calls);
    }

    [Fact]
    public async Task ExplicitProjectSource_UsesTheProjectTransport()
    {
        var (sut, project, cloud) = Build();
        await Call(sut, "gdelt");
        Assert.Equal(1, project.Calls);
        Assert.Equal(0, cloud.Calls);
    }

    [Theory]
    [InlineData("alphavantage")]
    [InlineData("marketaux")]
    public async Task SourcesWithoutRangeSearch_SkipExpansion(string source)
    {
        var (sut, project, cloud) = Build();
        await Call(sut, source);
        Assert.Equal(0, project.Calls);
        Assert.Equal(0, cloud.Calls);
    }
}
