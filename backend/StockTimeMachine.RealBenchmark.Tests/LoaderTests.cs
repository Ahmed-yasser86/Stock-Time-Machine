namespace StockTimeMachine.RealBenchmark.Tests;

public class LoaderTests
{
    [Theory]
    [InlineData("aal00", "AAL")]
    [InlineData("aapl17", "AAPL")]
    [InlineData("f01", "F")]
    [InlineData("t14", "T")]
    [InlineData("ba10", "BA")]
    [InlineData("msft03", "MSFT")]
    public void Sentivent_company_prefix_maps(string id, string expected) =>
        Assert.Equal(expected, SentiventLoader.CompanyFor(id));

    [Fact]
    public void Sentivent_unknown_prefix_throws() =>
        Assert.Throws<InvalidDataException>(() => SentiventLoader.CompanyFor("zzz00"));

    [Fact]
    public void Sentivent_parses_events_and_company()
    {
        const string line = """
            {"id":"aal00","split":"train","text":"American Airlines said on May 1, 2017 that traffic rose.","annotations":[{"kind":"event","event_type":"FinancialReport","event_subtype":"Beat","scoped_polarity":"positive","participants":[]},{"kind":"sentiment","text":"rose"}],"relations":{}}
            """;
        var article = SentiventLoader.ParseLine(line);
        Assert.Equal("AAL", article.Company);
        Assert.Equal("2017-05-01", article.Date);
        Assert.Single(article.Events);
        Assert.Equal("FinancialReport", article.Events[0].Type);
        Assert.Equal("Beat", article.Events[0].Subtype);
        Assert.Equal("positive", article.Events[0].Polarity);
    }

    [Fact]
    public void Edt_parses_token_tags_company_and_date()
    {
        var lines = new[]
        {
            "Frisch's\tI-SD", "Restaurants\tI-SD", ",\tI-SD", "Inc\tI-SD", ".\tI-SD",
            "(\tI-SD", "NYSE\tI-SD", "MKT:\tI-SD", "FRS\tI-SD", ")\tI-SD",
            "declared\tO", "a\tO", "special\tO", "dividend\tO",
            "CINCINNATI\tO", ",\tO", "Aug\tO", ".\tO", "22\tO", ",\tO", "2012\tO",
        };
        var path = Path.Combine(Path.GetTempPath(), $"edt-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, string.Join('\n', lines));
        try
        {
            var article = Assert.Single(EdtLoader.LoadFile(path));
            Assert.Equal("FRS", article.Company);
            Assert.Equal("2012-08-22", article.Date);
            Assert.Equal("SD", Assert.Single(article.Events).Type);
            Assert.Contains("Frisch's Restaurants, Inc.", article.Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("Ethan Allen (NYSE:ETH) declared", "ETH")]
    [InlineData("Expedia, Inc. ( NASDAQ: EXPE ) announced", "EXPE")]
    [InlineData("Symbility ( TSXV: SY ) and CoreLogic ( NYSE: CLGX )", "CLGX")]
    [InlineData("no ticker here", null)]
    public void Edt_company_regex(string text, string? expected) =>
        Assert.Equal(expected, EdtLoader.Company(text));

    [Fact]
    public void Date_extraction_prefers_dateline_and_rejects_impossible()
    {
        Assert.Equal("2012-08-22", TextSignals.ExtractDate("CINCINNATI, Aug. 22, 2012 /PRNewswire/"));
        Assert.Equal("2017-03-20", TextSignals.ExtractDate("March 20, 2017 -- Wells Fargo"));
        Assert.Null(TextSignals.ExtractDate("February 30, 2019"));
        Assert.Null(TextSignals.ExtractDate("no date"));
    }

    [Fact]
    public void Shingle_jaccard_separates_duplicate_from_distinct()
    {
        var duplicate = TextSignals.ShingleJaccard(
            "the company declared a special dividend of nine dollars per share",
            "the company declared a special dividend of nine dollars per share");
        var distinct = TextSignals.ShingleJaccard(
            "the company declared a special dividend of nine dollars per share",
            "regulators questioned the nuclear plant cost recovery plan");
        Assert.Equal(1.0, duplicate);
        Assert.Equal(0.0, distinct);
    }
}
