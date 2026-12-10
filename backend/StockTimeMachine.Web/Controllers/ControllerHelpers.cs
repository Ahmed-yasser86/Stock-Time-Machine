using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using StockTimeMachine.Web.Models.Dto;

namespace StockTimeMachine.Web.Controllers;

// Shared controller plumbing: request validation preludes, SSE framing,
// company mapping, and the operator gate. Every helper preserves the exact
// behavior (messages, status codes, serialization, mapping fallbacks) of the
// inline code it replaces — this file removes duplication, not decisions.
public static class RequestValidation
{
    public static string RequireSymbol(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            throw new InvalidHistoricalDateException("Symbol is required.");
        var trimmed = symbol.Trim();
        // Symbols reach provider URLs and fixed-width columns: letters, digits,
        // dot and dash only (BRK.B is valid), at most 10 characters.
        if (!System.Text.RegularExpressions.Regex.IsMatch(trimmed, "^[A-Za-z0-9.-]{1,10}$"))
            throw new InvalidHistoricalDateException("Symbol must be 1-10 characters of letters, digits, dots or dashes.");
        return trimmed;
    }

    public static DateOnly RequireDate(string? date)
    {
        // Exact, culture-invariant shape: "01/02/2026" must not be guessed as
        // January 2 or February 1 depending on the host locale.
        if (!DateOnly.TryParseExact(date?.Trim(), "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsedDate))
            throw new InvalidHistoricalDateException("Date must be a valid yyyy-MM-dd value.");
        return parsedDate;
    }
}

public static class SseWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task WriteEventAsync(HttpResponse response, string name, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        await response.WriteAsync($"event: {name}\ndata: {json}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }

    // Stage-progress adapter shared by the live streams: services report
    // sequentially, and the callback blocks briefly to preserve wire order
    // (same semantics as the per-controller adapters this replaces), with
    // one hardening the originals lacked: Progress<T> invokes the callback
    // on the thread pool, so a write racing a disconnected or finished
    // response (IOException, ObjectDisposedException) would surface as an
    // unhandled threadpool exception and crash the host. A dead client is
    // not an application failure, so this fire-and-forget sink swallows
    // everything; the service still observes `ct` itself.
    public static IProgress<SnapshotProgress> StageProgress(HttpResponse response, CancellationToken ct) =>
        new Progress<SnapshotProgress>(stage =>
        {
            try
            {
                WriteEventAsync(response, "stage", new
                {
                    stage = stage.Stage,
                    state = stage.State,
                    detail = stage.Detail,
                    count = stage.Count
                }, ct).GetAwaiter().GetResult();
            }
            catch (Exception) { }
        });
}

public static class CompanyMapper
{
    // Directory-fallback chain previously triplicated across controllers:
    // domain entity (when it carries a name) → directory → uppercase stub.
    // The Company? parameter preserves TimeMachineApiController's entity
    // preference; Moves/Hype callers pass nothing and get their exact
    // directory-then-fallback behavior.
    public static CompanySummaryDto Map(ICompanyDirectory directory, string symbol, Company? company = null)
    {
        if (company is not null && !string.IsNullOrEmpty(company.Name))
            return new CompanySummaryDto(company.Symbol, company.Name, company.Cik ?? "", company.Exchange ?? "", company.Sector ?? "");

        if (directory.TryGet(symbol, out var info) && info is not null)
            return new CompanySummaryDto(info.Symbol, info.Name, info.Cik, info.Exchange, info.Sector);

        return new CompanySummaryDto(symbol.ToUpperInvariant(), symbol.ToUpperInvariant(), "", "", "");
    }
}

public static class HypeOperatorGate
{
    // Single home for the operator opt-in check (Hype:HarvestEnabled=true).
    // Disabled by default so product defaults can never change.
    public static bool IsEnabled(IConfiguration config) =>
        string.Equals(config["Hype:HarvestEnabled"], "true", StringComparison.OrdinalIgnoreCase);
}
