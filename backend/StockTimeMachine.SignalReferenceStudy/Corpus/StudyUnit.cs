using System.Security.Cryptography;
using System.Text;

namespace StockTimeMachine.SignalReferenceStudy;

// One judged unit: a persisted event plus one stated trigger that fired on it.
public sealed record StudyUnit(string UnitId, CorpusEvent Event, string SignalId);

// Deterministic, order-independent sample. Units are sorted by id and ranked
// by SHA-256(seed|id), so the same seed always yields the same sample and the
// input order cannot influence it.
public static class EventSelector
{
    public static IReadOnlyList<StudyUnit> Select(IReadOnlyList<CorpusEvent> events, int count, int seed)
    {
        if (events is null)
            throw new ArgumentNullException(nameof(events));
        if (count <= 0)
            return Array.Empty<StudyUnit>();

        return events
            .Where(e => e is not null)
            .SelectMany(e => e.Signals
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .Select(s => new StudyUnit($"{e.Id}#{s}", e, s)))
            .GroupBy(u => u.UnitId, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(u => u.UnitId, StringComparer.Ordinal)
            .Select(u => (Unit: u, Rank: Rank(seed, u.UnitId)))
            .OrderBy(x => x.Rank, StringComparer.Ordinal)
            .ThenBy(x => x.Unit.UnitId, StringComparer.Ordinal)
            .Take(count)
            .Select(x => x.Unit)
            .OrderBy(u => u.UnitId, StringComparer.Ordinal)
            .ToList();
    }

    public static string Rank(int seed, string unitId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{seed}|{unitId}")));
}
