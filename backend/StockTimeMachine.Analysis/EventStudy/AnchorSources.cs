namespace StockTimeMachine.Analysis.EventStudy;

public sealed record AnchorLoadResult(IReadOnlyList<AnchorRecord> Anchors, bool Available, string Status);

// Anchor abstraction. The live implementations are deliberately absent from
// this worktree (no SQL Server, no EDGAR network): a source either returns
// dated records or says NEEDS-LIVE. It never invents a date.
public interface IAnchorSource
{
    AnchorLoadResult Load(string symbol, DateOnly from, DateOnly to);
}

public sealed class FixtureAnchorSource : IAnchorSource
{
    private readonly IReadOnlyList<AnchorRecord> _anchors;

    public FixtureAnchorSource(IReadOnlyList<AnchorRecord> anchors) => _anchors = anchors;

    public AnchorLoadResult Load(string symbol, DateOnly from, DateOnly to)
    {
        var matches = _anchors
            .Where(a => string.Equals(a.Symbol, symbol, StringComparison.Ordinal) && a.Date >= from && a.Date <= to)
            .OrderBy(a => a.Date)
            .ThenBy(a => a.SourceId, StringComparer.Ordinal)
            .ToArray();
        return new AnchorLoadResult(matches, true, $"fixture anchors: {matches.Length}");
    }
}

// Offline export format: symbol|date|kind|sourceId (one record per line).
// Produced by the documented live query; the header and malformed lines are
// ignored. A missing file is an unavailable source, not an empty event set.
public sealed class CsvAnchorSource : IAnchorSource
{
    private readonly string _path;

    public CsvAnchorSource(string path) => _path = path;

    public AnchorLoadResult Load(string symbol, DateOnly from, DateOnly to)
    {
        if (!File.Exists(_path))
            return new AnchorLoadResult(
                Array.Empty<AnchorRecord>(),
                false,
                $"NEEDS-LIVE: anchor export '{_path}' is absent; run the documented EDGAR/SecFilings command.");

        var anchors = new List<AnchorRecord>();
        foreach (var line in File.ReadLines(_path))
        {
            var parts = line.Split('|');
            if (parts.Length < 4)
                continue;
            if (!string.Equals(parts[0].Trim(), symbol, StringComparison.Ordinal))
                continue;
            if (!DateOnly.TryParse(parts[1].Trim(), out var date) || date < from || date > to)
                continue;
            if (!Enum.TryParse<AnchorKind>(parts[2].Trim(), ignoreCase: true, out var kind))
                continue;
            anchors.Add(new AnchorRecord(symbol, date, kind, parts[3].Trim()));
        }
        return new AnchorLoadResult(anchors.OrderBy(a => a.Date).ToArray(), true, $"csv anchors: {anchors.Count}");
    }
}

public sealed class UnavailableAnchorSource : IAnchorSource
{
    private readonly string _reason;

    public UnavailableAnchorSource(string reason) => _reason = reason;

    public AnchorLoadResult Load(string symbol, DateOnly from, DateOnly to) =>
        new(Array.Empty<AnchorRecord>(), false, $"NEEDS-LIVE: {_reason}");
}
