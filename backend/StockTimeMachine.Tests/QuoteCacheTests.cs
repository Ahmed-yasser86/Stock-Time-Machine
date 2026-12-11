using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;
using StockTimeMachine.Integrations;

namespace StockTimeMachine.Tests;

// Quotes are cached per symbol for a short TTL to respect the provider limit;
// a cached answer must be marked as such so the API/UI never present it as
// fresh.
public class QuoteCacheTests
{
    private const string QuoteJson =
        """{"c":100.5,"d":1.2,"dp":1.2,"h":101,"l":99,"o":100,"pc":99.3}""";

    private static IConfiguration Config(int? ttlSeconds = null)
    {
        var dict = new Dictionary<string, string?> { ["TradingOptions:FinnhubToken"] = "test" };
        if (ttlSeconds.HasValue)
            dict["MarketData:QuoteCacheSeconds"] = ttlSeconds.Value.ToString();
        return new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
    }

    private static FinnhubQuoteProvider Provider(RoutedHttpMessageHandler handler, IConfiguration config) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), config,
            NullLogger<FinnhubQuoteProvider>.Instance);

    [Fact]
    public async Task SecondQuoteWithinTtl_IsServedFromCacheAndMarked()
    {
        var handler = new RoutedHttpMessageHandler().When(_ => true, QuoteJson);
        var sut = Provider(handler, Config());

        var first = await sut.GetQuoteAsync("msft");
        var second = await sut.GetQuoteAsync("MSFT");

        Assert.False(first!.FromCache);
        Assert.True(second!.FromCache);
        // Same payload, same fetch time: the cache does not fabricate "now".
        Assert.Equal(first.AsOfUtc, second.AsOfUtc);
        Assert.Equal(first.CurrentPrice, second.CurrentPrice);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ZeroTtl_DisablesReuse()
    {
        var handler = new RoutedHttpMessageHandler().When(_ => true, QuoteJson);
        var sut = Provider(handler, Config(ttlSeconds: 0));

        var first = await sut.GetQuoteAsync("MSFT");
        var second = await sut.GetQuoteAsync("MSFT");

        Assert.False(first!.FromCache);
        Assert.False(second!.FromCache);
        Assert.Equal(2, handler.Calls);
    }
}
