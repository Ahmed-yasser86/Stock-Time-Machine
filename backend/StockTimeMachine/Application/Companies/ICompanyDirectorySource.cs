namespace StockTimeMachine;

// Where the company directory comes from. Keeps filesystem access out of the
// directory's constructor so consumers can be tested with an in-memory source.
public interface ICompanyDirectorySource
{
    // Raw directory JSON, or null when no directory is available.
    string? Read();
}
