namespace StockTimeMachine;

// Benchmark catalog for aftermath adjustment. SPY is the market leg; each
// company sector maps to its SPDR sector ETF so a sector-adjusted figure can
// be reported beside the market-adjusted one. Pure lookup, no IO.
public static class SectorBenchmarks
{
    public const string Market = "SPY";

    private static readonly Dictionary<string, string> BySector = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Technology"] = "XLK",
        ["Communication Services"] = "XLC",
        ["Consumer Discretionary"] = "XLY",
        ["Consumer Staples"] = "XLP",
        ["Financials"] = "XLF",
        ["Health Care"] = "XLV",
        ["Energy"] = "XLE",
        ["Industrials"] = "XLI",
        ["Materials"] = "XLB",
        ["Utilities"] = "XLU",
        ["Real Estate"] = "XLRE",
    };

    public static string? EtfForSector(string? sector) =>
        !string.IsNullOrWhiteSpace(sector) && BySector.TryGetValue(sector.Trim(), out var etf)
            ? etf
            : null;
}

// One case fed into the aftermath math: the frozen reaction closes plus the
// stock and benchmark closes available for that symbol around the peak.
// Benchmark rows are keyed by trading date so alignment is an inner join.
public sealed record AftermathCaseData(
    string CaseId,
    string Symbol,
    DateOnly PeakDate,
    IReadOnlyList<HypeCaseReaction> Reaction,
    IReadOnlyList<PricePoint> StockPrices,
    IReadOnlyDictionary<DateOnly, decimal> MarketPrices,
    IReadOnlyDictionary<DateOnly, decimal>? SectorPrices,
    string? SectorBenchmark = null);

// Aggregate aftermath figure. The +5 trading-day horizon is primary; the
// variable first→last window is kept as a labeled secondary. Adjustment is
// explicit: market-model | market-adjusted | unadjusted | unreliable.
public sealed record AftermathAnalysis(
    int CasesConsidered,
    int HorizonTradingDays,
    int CasesAtHorizon,
    int CasesIncompleteHorizon,
    decimal? MedianHorizonMovePct,
    decimal? HorizonObservedHighPct,
    decimal? HorizonObservedLowPct,
    int CasesWithVariableWindow,
    decimal? MedianVariableMovePct,
    string AdjustmentStatus,
    int CasesMarketAdjusted,
    int CasesSectorAdjusted,
    int CasesMarketModel,
    decimal? MedianMarketAdjustedPct,
    decimal? MedianSectorAdjustedPct,
    decimal? MedianMarketModelArPct,
    string MarketBenchmarkSymbol,
    IReadOnlyList<string> SectorBenchmarkSymbols,
    double? MedianBeta,
    double? MedianR2,
    double? MedianBetaStandardError,
    string? Limitation,
    // Median aligned stock/benchmark return pairs behind the estimation fit;
    // 0 when no case had both series. Exposed so the window convention and
    // the degradation thresholds are observable, not inferred.
    int MedianEstimationPairs = 0);

// Pure aftermath math over already-loaded rows. Primary figure: stock return
// from the last close at/before the peak to the close 5 trading days later.
// Adjustment order is market (SPY) first, sector ETF alongside, then the
// market model (OLS alpha/beta estimated strictly before the event window).
// Alignment is an inner join on trading date; a missing benchmark day drops
// that pair and is never forward-filled. Thin data degrades to a labeled
// unadjusted number instead of an invented one.
public static class AftermathAnalyzer
{
    public const int HorizonTradingDays = 5;
    public const int EstimationDays = 120;
    public const int EstimationGapDays = 5;
    // First estimation return starts this many trading days before the peak;
    // with the gap, returns are realized on [peak−124, peak−5].
    public const int EstimationStartOffset = 125;
    public const int MinEstimationPairsMarketModel = 60;
    public const int MinEstimationPairsMarketAdjusted = 20;
    public const int MinEventBenchmarkDays = 3;

    // Return-start indices for the estimation window: exactly 120 returns when
    // enough history exists, ending EstimationGapDays before the peak. Public
    // so the convention is pinned by a boundary test instead of prose.
    public static (int Start, int End) EstimationReturnIndexRange(int peakIndex)
    {
        var start = Math.Max(0, peakIndex - EstimationStartOffset);
        var end = peakIndex - EstimationGapDays - 1;
        return (start, end);
    }

    public static AftermathAnalysis Analyze(IReadOnlyList<AftermathCaseData> cases)
    {
        if (cases is null || cases.Count == 0)
            return Empty();

        var horizonMoves = new List<decimal>();
        var variableMoves = new List<decimal>();
        var marketAdjusted = new List<decimal>();
        var sectorAdjusted = new List<decimal>();
        var marketModelAr = new List<decimal>();
        var betas = new List<double>();
        var r2s = new List<double>();
        var betaSes = new List<double>();
        var sectorBenchmarks = new List<string>();
        var estimationPairs = new List<int>();
        var incompleteHorizon = 0;
        var bestPairs = 0;
        var benchmarkAvailable = false;
        string? modelUnavailable = null;

        foreach (var c in cases)
        {
            var stock = c.StockPrices
                .Where(p => p.Close != 0)
                .GroupBy(p => p.Date)
                .ToDictionary(g => g.Key, g => g.Last().Close);
            var dates = stock.Keys.OrderBy(d => d).ToList();

            var variable = VariableWindowMove(c.Reaction);
            if (variable.HasValue)
                variableMoves.Add(variable.Value);

            if (c.MarketPrices.Count > 0)
                benchmarkAvailable = true;
            if (!string.IsNullOrWhiteSpace(c.SectorBenchmark) &&
                c.SectorPrices is { Count: > 0 } &&
                !sectorBenchmarks.Contains(c.SectorBenchmark!, StringComparer.Ordinal))
            {
                sectorBenchmarks.Add(c.SectorBenchmark!);
            }

            // Baseline is the last close at or before the peak; a case with no
            // such close cannot state a horizon return honestly.
            var peakIndex = -1;
            for (var i = 0; i < dates.Count; i++)
                if (dates[i] <= c.PeakDate)
                    peakIndex = i;
            if (peakIndex < 0)
            {
                incompleteHorizon++;
                continue;
            }

            var postDates = dates.Skip(peakIndex + 1).Take(HorizonTradingDays).ToList();
            var (pairs, fit) = Estimate(stock, dates, peakIndex, c.MarketPrices);
            bestPairs = Math.Max(bestPairs, pairs);
            estimationPairs.Add(pairs);
            if (postDates.Count < HorizonTradingDays)
            {
                incompleteHorizon++;
                continue;
            }

            var baselineDate = dates[peakIndex];
            var horizonDate = postDates[^1];
            var horizonMove = (stock[horizonDate] / stock[baselineDate] - 1m) * 100m;
            horizonMoves.Add(horizonMove);

            var eventBenchmarkDays = dates
                .Where(d => d > c.PeakDate && d <= horizonDate)
                .Count(c.MarketPrices.ContainsKey);
            var marketStart = c.MarketPrices.TryGetValue(baselineDate, out var m0) ? m0 : 0m;
            var marketEnd = c.MarketPrices.TryGetValue(horizonDate, out var m1) ? m1 : 0m;
            var hasMarketEvent = marketStart != 0m && marketEnd != 0m;
            var marketEventReturn = hasMarketEvent ? (double)(marketEnd / marketStart - 1m) : (double?)null;

            decimal? marketAdj = null;
            if (pairs >= MinEstimationPairsMarketAdjusted &&
                eventBenchmarkDays >= MinEventBenchmarkDays && marketEventReturn.HasValue)
            {
                marketAdj = horizonMove - (decimal)(marketEventReturn.Value * 100);
                marketAdjusted.Add(marketAdj.Value);
            }

            // Sector is reported only alongside a market-adjusted figure: a
            // sector number under an "unadjusted" label would contradict it.
            if (marketAdj.HasValue &&
                c.SectorPrices is { Count: > 0 } sector &&
                c.SectorPrices.TryGetValue(baselineDate, out var s0) &&
                c.SectorPrices.TryGetValue(horizonDate, out var s1) && s0 != 0m)
            {
                var sectorReturn = (double)(s1 / s0 - 1m);
                sectorAdjusted.Add(horizonMove - (decimal)(sectorReturn * 100));
            }

            if (pairs >= MinEstimationPairsMarketModel &&
                eventBenchmarkDays >= MinEventBenchmarkDays &&
                fit is not null && marketEventReturn.HasValue)
            {
                // Alpha is a DAILY intercept: over the 5-day horizon the
                // expected return is 5·alpha + beta·Rm, not alpha + beta·Rm.
                var expected = (HorizonTradingDays * fit.Alpha + fit.Beta * marketEventReturn.Value) * 100;
                marketModelAr.Add(horizonMove - (decimal)expected);
                betas.Add(fit.Beta);
                r2s.Add(fit.R2);
                betaSes.Add(fit.BetaSe);
            }
            else if (pairs >= MinEstimationPairsMarketModel)
            {
                // Distinguish why the fit is missing so the limitation text
                // never blames a pair shortage that does not exist.
                modelUnavailable ??= fit is null
                    ? "Market model could not be estimated from the available benchmark returns (zero benchmark variance or a degenerate series)."
                    : "Market model estimation was available but the event window had too few aligned benchmark closes.";
            }
        }

        var medianBeta = MedianDouble(betas);
        var medianR2 = MedianDouble(r2s);
        var medianSe = MedianDouble(betaSes);
        string status;
        if (marketModelAr.Count > 0)
        {
            var unreliable = medianR2 is { } r && r < 0.05 ||
                medianBeta is { } b && (b < 0.3 || b > 3) ||
                medianSe is { } se && medianBeta is { } mb && se > 0.5 * Math.Abs(mb);
            status = unreliable ? "unreliable" : "market-model";
        }
        else if (marketAdjusted.Count > 0)
        {
            status = "market-adjusted";
        }
        else
        {
            status = "unadjusted";
        }

        return new AftermathAnalysis(
            cases.Count,
            HorizonTradingDays,
            horizonMoves.Count,
            incompleteHorizon,
            Median(horizonMoves),
            horizonMoves.Count == 0 ? null : Math.Round(horizonMoves.Max(), 2),
            horizonMoves.Count == 0 ? null : Math.Round(horizonMoves.Min(), 2),
            variableMoves.Count,
            Median(variableMoves),
            status,
            marketAdjusted.Count,
            sectorAdjusted.Count,
            marketModelAr.Count,
            Median(marketAdjusted),
            Median(sectorAdjusted),
            Median(marketModelAr),
            SectorBenchmarks.Market,
            sectorBenchmarks,
            medianBeta,
            medianR2,
            medianSe,
            Limitation(status, benchmarkAvailable, bestPairs, incompleteHorizon, medianR2, medianBeta, medianSe, modelUnavailable),
            MedianInt(estimationPairs));
    }

    // Variable window kept as the labeled secondary figure: first→last
    // recorded close, exactly as before. Never mixed into the horizon number.
    private static decimal? VariableWindowMove(IReadOnlyList<HypeCaseReaction>? reaction)
    {
        if (reaction is null || reaction.Count < 2)
            return null;
        var ordered = reaction.OrderBy(r => r.Date).ToList();
        if (ordered[0].Close == 0)
            return null;
        return Math.Round((ordered[^1].Close - ordered[0].Close) / ordered[0].Close * 100m, 2);
    }

    private sealed record Ols(double Alpha, double Beta, double R2, double BetaSe);

    // Estimation window is strictly pre-event: return starts run from
    // peakIndex−125 to peakIndex−6, so returns are realized on
    // [peak−124, peak−5] and the 5-day gap is structural. The guard re-checks
    // the gap by index (not just by date) so an indexing change cannot quietly
    // pull event-window rows into the fit.
    private static (int Pairs, Ols? Fit) Estimate(
        IReadOnlyDictionary<DateOnly, decimal> stock,
        IReadOnlyList<DateOnly> dates,
        int peakIndex,
        IReadOnlyDictionary<DateOnly, decimal> market)
    {
        if (market.Count == 0)
            return (0, null);
        var (start, end) = EstimationReturnIndexRange(peakIndex);
        var pairs = new List<(double X, double Y)>();
        for (var i = start; i <= end && i + 1 < dates.Count; i++)
        {
            if (peakIndex - (i + 1) < EstimationGapDays || dates[i + 1] >= dates[peakIndex])
                throw new InvalidOperationException("Estimation window overlapped the event gap.");
            if (!market.TryGetValue(dates[i], out var m0) ||
                !market.TryGetValue(dates[i + 1], out var m1) || m0 == 0m)
            {
                continue;
            }
            var s0 = stock[dates[i]];
            var s1 = stock[dates[i + 1]];
            if (s0 == 0m)
                continue;
            pairs.Add(((double)(m1 / m0 - 1m), (double)(s1 / s0 - 1m)));
            if (pairs.Count >= EstimationDays)
                break;
        }
        return (pairs.Count, Fit(pairs));
    }

    private static Ols? Fit(IReadOnlyList<(double X, double Y)> pairs)
    {
        var n = pairs.Count;
        if (n < 3)
            return null;
        double meanX = pairs.Average(p => p.X);
        double meanY = pairs.Average(p => p.Y);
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
        var betaSe = Math.Sqrt(sse / (n - 2) / sxx);
        return new Ols(alpha, beta, r2, betaSe);
    }

    private static string? Limitation(
        string status, bool benchmarkAvailable, int bestPairs, int incomplete,
        double? medianR2, double? medianBeta, double? medianSe, string? modelUnavailable)
    {
        var parts = new List<string>();
        if (!benchmarkAvailable)
            parts.Add("Benchmark series unavailable; figures are raw and labeled unadjusted.");
        else if (bestPairs < MinEstimationPairsMarketAdjusted)
            parts.Add($"Insufficient estimation pairs (best {bestPairs} < {MinEstimationPairsMarketAdjusted}); figures are raw and labeled unadjusted.");
        else if (status is "market-adjusted")
            parts.Add((modelUnavailable ??
                $"Insufficient estimation pairs for the market model (best {bestPairs} < {MinEstimationPairsMarketModel}).") +
                " Showing market-adjusted returns only.");
        if (status == "unreliable")
        {
            var reasons = new List<string>();
            if (medianR2 is { } r && r < 0.05) reasons.Add($"R² {r:0.###} < 0.05");
            if (medianBeta is { } b && (b < 0.3 || b > 3)) reasons.Add($"beta {b:0.###} outside [0.3, 3]");
            if (medianSe is { } se && medianBeta is { } mb && se > 0.5 * Math.Abs(mb))
                reasons.Add($"SE(beta) {se:0.###} > 0.5·|beta|");
            parts.Add("Market model flagged unreliable (" + string.Join("; ", reasons) + ").");
        }
        if (incomplete > 0)
            parts.Add($"{incomplete} case(s) had fewer than {HorizonTradingDays} post-peak closes and are excluded from the horizon figure (never padded).");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private static AftermathAnalysis Empty() => new(
        0, HorizonTradingDays, 0, 0, null, null, null, 0, null,
        "unadjusted", 0, 0, 0, null, null, null,
        SectorBenchmarks.Market, Array.Empty<string>(), null, null, null, null, 0);

    private static decimal? Median(List<decimal> values)
    {
        if (values.Count == 0)
            return null;
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        var median = sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2m;
        return Math.Round(median, 2);
    }

    private static double? MedianDouble(List<double> values)
    {
        if (values.Count == 0)
            return null;
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    private static int MedianInt(List<int> values)
    {
        if (values.Count == 0)
            return 0;
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
