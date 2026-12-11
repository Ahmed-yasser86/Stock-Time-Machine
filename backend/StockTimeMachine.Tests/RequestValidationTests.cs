using Xunit;
using StockTimeMachine;
using StockTimeMachine.Web.Controllers;

namespace StockTimeMachine.Tests;

// Symbols reach provider URLs and fixed-width database columns, so their shape
// is validated at the boundary instead of failing later.
public class RequestValidationTests
{
    [Theory]
    [InlineData("A&B")]
    [InlineData("MS FT")]
    [InlineData("TOOLONGSYM1")]
    [InlineData("../etc")]
    public void RequireSymbol_InvalidShape_Throws(string raw)
    {
        Assert.Throws<InvalidHistoricalDateException>(() => RequestValidation.RequireSymbol(raw));
    }

    [Fact]
    public void RequireSymbol_ValidShape_ReturnsTrimmed()
    {
        Assert.Equal("BRK.B", RequestValidation.RequireSymbol(" BRK.B "));
    }

    [Theory]
    [InlineData("01/02/2026")]
    [InlineData("2026-13-01")]
    [InlineData("16-06-2026")]
    [InlineData("")]
    public void RequireDate_NonIsoShape_Throws(string raw)
    {
        Assert.Throws<InvalidHistoricalDateException>(() => RequestValidation.RequireDate(raw));
    }

    [Fact]
    public void RequireDate_IsoShape_ReturnsDate()
    {
        Assert.Equal(new DateOnly(2026, 6, 15), RequestValidation.RequireDate(" 2026-06-15 "));
    }

    [Fact]
    public void SplitSymbols_TrimsUppercasesAndDeduplicates()
    {
        var parsed = RequestValidation.SplitSymbols(" aapl, MSFT;aapl  tsla ", ',', ';', ' ', '\t');

        Assert.Equal(new[] { "AAPL", "MSFT", "TSLA" }, parsed);
    }

    [Fact]
    public void SplitIds_KeepsCaseAndSplitsEverySeparator()
    {
        var parsed = RequestValidation.SplitIds("a1, b2;c3 d4\te5,a1");

        Assert.Equal(new[] { "a1", "b2", "c3", "d4", "e5" }, parsed);
    }

    [Fact]
    public void UtcTime_MarksUnspecifiedAsUtc()
    {
        var mapped = UtcTime.From(new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Unspecified));

        Assert.Equal(DateTimeKind.Utc, mapped.Kind);
        Assert.Equal(new DateTime(2026, 6, 15, 12, 0, 0), mapped);
    }
}
