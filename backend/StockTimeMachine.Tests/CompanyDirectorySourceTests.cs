using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// ARCH-014: the directory consumes a source port instead of reading the
// filesystem itself, so its behavior is testable without files on disk.
public class CompanyDirectorySourceTests
{
    private sealed class StubSource : ICompanyDirectorySource
    {
        private readonly string? _json;
        public StubSource(string? json) => _json = json;
        public string? Read() => _json;
    }

    private const string Json = """
        {
          "TEST": { "name": "Test Corp", "cik": "0000000001", "exchange": "nasdaq", "sector": "Tech", "industry": "Software" }
        }
        """;

    [Fact]
    public void TryGet_FromInjectedSource_ReturnsParsedCompany()
    {
        var directory = new JsonCompanyDirectory(
            NullLogger<JsonCompanyDirectory>.Instance, new StubSource(Json));

        var ok = directory.TryGet("TEST", out var company);

        Assert.True(ok);
        Assert.Equal("Test Corp", company!.Name);
        Assert.Equal("0000000001", company.Cik);
        Assert.Equal("NASDAQ", company.Exchange);
    }

    [Fact]
    public void MissingDirectory_YieldsEmptyLookup()
    {
        var directory = new JsonCompanyDirectory(
            NullLogger<JsonCompanyDirectory>.Instance, new StubSource(null));

        Assert.False(directory.TryGet("TEST", out _));
        Assert.Empty(directory.All());
    }
}
