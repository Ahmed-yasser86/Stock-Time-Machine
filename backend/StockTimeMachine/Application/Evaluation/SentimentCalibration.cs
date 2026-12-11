namespace StockTimeMachine;

// One scored article joined to the realized next-day close direction. The
// only label the system has is price direction: it is a proxy, never a
// sentiment ground truth.
public sealed record SentimentObservation(
    double Confidence,
    double Score,
    double NextDayReturnPct);

public sealed record SentimentReliabilityBin(
    double Lower,
    double Upper,
    int N,
    double? MeanConfidence,
    double? MeanPredictedUp,
    double? ObservedUpRate,
    bool Reported);

public sealed record SentimentCalibrationResult(
    int N,
    int MinimumBinN,
    double Brier,
    IReadOnlyList<SentimentReliabilityBin> Bins,
    string LabelNote);

// Confidence calibration for FinBERT: bin by confidence, compare the
// predicted up-probability against realized next-day direction, and report
// the Brier score. Descriptive only.
public static class SentimentCalibration
{
    public const int MinimumBinN = 10;

    public const string DirectionIsPriceProxy =
        "Direction is a PRICE PROXY (next-day close direction), not sentiment " +
        "ground truth; no sentiment-accuracy claim is made.";

    public static SentimentCalibrationResult Evaluate(
        IEnumerable<SentimentObservation> observations, int binCount = 10)
    {
        var rows = (observations ?? Enumerable.Empty<SentimentObservation>())
            .Where(o => o is not null &&
                        double.IsFinite(o.Confidence) &&
                        double.IsFinite(o.Score) &&
                        double.IsFinite(o.NextDayReturnPct))
            .Select(o => new SentimentObservation(
                Math.Clamp(o.Confidence, 0, 1),
                Math.Clamp(o.Score, -1, 1),
                o.NextDayReturnPct))
            .ToList();
        if (rows.Count == 0)
        {
            return new SentimentCalibrationResult(
                0, MinimumBinN, 0, Array.Empty<SentimentReliabilityBin>(), DirectionIsPriceProxy);
        }
        binCount = Math.Max(1, binCount);
        var brier = rows.Average(o =>
            Math.Pow(PredictedUp(o.Score) - (o.NextDayReturnPct > 0 ? 1 : 0), 2));
        var width = 1.0 / binCount;
        var bins = new List<SentimentReliabilityBin>();
        for (var b = 0; b < binCount; b++)
        {
            var lower = b * width;
            var upper = b == binCount - 1 ? 1.0 : lower + width;
            var members = rows
                .Where(o => o.Confidence >= lower &&
                            (b == binCount - 1 ? o.Confidence <= upper : o.Confidence < upper))
                .ToList();
            if (members.Count == 0)
                continue;
            var reported = members.Count >= MinimumBinN;
            bins.Add(new SentimentReliabilityBin(
                Math.Round(lower, 4),
                Math.Round(upper, 4),
                members.Count,
                reported ? members.Average(o => o.Confidence) : null,
                reported ? members.Average(o => PredictedUp(o.Score)) : null,
                reported ? members.Count(o => o.NextDayReturnPct > 0) / (double)members.Count : null,
                reported));
        }
        return new SentimentCalibrationResult(
            rows.Count, MinimumBinN, brier, bins, DirectionIsPriceProxy);
    }

    // Maps the sentiment score [-1, 1] to a probability of an up day. A
    // monotone diagnostic mapping, not a fitted or calibrated model.
    private static double PredictedUp(double score) => (Math.Clamp(score, -1, 1) + 1) / 2;
}
