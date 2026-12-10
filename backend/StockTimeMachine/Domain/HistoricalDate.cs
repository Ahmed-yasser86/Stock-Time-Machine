
namespace StockTimeMachine;

public record HistoricalDate(DateOnly Date)
{
    // Market data in this product never predates the modern electronic record;
    // anything older is a client error, not a lookup miss.
    public static readonly DateOnly Minimum = new(1900, 1, 1);

    public static HistoricalDate Create(DateOnly date, DateOnly? referenceDate = null)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (date > today)
            throw new InvalidHistoricalDateException("Please select a date in the past.");
        if (date < Minimum)
            throw new InvalidHistoricalDateException($"Please select a date on or after {Minimum:yyyy-MM-dd}.");
        return new HistoricalDate(date);
    }
}
