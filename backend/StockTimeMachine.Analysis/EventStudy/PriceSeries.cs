namespace StockTimeMachine.Analysis.EventStudy;

// Immutable daily close series indexed by trading date. Bars are sorted and a
// repeated date keeps the last write (the same rule an export with duplicate
// rows needs). This is the alignment unit of the study: an inner join against
// the benchmark is a date lookup, never a forward fill.
public sealed class PriceSeries
{
    private readonly DateOnly[] _dates;
    private readonly double[] _closes;
    private readonly Dictionary<DateOnly, int> _index;

    private PriceSeries(string symbol, DateOnly[] dates, double[] closes)
    {
        Symbol = symbol;
        _dates = dates;
        _closes = closes;
        _index = new Dictionary<DateOnly, int>(dates.Length);
        for (var i = 0; i < dates.Length; i++)
            _index[dates[i]] = i;
    }

    public string Symbol { get; }
    public int Count => _dates.Length;
    public IReadOnlyList<DateOnly> Dates => _dates;

    public double CloseAt(int index) => _closes[index];

    public bool TryIndex(DateOnly date, out int index) => _index.TryGetValue(date, out index);

    public static PriceSeries FromBars(string symbol, IEnumerable<(DateOnly Date, double Close)> bars)
    {
        var byDate = new SortedDictionary<DateOnly, double>();
        foreach (var (date, close) in bars)
            if (double.IsFinite(close))
                byDate[date] = close;
        return new PriceSeries(symbol, byDate.Keys.ToArray(), byDate.Values.ToArray());
    }
}

// Equal-weight market proxy. When SPY is absent from an export, each date's
// market return is the mean of the returns of the symbols that traded that
// date; the series is then compounded into an index. The proxy is disclosed in
// every result and is not a substitute for SPY in a confirmatory run.
public static class MarketProxy
{
    public static PriceSeries EqualWeight(IEnumerable<PriceSeries> stocks, string symbol = "EW-MARKET")
    {
        var seriesList = stocks.ToList();
        var returns = new SortedDictionary<DateOnly, (double Sum, int Count)>();
        foreach (var series in seriesList)
        {
            for (var i = 1; i < series.Count; i++)
            {
                var previous = series.CloseAt(i - 1);
                var current = series.CloseAt(i);
                if (previous <= 0 || current <= 0)
                    continue;
                var date = series.Dates[i];
                var accumulator = returns.TryGetValue(date, out var existing) ? existing : (0.0, 0);
                returns[date] = (accumulator.Item1 + current / previous - 1, accumulator.Item2 + 1);
            }
        }

        var bars = new List<(DateOnly Date, double Close)>();
        var firstDate = seriesList.Select(s => s.Count == 0 ? (DateOnly?)null : s.Dates[0]).Min();
        if (returns.Count == 0 || firstDate is null)
            return PriceSeries.FromBars(symbol, bars);

        var level = 100.0;
        bars.Add((firstDate.Value, level));
        foreach (var (date, value) in returns)
        {
            if (date <= firstDate.Value)
                continue;
            level *= 1 + value.Sum / value.Count;
            bars.Add((date, level));
        }
        return PriceSeries.FromBars(symbol, bars);
    }
}
