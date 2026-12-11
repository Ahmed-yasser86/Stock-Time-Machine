namespace StockTimeMachine.Analysis.EventStudy;

// Market model and CAR. Estimation is strictly pre-event with a structural
// gap: return starts run from eventIndex-125 to eventIndex-6, so the last
// estimation return is realized on eventIndex-5 and the event window
// [eventIndex+1, eventIndex+5] is never used to fit. The guard re-checks the
// gap by index, not only by date.
public static class MarketModelStudy
{
    public const int EstimationStartOffset = 125;
    public const int EstimationDays = 120;
    public const int GapDays = 5;
    public const int EventWindowStart = 1;
    public const int EventWindowEnd = 5;
    public const int MinEstimationPairs = 60;
    public const int MinEventBenchmarkDays = 3;

    public static (int Start, int End) EstimationReturnIndexRange(
        int eventIndex,
        int startOffset = EstimationStartOffset,
        int gapDays = GapDays)
    {
        var start = Math.Max(0, eventIndex - startOffset);
        var end = eventIndex - gapDays - 1;
        return (start, end);
    }

    // OLS r_stock = alpha + beta * r_market + epsilon. Same arithmetic as the
    // production aftermath estimator, reimplemented here so the study is
    // isolated from production behavior.
    public static MarketModelFit? Fit(IReadOnlyList<(double Market, double Stock)> pairs)
    {
        var n = pairs.Count;
        if (n < 3)
            return null;
        double meanX = 0, meanY = 0;
        foreach (var (x, y) in pairs)
        {
            meanX += x;
            meanY += y;
        }
        meanX /= n;
        meanY /= n;
        double sxx = 0, sxy = 0, syy = 0;
        foreach (var (x, y) in pairs)
        {
            sxx += (x - meanX) * (x - meanX);
            sxy += (x - meanX) * (y - meanY);
            syy += (y - meanY) * (y - meanY);
        }
        if (sxx <= 0)
            return null;
        var beta = sxy / sxx;
        var alpha = meanY - beta * meanX;
        double sse = 0;
        foreach (var (x, y) in pairs)
        {
            var residual = y - (alpha + beta * x);
            sse += residual * residual;
        }
        var r2 = syy > 0 ? 1 - sse / syy : 0;
        var betaSe = n > 2 ? Math.Sqrt(sse / (n - 2) / sxx) : double.NaN;
        return new MarketModelFit(alpha, beta, r2, betaSe);
    }

    public static CarOutcome Car(
        PriceSeries stock,
        PriceSeries market,
        int eventIndex,
        EventStudyOptions? options = null)
    {
        var o = options ?? EventStudyOptions.Default;
        if (eventIndex < 0 || eventIndex >= stock.Count)
            return CarOutcome.Excluded("event-outside-price-history");

        var dates = stock.Dates;
        var (start, end) = EstimationReturnIndexRange(eventIndex, o.EstimationStartOffset, o.GapDays);
        var pairs = new List<(double Market, double Stock)>();
        for (var i = start; i <= end && i + 1 < stock.Count; i++)
        {
            if (eventIndex - (i + 1) < o.GapDays || i + 1 >= eventIndex)
                throw new InvalidOperationException("Estimation window overlapped the event gap.");
            if (!market.TryIndex(dates[i], out var m0Index) ||
                !market.TryIndex(dates[i + 1], out var m1Index))
                continue;
            var marketPrevious = market.CloseAt(m0Index);
            var marketCurrent = market.CloseAt(m1Index);
            var stockPrevious = stock.CloseAt(i);
            var stockCurrent = stock.CloseAt(i + 1);
            if (marketPrevious <= 0 || stockPrevious <= 0)
                continue;
            pairs.Add((marketCurrent / marketPrevious - 1, stockCurrent / stockPrevious - 1));
            if (pairs.Count >= o.EstimationDays)
                break;
        }

        if (pairs.Count < o.MinEstimationPairs)
            return CarOutcome.Excluded("insufficient-estimation-pairs", pairs.Count);

        if (Fit(pairs) is not { } fit)
            return CarOutcome.Excluded("degenerate-estimation-fit", pairs.Count);

        double car = 0;
        var eventMarketDays = 0;
        for (var j = eventIndex + o.EventWindowStart; j <= eventIndex + o.EventWindowEnd && j < stock.Count; j++)
        {
            if (j - 1 < 0)
                continue;
            if (!market.TryIndex(dates[j], out var marketIndex) ||
                !market.TryIndex(dates[j - 1], out var marketPreviousIndex))
                continue;
            var marketPrevious = market.CloseAt(marketPreviousIndex);
            var marketCurrent = market.CloseAt(marketIndex);
            var stockPrevious = stock.CloseAt(j - 1);
            var stockCurrent = stock.CloseAt(j);
            if (marketPrevious <= 0 || stockPrevious <= 0)
                continue;
            var stockReturn = stockCurrent / stockPrevious - 1;
            var marketReturn = marketCurrent / marketPrevious - 1;
            car += stockReturn - (fit.Alpha + fit.Beta * marketReturn);
            eventMarketDays++;
        }

        if (eventMarketDays < o.MinEventBenchmarkDays)
            return CarOutcome.Excluded("insufficient-event-benchmark-days", pairs.Count, eventMarketDays);

        return new CarOutcome(true, "included", car, pairs.Count, eventMarketDays, fit.Alpha, fit.Beta, fit.R2);
    }
}
