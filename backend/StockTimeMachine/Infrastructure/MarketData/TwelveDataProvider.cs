using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace StockTimeMachine;

// Twelve Data daily OHLCV. Free Basic plan: 8 requests/min, 800 credits/day,
// 1 credit per symbol; daily history is complete back to the first trading
// date. adjust=none keeps the raw prices the rest of the app assumes.
public class TwelveDataProvider : IPriceProvider
{
    private const int MaxPoints = 5000;

    private readonly HttpClient _http;
    private readonly ILogger<TwelveDataProvider> _logger;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly AdaptiveRateLimiter _limiter;

    public TwelveDataProvider(HttpClient http, ILogger<TwelveDataProvider> logger, IConfiguration config)
    {
        _http = http;
        _logger = logger;
        _apiKey = config["TwelveData:ApiKey"] ?? "";
        _baseUrl = (config["TwelveData:BaseUrl"] ?? "https://api.twelvedata.com").TrimEnd('/');
        _http.Timeout = TimeSpan.FromSeconds(30);
        _limiter = RateLimiterRegistry.Get("twelvedata", config);
    }

    public async Task<IReadOnlyList<PricePoint>> GetDailyPrices(
        string symbol, DateOnly? asOfDate = null, int days = 365, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            _logger.LogWarning("Twelve Data API key not configured");
            return Array.Empty<PricePoint>();
        }

        var bounded = Math.Clamp(days, 1, MaxPoints);
        await _limiter.AcquireAsync(0, ct);
        // end_date + outputsize returns the last N rows ending at that date,
        // which is exactly the "N days before the decision date" contract.
        var url = $"{_baseUrl}/time_series?symbol={Uri.EscapeDataString(symbol)}" +
                  $"&interval=1day&outputsize={bounded}&adjust=none&apikey={_apiKey}";
        if (asOfDate.HasValue)
            url += $"&end_date={asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        _logger.LogInformation(
            "Fetching daily prices from Twelve Data for {Symbol} ({Days} days ending {AsOf})",
            symbol, bounded, asOfDate?.ToString("yyyy-MM-dd") ?? "today");

        string json;
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if ((int)response.StatusCode == 429)
                throw new RateLimitExceededException("Twelve Data rate limit exceeded.");
            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(ct);
        }
        catch (RateLimitExceededException ex)
        {
            _limiter.ReportThrottled(ex.RetryAfter);
            throw;
        }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException ex)
        {
            throw new ExternalProviderException("Twelve Data request failed.", ex);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ExternalProviderException("Twelve Data returned an unreadable response.", ex);
        }

        using (doc)
        {
            // The API reports quota/auth problems in a 200 body: {"code":...,
            // "message":..., "status":"error"}.
            if (doc.RootElement.TryGetProperty("status", out var status) &&
                string.Equals(status.GetString(), "error", StringComparison.OrdinalIgnoreCase))
            {
                var code = doc.RootElement.TryGetProperty("code", out var c) && c.TryGetInt32(out var ci) ? ci : 0;
                var message = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                if (code == 429)
                {
                    _limiter.ReportThrottled();
                    throw new RateLimitExceededException("Twelve Data rate limit exceeded.");
                }
                _logger.LogWarning("Twelve Data error for {Symbol} ({Code}): {Message}", symbol, code, message);
                return Array.Empty<PricePoint>();
            }

            if (!doc.RootElement.TryGetProperty("values", out var values) ||
                values.ValueKind != JsonValueKind.Array)
            {
                _logger.LogWarning("No price data returned for {Symbol} from Twelve Data", symbol);
                return Array.Empty<PricePoint>();
            }

            var normalized = symbol.Trim().ToUpperInvariant();
            var result = new List<PricePoint>();
            foreach (var row in values.EnumerateArray())
            {
                if (!row.TryGetProperty("datetime", out var dt) ||
                    !DateOnly.TryParseExact(dt.GetString(), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    continue;
                // Defensive: end_date is inclusive, but never trust the boundary.
                if (asOfDate.HasValue && date > asOfDate.Value)
                    continue;
                if (!TryParsePrice(row, "open", out var open) ||
                    !TryParsePrice(row, "high", out var high) ||
                    !TryParsePrice(row, "low", out var low) ||
                    !TryParsePrice(row, "close", out var close) ||
                    !TryParseVolume(row, out var volume))
                {
                    _logger.LogWarning("Skipping malformed price row for {Symbol} on {Date}", symbol, dt.GetString());
                    continue;
                }
                result.Add(new PricePoint
                {
                    CompanySymbol = normalized,
                    Date = date,
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = volume,
                });
            }

            result.Sort((a, b) => b.Date.CompareTo(a.Date));
            if (result.Count > days)
                result.RemoveRange(days, result.Count - days);
            return result;
        }
    }

    private static bool TryParsePrice(JsonElement row, string name, out decimal value)
    {
        value = 0;
        return row.TryGetProperty(name, out var el) &&
               decimal.TryParse(el.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseVolume(JsonElement row, out long value)
    {
        value = 0;
        return row.TryGetProperty("volume", out var el) &&
               long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
