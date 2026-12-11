using System.Globalization;
using System.Text.Json;

namespace StockTimeMachine.AttributionStudy;

// One row of the read-only registry export. Only the fields the review packet
// can legitimately use are read: the post-event columns (daily return, reaction
// series) are never copied into this record, so they cannot leak downstream.
public sealed record RegistryCase(string Id, string Symbol, DateOnly PeakDate, string CaseJson)
{
    public HypeCaseDetail? TryReadDetail() =>
        HypeCaseLibrary.TryReadDetail(new HypeCase
        {
            Id = Id,
            CompanySymbol = Symbol,
            PeakDate = PeakDate,
            CaseJson = CaseJson,
        });
}

// Reads the JSON produced by scripts/export-reference-corpus.ps1 (a plain
// SELECT over the persisted hype-case registry). No database access lives here:
// the export itself needs a live SQL Server and is a separate, read-only step.
public static class RegistrySnapshot
{
    public static IReadOnlyList<RegistryCase> Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("registry snapshot not found: " + path, path);
        return Parse(File.ReadAllText(path));
    }

    public static IReadOnlyList<RegistryCase> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new FormatException("registry snapshot must be a JSON array of hype-case rows");

        var rows = new List<RegistryCase>();
        foreach (var row in document.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
                continue;
            var id = Text(row, "Id", "id");
            var symbol = Text(row, "Symbol", "symbol", "CompanySymbol", "companySymbol");
            var peakText = Text(row, "PeakDate", "peakDate");
            var caseJson = Text(row, "CaseJson", "caseJson");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(caseJson))
                continue;
            var peak = DateOnly.TryParse(peakText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : default;
            rows.Add(new RegistryCase(id, symbol, peak, caseJson));
        }
        return rows;
    }

    private static string Text(JsonElement row, params string[] names)
    {
        foreach (var name in names)
        {
            if (row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString() ?? "";
        }
        return "";
    }
}
