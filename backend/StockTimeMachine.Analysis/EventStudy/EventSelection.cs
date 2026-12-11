namespace StockTimeMachine.Analysis.EventStudy;

// Overlap purging. Per company, events are kept in date order and a candidate
// is dropped when its full span [index-125, index+5] intersects an already
// kept span. Cross-company overlap is allowed: different securities.
public static class EventSelection
{
    public static PurgeOutcome Purge(
        IReadOnlyList<EventCandidate> candidates,
        int spanStartOffset = MarketModelStudy.EstimationStartOffset,
        int spanEndOffset = MarketModelStudy.EventWindowEnd)
    {
        var kept = new List<EventCandidate>();
        var dropped = 0;
        foreach (var group in candidates
                     .GroupBy(c => c.Symbol)
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var spans = new List<(int Start, int End)>();
            foreach (var candidate in group.OrderBy(c => c.Index).ThenBy(c => c.Date))
            {
                var start = candidate.Index - spanStartOffset;
                var end = candidate.Index + spanEndOffset;
                if (spans.Any(s => start <= s.End && s.Start <= end))
                {
                    dropped++;
                    continue;
                }
                spans.Add((start, end));
                kept.Add(candidate);
            }
        }
        return new PurgeOutcome(kept, dropped);
    }
}
