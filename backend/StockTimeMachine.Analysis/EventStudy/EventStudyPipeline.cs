namespace StockTimeMachine.Analysis.EventStudy;

// The study pipeline. Everything before the result is fixed by the
// pre-registration: anchor mapping, minimum-data exclusion, purging, matched
// controls, temporal split, metrics, permutation nulls, cluster bootstrap and
// BH-FDR over the five confirmatory tests.
public static class EventStudyPipeline
{
    private sealed record EventRow(string Symbol, DateOnly Date, int Index, double Car, double? Score);

    private sealed record ControlPair(string Symbol, DateOnly AnchorDate, double AnchorCar, double ControlCar);

    public static EventStudyReport Run(EventStudyInput input, EventStudyOptions? options = null)
    {
        var o = options ?? EventStudyOptions.Default;
        var exclusions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Exclude(string reason) => exclusions[reason] = exclusions.GetValueOrDefault(reason) + 1;

        // ---- 1. anchors -> trading-day candidates, deduplicated ----------
        var candidates = new List<EventCandidate>();
        var seenAnchors = new HashSet<(string Symbol, DateOnly Date)>();
        foreach (var anchor in input.Anchors
                     .OrderBy(a => a.Symbol, StringComparer.Ordinal)
                     .ThenBy(a => a.Date)
                     .ThenBy(a => a.SourceId, StringComparer.Ordinal))
        {
            if (!seenAnchors.Add((anchor.Symbol, anchor.Date)))
            {
                Exclude("duplicate-anchor");
                continue;
            }
            if (!input.Stocks.TryGetValue(anchor.Symbol, out var series))
            {
                Exclude("no-price-history");
                continue;
            }
            var index = FirstIndexOnOrAfter(series, anchor.Date);
            if (index < 0)
            {
                Exclude("no-price-history");
                continue;
            }
            if (candidates.Any(c => c.Symbol == anchor.Symbol && c.Index == index))
            {
                // Two calendar anchors can land on the same trading day.
                Exclude("duplicate-anchor");
                continue;
            }
            candidates.Add(new EventCandidate(anchor.Symbol, series.Dates[index], index));
        }

        // ---- 2. minimum data: market-model CAR ---------------------------
        var carValid = new List<(EventCandidate Candidate, CarOutcome Outcome)>();
        foreach (var candidate in candidates)
        {
            var outcome = MarketModelStudy.Car(input.Stocks[candidate.Symbol], input.Market, candidate.Index, o);
            if (!outcome.Included)
            {
                Exclude(outcome.Reason);
                continue;
            }
            carValid.Add((candidate, outcome));
        }

        // ---- 3. purge overlapping spans ---------------------------------
        var purge = EventSelection.Purge(
            carValid.Select(x => x.Candidate).ToList(), o.EstimationStartOffset, o.EventWindowEnd);
        if (purge.Dropped > 0)
            exclusions["purged-overlap"] = purge.Dropped;
        var kept = purge.Kept.ToHashSet();
        var keptOutcomes = carValid.Where(x => kept.Contains(x.Candidate)).ToList();

        var rows = keptOutcomes
            .Select(x => new EventRow(
                x.Candidate.Symbol,
                x.Candidate.Date,
                x.Candidate.Index,
                x.Outcome.Car,
                input.Scores.TryGetValue((x.Candidate.Symbol, x.Candidate.Date), out var score) ? score : null))
            .OrderBy(r => r.Date)
            .ThenBy(r => r.Symbol, StringComparer.Ordinal)
            .ToList();

        var missingScores = rows.Count(r => r.Score is null);
        if (missingScores > 0)
            exclusions["missing-signal-score"] = missingScores;

        // ---- 4. matched non-peak controls --------------------------------
        var anchorIndices = candidates
            .GroupBy(c => c.Symbol)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Index).OrderBy(i => i).ToArray());
        // A control's event window may not overlap an included anchor's event
        // window (pre-registration section 3). The +/-10-day anchor exclusion
        // above already keeps a control away from the anchor itself.
        var keptEventWindows = rows
            .GroupBy(r => r.Symbol)
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => (Start: r.Index + o.EventWindowStart, End: r.Index + o.EventWindowEnd)).ToList());
        var usedControls = new HashSet<(string Symbol, int Index)>();
        var pairs = new List<ControlPair>();
        var unmatched = 0;
        foreach (var row in rows)
        {
            var series = input.Stocks[row.Symbol];
            if (TrailingVolatility(series, row.Index, o.VolatilityWindow) is not { } anchorVolatility || anchorVolatility <= 0)
            {
                unmatched++;
                continue;
            }

            var best = -1;
            var bestVolatilityKey = double.MaxValue;
            var bestDistanceKey = int.MaxValue;
            for (var c = o.VolatilityWindow; c + o.EventWindowEnd < series.Count; c++)
            {
                if (usedControls.Contains((row.Symbol, c)))
                    continue;
                if (anchorIndices[row.Symbol].Any(a => Math.Abs(a - c) <= o.ControlAnchorExclusion))
                    continue;
                var controlWindow = (Start: c + o.EventWindowStart, End: c + o.EventWindowEnd);
                if (keptEventWindows[row.Symbol].Any(w => controlWindow.Start <= w.End && w.Start <= controlWindow.End))
                    continue;
                if (TrailingVolatility(series, c, o.VolatilityWindow) is not { } volatility || volatility <= 0)
                    continue;
                var ratio = volatility / anchorVolatility;
                if (ratio < o.VolatilityRatioLow || ratio > o.VolatilityRatioHigh)
                    continue;
                var volatilityKey = Math.Abs(Math.Log(ratio));
                var distanceKey = Math.Abs(series.Dates[c].DayNumber - row.Date.DayNumber);
                if (volatilityKey < bestVolatilityKey - 1e-12 ||
                    (Math.Abs(volatilityKey - bestVolatilityKey) <= 1e-12 && distanceKey < bestDistanceKey))
                {
                    best = c;
                    bestVolatilityKey = volatilityKey;
                    bestDistanceKey = distanceKey;
                }
            }

            if (best < 0)
            {
                unmatched++;
                continue;
            }
            var control = MarketModelStudy.Car(series, input.Market, best, o);
            if (!control.Included)
            {
                unmatched++;
                continue;
            }
            usedControls.Add((row.Symbol, best));
            pairs.Add(new ControlPair(row.Symbol, row.Date, row.Car, control.Car));
        }

        // ---- 5. temporal split (earlier half develops, later confirms) ---
        // Rows are ordered by date then symbol, so a date with several events
        // is split deterministically by symbol rather than by a date cutoff.
        var ordered = rows.OrderBy(r => r.Date).ThenBy(r => r.Symbol, StringComparer.Ordinal).ToList();
        var developmentCount = ordered.Count / 2;
        var developmentRows = ordered.Take(developmentCount).ToList();
        var confirmatoryRows = ordered.Skip(developmentCount).ToList();
        DateOnly? splitDate = confirmatoryRows.Count == 0 ? null : confirmatoryRows[0].Date;
        var developmentDates = developmentRows.Select(r => r.Date).ToArray();
        var confirmatoryDates = confirmatoryRows.Select(r => r.Date).ToArray();

        // ---- 6. metrics on the confirmatory half ------------------------
        var scoredRows = confirmatoryRows
            .Where(r => r.Score is { } s && double.IsFinite(s))
            .Select(r => (Row: r, Score: r.Score!.Value))
            .ToList();
        var scores = scoredRows.Select(x => x.Score).ToArray();
        var cars = scoredRows.Select(x => x.Row.Car).ToArray();
        var labels = cars.Select(c => c > 0).ToArray();

        var observedAuc = EventStudyStats.Auc(scores, labels);
        var observedPrecision5 = EventStudyStats.PrecisionAtK(scores, labels, 5);
        var observedPrecision10 = EventStudyStats.PrecisionAtK(scores, labels, 10);
        var observedSpearman = scores.Length >= 2 ? EventStudyStats.Spearman(scores, cars) : double.NaN;

        SignalMetrics? metrics = null;
        if (observedAuc is { } aucValue)
        {
            metrics = new SignalMetrics(
                scoredRows.Count,
                labels.Count(l => l),
                labels.Length == 0 ? 0 : labels.Count(l => l) / (double)labels.Length,
                aucValue,
                observedPrecision5,
                observedPrecision10,
                observedSpearman,
                EventStudyStats.CalibrationBins(scores, cars));
        }

        // ---- 7. permutation nulls (score shuffles, one shared set) ------
        var permutationP = new Dictionary<string, double>(StringComparer.Ordinal);
        if (scoredRows.Count > 1)
        {
            var rng = new SeededRandom(o.Seed);
            var shuffled = scores.ToArray();
            var atLeastAuc = 0;
            var atLeastPrecision5 = 0;
            var atLeastPrecision10 = 0;
            var atLeastSpearman = 0;
            for (var b = 0; b < o.Permutations; b++)
            {
                rng.Shuffle(shuffled);
                if (observedAuc is { } aucObserved && EventStudyStats.Auc(shuffled, labels) is { } nullAuc && nullAuc >= aucObserved)
                    atLeastAuc++;
                if (observedPrecision5 is { } p5Observed && EventStudyStats.PrecisionAtK(shuffled, labels, 5) is { } nullP5 && nullP5 >= p5Observed)
                    atLeastPrecision5++;
                if (observedPrecision10 is { } p10Observed && EventStudyStats.PrecisionAtK(shuffled, labels, 10) is { } nullP10 && nullP10 >= p10Observed)
                    atLeastPrecision10++;
                if (!double.IsNaN(observedSpearman) && EventStudyStats.Spearman(shuffled, cars) >= observedSpearman)
                    atLeastSpearman++;
            }
            if (observedAuc is not null)
                permutationP["auc"] = (1.0 + atLeastAuc) / (1.0 + o.Permutations);
            if (observedPrecision5 is not null)
                permutationP["precision@5"] = (1.0 + atLeastPrecision5) / (1.0 + o.Permutations);
            if (observedPrecision10 is not null)
                permutationP["precision@10"] = (1.0 + atLeastPrecision10) / (1.0 + o.Permutations);
            if (!double.IsNaN(observedSpearman))
                permutationP["spearman"] = (1.0 + atLeastSpearman) / (1.0 + o.Permutations);
        }

        // ---- 8. paired peak vs matched non-peak (two-sided sign flip) ----
        PairedOutcome? paired = null;
        if (pairs.Count > 0)
        {
            var differences = pairs.Select(p => p.AnchorCar - p.ControlCar).ToArray();
            var observedMean = Math.Abs(differences.Average());
            var rng = new SeededRandom(o.Seed ^ 0x9E3779B97F4A7C15UL);
            var atLeast = 0;
            for (var b = 0; b < o.Permutations; b++)
            {
                double sum = 0;
                foreach (var difference in differences)
                    sum += rng.NextDouble() < 0.5 ? -difference : difference;
                if (Math.Abs(sum / differences.Length) >= observedMean)
                    atLeast++;
            }
            var rawP = (1.0 + atLeast) / (1.0 + o.Permutations);
            paired = new PairedOutcome(
                pairs.Count,
                differences.Average(),
                EventStudyStats.Quantile(differences.OrderBy(d => d).ToArray(), 0.5),
                rawP);
            permutationP["paired-car-difference"] = rawP;
        }

        // ---- 9. cluster bootstrap at the company level ------------------
        BootstrapIntervals? bootstrap = null;
        if (scoredRows.Count > 1)
        {
            var eventUnits = scoredRows
                .Select(x => (Cluster: x.Row.Symbol, Value: (x.Score, x.Row.Car)))
                .ToList();
            var aucCi = EventStudyStats.ClusterBootstrap(
                eventUnits,
                xs => EventStudyStats.Auc(xs.Select(v => v.Item1).ToArray(), xs.Select(v => v.Item2 > 0).ToArray()),
                o.BootstrapResamples,
                o.Seed + 1);
            var precision5Ci = EventStudyStats.ClusterBootstrap(
                eventUnits,
                xs => EventStudyStats.PrecisionAtK(xs.Select(v => v.Item1).ToArray(), xs.Select(v => v.Item2 > 0).ToArray(), 5),
                o.BootstrapResamples,
                o.Seed + 2);
            var precision10Ci = EventStudyStats.ClusterBootstrap(
                eventUnits,
                xs => EventStudyStats.PrecisionAtK(xs.Select(v => v.Item1).ToArray(), xs.Select(v => v.Item2 > 0).ToArray(), 10),
                o.BootstrapResamples,
                o.Seed + 3);
            var spearmanCi = EventStudyStats.ClusterBootstrap(
                eventUnits,
                xs => EventStudyStats.Spearman(xs.Select(v => v.Item1).ToArray(), xs.Select(v => v.Item2).ToArray()),
                o.BootstrapResamples,
                o.Seed + 4);
            var pairedCi = pairs.Count > 1
                ? EventStudyStats.ClusterBootstrap(
                    pairs.Select(p => (Cluster: p.Symbol, Value: p.AnchorCar - p.ControlCar)).ToList(),
                    xs => xs.Average(),
                    o.BootstrapResamples,
                    o.Seed + 5)
                : new BootstrapOutcome(null, null, 0);
            bootstrap = new BootstrapIntervals(
                aucCi.Low, aucCi.High,
                precision5Ci.Low, precision5Ci.High,
                precision10Ci.Low, precision10Ci.High,
                spearmanCi.Low, spearmanCi.High,
                pairedCi.Low, pairedCi.High);
        }

        // ---- 10. BH-FDR over the five pre-registered tests --------------
        var rawTests = new List<(string Name, double Value, double P)>();
        if (metrics is not null && permutationP.TryGetValue("auc", out var aucP))
            rawTests.Add(("auc", metrics.Auc, aucP));
        if (metrics?.PrecisionAt5 is { } p5 && permutationP.TryGetValue("precision@5", out var p5P))
            rawTests.Add(("precision@5", p5, p5P));
        if (metrics?.PrecisionAt10 is { } p10 && permutationP.TryGetValue("precision@10", out var p10P))
            rawTests.Add(("precision@10", p10, p10P));
        if (metrics is not null && permutationP.TryGetValue("spearman", out var spP))
            rawTests.Add(("spearman", metrics.Spearman, spP));
        if (paired is not null && permutationP.TryGetValue("paired-car-difference", out var pairP))
            rawTests.Add(("paired-car-difference", paired.MeanDifference, pairP));

        var adjusted = EventStudyStats.BenjaminiHochberg(rawTests.Select(t => t.P).ToArray());
        var family = rawTests
            .Select((t, i) => new AdjustedTest(t.Name, t.Value, t.P, adjusted[i], adjusted[i] <= o.Q))
            .ToList();

        // ---- 11. limitations -------------------------------------------
        var limitations = new List<string>
        {
            "Market reaction is evidence of market perception; it is not narrative truth and not causation.",
        };
        if (input.MarketSource.Contains("proxy", StringComparison.OrdinalIgnoreCase))
            limitations.Add("Market benchmark is the equal-weight cross-sectional proxy, not SPY.");
        if (missingScores > 0)
            limitations.Add($"{missingScores} included event(s) have no pre-event score and enter H2 but not H1.");
        if (unmatched > 0)
            limitations.Add($"{unmatched} anchor event(s) had no matched non-peak control.");
        if (confirmatoryRows.Count < 20)
            limitations.Add($"The confirmatory half has {confirmatoryRows.Count} event(s) (< 20): underpowered.");
        if (input.Label.StartsWith("synthetic", StringComparison.Ordinal))
            limitations.Add("Synthetic fixture: harness validation only, never product evidence.");
        limitations.Add("The development half is descriptive only; no inference is drawn from it.");

        return new EventStudyReport
        {
            Label = input.Label,
            MarketSource = input.MarketSource,
            Exclusions = exclusions,
            IncludedEvents = rows.Count,
            DevelopmentCount = developmentDates.Length,
            ConfirmatoryCount = confirmatoryDates.Length,
            SplitDate = splitDate,
            DevelopmentDates = developmentDates,
            ConfirmatoryDates = confirmatoryDates,
            CarAll = Summarize(rows.Select(r => r.Car).ToList()),
            CarConfirmatory = Summarize(confirmatoryRows.Select(r => r.Car).ToList()),
            Metrics = metrics,
            Paired = paired,
            Family = family,
            Bootstrap = bootstrap,
            Permutations = o.Permutations,
            BootstrapResamples = o.BootstrapResamples,
            Seed = o.Seed,
            Limitations = limitations,
        };
    }

    private static int FirstIndexOnOrAfter(PriceSeries series, DateOnly date)
    {
        for (var i = 0; i < series.Count; i++)
            if (series.Dates[i] >= date)
                return i;
        return -1;
    }

    // Realized volatility of the `window` returns ending at `index`
    // (returns index-window .. index-1). Null when the history is too short.
    private static double? TrailingVolatility(PriceSeries series, int index, int window)
    {
        if (window < 2 || index - window < 0)
            return null;
        var returns = new double[window];
        for (var k = 0; k < window; k++)
        {
            var j = index - window + k;
            var previous = series.CloseAt(j);
            if (previous <= 0)
                return null;
            returns[k] = series.CloseAt(j + 1) / previous - 1;
        }
        var mean = returns.Average();
        var variance = returns.Sum(r => (r - mean) * (r - mean)) / (window - 1);
        return Math.Sqrt(variance);
    }

    private static CarSummary Summarize(IReadOnlyList<double> cars)
    {
        if (cars.Count == 0)
            return CarSummary.Empty;
        var sorted = cars.OrderBy(c => c).ToArray();
        return new CarSummary(
            cars.Count,
            cars.Average(),
            EventStudyStats.Quantile(sorted, 0.5),
            cars.Count(c => c > 0) / (double)cars.Count,
            EventStudyStats.Quantile(sorted, 0.25),
            EventStudyStats.Quantile(sorted, 0.75));
    }
}
