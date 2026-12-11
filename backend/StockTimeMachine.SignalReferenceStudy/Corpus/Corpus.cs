using System.Text.Json;

namespace StockTimeMachine.SignalReferenceStudy;

// One persisted event as exported read-only from the registry snapshot. The
// harness never talks to the database: it reads this frozen shape from a file.
public sealed record CorpusEvent(
    string Id,
    string Symbol,
    DateOnly PeakDate,
    DateOnly DecisionDate,
    string NewsSource,
    double DailyReturnPct,
    IReadOnlyList<string> Flags,
    string Completeness,
    IReadOnlyList<string> Signals,
    string CaseJson);

public sealed class CorpusFormatException : Exception
{
    public CorpusFormatException(string message) : base(message) { }
}

// Parses the JSON array written by scripts/export-reference-corpus.ps1.
// Rows are validated eagerly so a malformed snapshot fails before any model
// call is spent.
public static class CorpusLoader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<CorpusEvent> Load(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new CorpusFormatException("corpus is empty");

        Row[]? rows;
        try
        {
            rows = JsonSerializer.Deserialize<Row[]>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new CorpusFormatException("corpus is not a JSON array of rows: " + ex.Message);
        }
        if (rows is null)
            throw new CorpusFormatException("corpus is null");

        var events = new List<CorpusEvent>(rows.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i] ?? throw Error(i, "row is null");
            var id = Required(row.Id, i, "Id");
            if (!seen.Add(id))
                throw Error(i, $"duplicate event id '{id}'");
            var symbol = Required(row.Symbol, i, "Symbol");
            var peak = ParseDate(row.PeakDate, i, "PeakDate");
            var decision = ParseDate(row.DecisionDate, i, "DecisionDate");
            var caseJson = Required(row.CaseJson, i, "CaseJson");
            try
            {
                using var _ = JsonDocument.Parse(caseJson);
            }
            catch (JsonException ex)
            {
                throw Error(i, "CaseJson is not valid JSON: " + ex.Message);
            }
            events.Add(new CorpusEvent(
                id,
                symbol,
                peak,
                decision,
                row.NewsSource ?? "",
                row.DailyReturnPct,
                SplitFlags(row.FlagsCsv),
                row.Completeness ?? "",
                ParseSignals(row.SignalsJson, i),
                caseJson));
        }
        return events;
    }

    private static IReadOnlyList<string> SplitFlags(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? Array.Empty<string>()
            : csv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    private static IReadOnlyList<string> ParseSignals(string? signalsJson, int index)
    {
        if (string.IsNullOrWhiteSpace(signalsJson))
            return Array.Empty<string>();
        try
        {
            using var doc = JsonDocument.Parse(signalsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                throw Error(index, "SignalsJson is not an array");
            var ids = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.Object &&
                    element.TryGetProperty("SignalId", out var id) &&
                    !string.IsNullOrWhiteSpace(id.GetString()))
                {
                    ids.Add(id.GetString()!);
                }
            }
            return ids.ToArray();
        }
        catch (JsonException ex)
        {
            throw Error(index, "SignalsJson is not valid JSON: " + ex.Message);
        }
    }

    private static string Required(string? value, int index, string field) =>
        string.IsNullOrWhiteSpace(value) ? throw Error(index, $"{field} is required") : value;

    private static DateOnly ParseDate(string? value, int index, string field) =>
        DateOnly.TryParse(value, out var date) ? date : throw Error(index, $"{field} is not a date");

    private static CorpusFormatException Error(int index, string message) =>
        new($"corpus row {index}: {message}");

    private sealed class Row
    {
        public string? Id { get; set; }
        public string? Symbol { get; set; }
        public string? PeakDate { get; set; }
        public string? DecisionDate { get; set; }
        public string? NewsSource { get; set; }
        public double DailyReturnPct { get; set; }
        public string? FlagsCsv { get; set; }
        public string? Completeness { get; set; }
        public string? SignalsJson { get; set; }
        public string? CaseJson { get; set; }
    }
}
