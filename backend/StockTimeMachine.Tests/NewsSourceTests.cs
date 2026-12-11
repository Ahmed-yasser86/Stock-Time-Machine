using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// One news-source identity replaces the string switches that used to live in
// every service, the repository and the provider factory.
public class NewsSourceTests
{
    [Theory]
    [InlineData(null, "gdelt")]
    [InlineData("", "gdelt")]
    [InlineData("unknown", "gdelt")]
    [InlineData("GDELT", "gdelt")]
    [InlineData("gdelt-cloud", "gdelt-cloud")]
    [InlineData("AlphaVantage", "alphavantage")]
    [InlineData("MARKETAUX", "marketaux")]
    public void ForSelection_MapsStableKeys(string? source, string expectedKey)
    {
        Assert.Equal(expectedKey, NewsSource.ForSelection(source).Key);
    }

    [Theory]
    [InlineData("GDELT Cloud via example.com", "gdelt-cloud")]
    [InlineData("GDELT", "gdelt")]
    [InlineData("Alpha Vantage", "alphavantage")]
    [InlineData("MarketAux", "marketaux")]
    [InlineData("Some Other Wire", "other")]
    [InlineData(null, "other")]
    public void ForLabel_MapsProviderLabels(string? label, string expectedKey)
    {
        Assert.Equal(expectedKey, NewsSource.ForLabel(label).Key);
    }

    [Theory]
    [InlineData("GDELT")]
    [InlineData("GDELT Cloud via example.com")]
    public void GdeltFamily_MatchesEveryGdeltLabel(string label)
    {
        Assert.True(NewsSource.Gdelt.MatchesLabel(label));
        Assert.True(NewsSource.GdeltCloud.MatchesLabel(label));
    }

    [Fact]
    public void MatchesLabel_NeverMixesProviders()
    {
        Assert.True(NewsSource.AlphaVantage.MatchesLabel("Alpha Vantage"));
        Assert.False(NewsSource.AlphaVantage.MatchesLabel("GDELT"));
        Assert.True(NewsSource.MarketAux.MatchesLabel("MarketAux"));
        Assert.False(NewsSource.MarketAux.MatchesLabel("Alpha Vantage"));
        Assert.False(NewsSource.Gdelt.MatchesLabel("Alpha Vantage"));
        Assert.False(NewsSource.Other.MatchesLabel("GDELT"));
    }

    [Fact]
    public void IsGdeltFamily_CoversOnlyGdeltAndCloud()
    {
        Assert.True(NewsSource.Gdelt.IsGdeltFamily);
        Assert.True(NewsSource.GdeltCloud.IsGdeltFamily);
        Assert.False(NewsSource.AlphaVantage.IsGdeltFamily);
        Assert.False(NewsSource.MarketAux.IsGdeltFamily);
        Assert.False(NewsSource.Other.IsGdeltFamily);
    }
}
