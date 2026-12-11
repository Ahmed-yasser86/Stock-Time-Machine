namespace StockTimeMachine;

// A request was well-formed HTTP but semantically invalid (bad body, missing
// field, malformed list). Distinct from InvalidHistoricalDateException, which
// is about the date itself; both map to 400.
public class ValidationException : Exception
{
    public ValidationException(string message) : base(message) { }
}
