using Microsoft.Extensions.Configuration;

namespace StockTimeMachine;

public class NewsProviderFactory : INewsProviderFactory
{
    private readonly Dictionary<string, Func<INewsProvider>> _byKey;
    private readonly NewsSource _defaultSource;

    public NewsProviderFactory(
        GdeltNewsProvider gdelt,
        GdeltCloudNewsProvider gdeltCloud,
        AlphaVantageNewsProvider alphaVantage,
        MarketAuxNewsProvider marketAux,
        IConfiguration config)
    {
        _byKey = new Dictionary<string, Func<INewsProvider>>(StringComparer.Ordinal)
        {
            [NewsSourceKey.Gdelt] = () => gdelt,
            [NewsSourceKey.GdeltCloud] = () =>
                // GDELT Cloud requires a server-side key (Gdelt:ApiKey, Bearer
                // auth). Without it the request fails loudly here - the keyless
                // Project API is a separate explicit source ("gdelt"), never a
                // silent substitute.
                gdeltCloud.IsConfigured
                    ? gdeltCloud
                    : throw new ExternalProviderException(
                        "The gdelt-cloud news source requires a configured Gdelt:ApiKey. Select gdelt instead or configure the key."),
            [NewsSourceKey.AlphaVantage] = () => alphaVantage,
            [NewsSourceKey.MarketAux] = () => marketAux,
        };
        _defaultSource = NewsSource.ForSelection(config["News:DefaultSource"]);
    }

    public INewsProvider Get(string? source) =>
        string.IsNullOrWhiteSpace(source) ? Default() : _byKey[NewsSource.ForSelection(source).Key]();

    public INewsProvider Default() => _byKey[_defaultSource.Key]();

    public string DefaultSource => _defaultSource.Key;
}
