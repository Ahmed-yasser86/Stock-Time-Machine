namespace StockTimeMachine.RealBenchmark.Tests;

public class SentifmLoaderTests
{
    [Theory]
    [InlineData("vodafone_to_double_dividend_17-11-2004.txt", "2004-11-17")]
    [InlineData("tesco_25-09-2013.txt", "2013-09-25")]
    [InlineData("barclays_1-05-2010.txt", "2010-05-01")]
    [InlineData("undated_document.txt", null)]
    [InlineData("impossible_31-02-2010.txt", null)]
    public void Date_comes_from_the_corpus_file_name(string file, string? expected) =>
        Assert.Equal(expected, SentifmLoader.DateFromFileName(file));

    [Theory]
    [InlineData("BHP Billiton", "BHP")]
    [InlineData("Wm Morrison", "Morrison")]
    [InlineData("BG Group", "BG")]
    [InlineData("Ver-izon Wireless", "Verizon Wireless")]
    [InlineData("BarCap", "Barclays")]
    [InlineData("Vodafone", "Vodafone")]
    public void Company_aliases_are_explicit(string surface, string expected) =>
        Assert.Equal(expected, SentifmLoader.CanonicalCompany(surface));

    [Fact]
    public void Parses_primary_company_linked_events_and_attributes()
    {
        var directory = NewDirectory();
        try
        {
            Write(directory, "vodafone_rise_1-05-2008",
                "Vodafone rose after a strong quarter.",
                string.Join('\n',
                    "T1\tProfit 0 8\tVodafone",
                    "T2\tCompany 0 8\tVodafone",
                    "T3\tProfit 9 20\trose",
                    "A1\tProfit_Increase T3",
                    "A2\tConfidence T3 Certain",
                    "R1\tis_about_company Arg1:T3 Arg2:T2",
                    "T4\tTurnover 21 30\tquarter",
                    "T5\tCompany 31 39\tTesco",
                    "R2\tis_about_company Arg1:T4 Arg2:T5"));
            var article = Assert.Single(SentifmLoader.LoadDirectory(directory));
            Assert.Equal("SENTiFM", article.Dataset);
            Assert.Equal("Vodafone", article.Company);
            Assert.Equal("2008-05-01", article.Date);
            // Only the event linked to the primary company survives.
            var humanEvent = Assert.Single(article.Events);
            Assert.Equal("Profit", humanEvent.Type);
            Assert.Equal("Profit_Increase", humanEvent.Subtype);
            Assert.Equal("Increase", humanEvent.Polarity);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Only_is_about_company_names_the_subject()
    {
        var directory = NewDirectory();
        try
        {
            // Target and acquirer relations are deal roles, not the subject.
            Write(directory, "bhp_bid_20-05-2008",
                "BHP bid for Rio.",
                string.Join('\n',
                    "T1\tCompany 0 3\tBHP",
                    "T2\tCompany 13 16\tRio",
                    "T3\tMergerAcquisition 4 12\tbid for Rio",
                    "A1\tMergerAcquisition_MergerAcquisition T3",
                    "R1\tis_about_target Arg1:T3 Arg2:T2",
                    "R2\tis_about_acquirer Arg1:T3 Arg2:T1"));
            Assert.Empty(SentifmLoader.LoadDirectory(directory));

            // With one is_about_company relation the subject is that company,
            // and target/acquirer relations still do not add events to it.
            File.WriteAllText(Path.Combine(directory, "bhp_bid_20-05-2008.ann"),
                string.Join('\n',
                    "T1\tCompany 0 3\tBHP",
                    "T2\tCompany 13 16\tRio",
                    "T3\tMergerAcquisition 4 12\tbid for Rio",
                    "T4\tTurnover 17 25\trevenue",
                    "A1\tMergerAcquisition_MergerAcquisition T3",
                    "A2\tTurnover_Decrease T4",
                    "R1\tis_about_target Arg1:T3 Arg2:T2",
                    "R2\tis_about_acquirer Arg1:T3 Arg2:T1",
                    "R3\tis_about_company Arg1:T4 Arg2:T1"));
            var article = Assert.Single(SentifmLoader.LoadDirectory(directory));
            Assert.Equal("BHP", article.Company);
            var humanEvent = Assert.Single(article.Events);
            Assert.Equal("Turnover_Decrease", humanEvent.Subtype);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Documents_without_a_company_relation_are_excluded()
    {
        var directory = NewDirectory();
        try
        {
            Write(directory, "FT_other_BHP_31-05-2012",
                "BHP said something.",
                string.Join('\n',
                    "T1\tProfit 0 3\tBHP",
                    "T2\tProfit 4 6\tsaid",
                    "A1\tProfit_Decrease T2"));
            Assert.Empty(SentifmLoader.LoadDirectory(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Documents_without_annotations_are_excluded()
    {
        var directory = NewDirectory();
        try
        {
            Write(directory, "tesco_1-01-2010", "Tesco text without an ann file.", null);
            Assert.Empty(SentifmLoader.LoadDirectory(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sentifm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Write(string directory, string name, string text, string? ann)
    {
        File.WriteAllText(Path.Combine(directory, name + ".txt"), text);
        if (ann is not null) File.WriteAllText(Path.Combine(directory, name + ".ann"), ann);
    }
}
