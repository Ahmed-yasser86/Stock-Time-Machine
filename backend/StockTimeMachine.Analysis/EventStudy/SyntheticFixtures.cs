namespace StockTimeMachine.Analysis.EventStudy;

// Deterministic synthetic corpora with a known answer. They validate the
// harness (does it find a signal that is there, does it stay calm when there is
// none); they are never evidence about the product.
public static class SyntheticFixtures
{
    public static PriceSeries PricesFromReturns(
        string symbol,
        IReadOnlyList<double> returns,
        double start = 100,
        DateOnly? firstDate = null)
    {
        var date = firstDate ?? new DateOnly(2025, 1, 2);
        var bars = new List<(DateOnly Date, double Close)> { (date, start) };
        var price = start;
        foreach (var r in returns)
        {
            date = date.AddDays(1);
            price *= 1 + r;
            bars.Add((date, price));
        }
        return PriceSeries.FromBars(symbol, bars);
    }

    public static EventStudyInput Planted(ulong seed = 20261211) => Build(seed, planted: true);

    public static EventStudyInput Null(ulong seed = 20261211) => Build(seed, planted: false);

    private static EventStudyInput Build(ulong seed, bool planted)
    {
        const int companies = 64;
        const int days = 700;
        var rng = new SeededRandom(seed);
        var firstDate = new DateOnly(2024, 1, 1);

        double Gaussian()
        {
            var u1 = Math.Max(1e-12, rng.NextDouble());
            var u2 = rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        var marketReturns = new double[days - 1];
        for (var i = 0; i < marketReturns.Length; i++)
            marketReturns[i] = 0.0003 + 0.01 * Gaussian();
        var market = PricesFromReturns("MARKET", marketReturns, firstDate: firstDate);

        var stocks = new Dictionary<string, PriceSeries>(StringComparer.Ordinal);
        var anchors = new List<AnchorRecord>();
        var scores = new Dictionary<(string Symbol, DateOnly Date), double>();

        for (var c = 0; c < companies; c++)
        {
            var symbol = $"C{c:00}";
            var beta = 0.7 + 0.8 * rng.NextDouble();
            var alpha = 0.0002 * Gaussian();
            var idiosyncratic = 0.009 + 0.011 * rng.NextDouble();
            var returns = new double[days - 1];
            for (var i = 0; i < returns.Length; i++)
                returns[i] = alpha + beta * marketReturns[i] + idiosyncratic * Gaussian();
            var series = PricesFromReturns(symbol, returns, firstDate: firstDate);
            stocks[symbol] = series;

            var eventIndex = 180;
            while (eventIndex < days - 12)
            {
                var anchorDate = series.Dates[eventIndex];
                anchors.Add(new AnchorRecord(symbol, anchorDate, AnchorKind.SecFiling, $"{symbol}-{eventIndex}"));

                // The planted score is the true CAR plus noise; the null score
                // is independent noise. Both are attached as pre-event values.
                double trueCar = 0;
                for (var j = eventIndex + 1; j <= eventIndex + MarketModelStudy.EventWindowEnd; j++)
                {
                    var stockReturn = series.CloseAt(j) / series.CloseAt(j - 1) - 1;
                    var marketReturn = market.CloseAt(j) / market.CloseAt(j - 1) - 1;
                    trueCar += stockReturn - (alpha + beta * marketReturn);
                }
                scores[(symbol, anchorDate)] = planted
                    ? trueCar / 0.02 + 0.45 * Gaussian()
                    : Gaussian();

                eventIndex += 38 + rng.NextInt(9);
            }
        }

        return new EventStudyInput(
            planted ? "synthetic-planted" : "synthetic-null",
            market,
            stocks,
            anchors,
            scores,
            "explicit fixture market series");
    }
}
