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
}
