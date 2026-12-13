using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The symbolic event layer's deterministic core. These pin the ported
// taxonomy contract: closed vocabulary, ordered first-match, "other" is never
// an event, and the set arithmetic has honest empty/tie behavior.
public class EventFamilyExtractorTests
{
    private readonly LexicalEventFamilyExtractor _extractor = new();

    [Fact]
    public void Extract_IsDeterministic()
    {
        var first = _extractor.Extract("Nvidia raises guidance after record revenue", "Data-center demand");
        var second = _extractor.Extract("Nvidia raises guidance after record revenue", "Data-center demand");

        Assert.Equal(first.Families.OrderBy(x => x), second.Families.OrderBy(x => x));
        Assert.Equal(first.Covered, second.Covered);
    }

    [Fact]
    public void Extract_OnlyReturnsClosedTaxonomyMembers()
    {
        var set = _extractor.Extract(
            "SEC opens investigation into merger and stock buyback",
            "Regulators review the deal");

        Assert.NotEmpty(set.Families);
        Assert.All(set.Families, family => Assert.Contains(family, EventFamilies.All));
    }

    [Fact]
    public void Extract_NeverStoresOther()
    {
        var set = _extractor.Extract("Something entirely unmatched zzz", "");

        Assert.DoesNotContain(EventFamilies.Other, set.Families);
        Assert.False(set.Covered);
        Assert.Empty(set.Families);
    }

    [Fact]
    public void Extract_OrderedFirstMatchPutsLegalBeforeMarket()
    {
        // "stock" would match market_price, but the ordered rules put legal
        // first: an investigation is a legal event, not a price event.
        Assert.Equal(
            EventFamilies.LegalRegulatory,
            LexicalEventFamilyExtractor.FirstMatch("SEC investigation into stock sale"));
    }

    [Fact]
    public void Extract_RecognizesTheSpecialMergerPhrases()
    {
        Assert.Equal(
            EventFamilies.MergerAcquisition,
            LexicalEventFamilyExtractor.FirstMatch("Mergers and Acquisitions"));
        Assert.Equal(
            EventFamilies.MergerAcquisition,
            LexicalEventFamilyExtractor.FirstMatch("M&A"));
    }

    [Fact]
    public void Extract_UnionsTitleAndDescription()
    {
        var set = _extractor.Extract(
            "Company announces dividend",
            "Analysts upgrade the shares");

        Assert.Contains(EventFamilies.FinancingCapital, set.Families);
        Assert.Contains(EventFamilies.AnalystRating, set.Families);
        Assert.True(set.Covered);
    }

    [Fact]
    public void Jaccard_IsBoundedSymmetricAndHonestOnEmpty()
    {
        var a = new HashSet<string> { "market_price", "financial_result" };
        var b = new HashSet<string> { "financial_result", "legal_regulatory" };

        Assert.Equal(1.0 / 3.0, EventFamilySet.Jaccard(a, b), 12);
        Assert.Equal(EventFamilySet.Jaccard(a, b), EventFamilySet.Jaccard(b, a), 12);
        Assert.Equal(1, EventFamilySet.Jaccard(a, a), 12);
        Assert.Equal(0, EventFamilySet.Jaccard(a, new HashSet<string>()), 12);
        Assert.InRange(EventFamilySet.Jaccard(a, b), 0, 1);
    }

    [Fact]
    public void MultisetJaccard_CountsRepeats()
    {
        var a = new Dictionary<string, int> { ["market_price"] = 3 };
        var b = new Dictionary<string, int> { ["market_price"] = 1 };

        // min 1 / max 3
        Assert.Equal(1.0 / 3.0, EventFamilySet.MultisetJaccard(a, b), 12);
        Assert.Equal(0, EventFamilySet.MultisetJaccard(a, new Dictionary<string, int>()), 12);
    }
}
