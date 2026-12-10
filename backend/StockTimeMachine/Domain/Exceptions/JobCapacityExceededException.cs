namespace StockTimeMachine;

// Raised when every background-investigation slot is busy. Maps to HTTP 429:
// the request is valid but must wait for capacity.
public class JobCapacityExceededException : Exception
{
    public JobCapacityExceededException(string message) : base(message) { }
}
