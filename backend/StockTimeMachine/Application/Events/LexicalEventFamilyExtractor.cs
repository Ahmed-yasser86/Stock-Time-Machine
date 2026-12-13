using System.Text.RegularExpressions;

namespace StockTimeMachine;

// Deterministic lexical event-family extractor. It ports the research
// normalizer's ordered keyword rules unchanged (mv_taxonomy.py) and applies
// them to the title and the description: first match wins per field, the two
// fields are unioned, and an article with no match is "other" (uncovered).
//
// What this is: a zero-cost, offline, reproducible symbolic signature.
// What this is NOT: the validated P5 card representation. The rules were
// tuned on card event_type strings, not on headlines; this implementation has
// not been benchmarked against SENTiVENT. It is therefore labelled "lexical"
// everywhere it surfaces and stays behind the event-layer flag.
public sealed partial class LexicalEventFamilyExtractor : IEventFamilyExtractor
{
    // Ordered: first match wins. Specific multiword patterns that a generic
    // word would otherwise capture are placed first. Leading word boundary
    // only, deliberately, so stems match inflections ("regulat" -> regulatory).
    private static readonly (string Family, Regex Pattern)[] Rules =
    {
        (EventFamilies.LegalRegulatory, Rule(@"\b(legal|regulat|law ?suit|lawsuit|litigation|investigat|settlement|judgment|court|antitrust|compliance|disallow|bankrupt|hearing|scrutin|sanction|approval|filing|proposal|exclusion|disclosure)")),
        (EventFamilies.AnalystRating, Rule(@"\b(analyst|rating|price target|recommendation|upgrade|downgrade)")),
        (EventFamilies.MergerAcquisition, Rule(@"\b(merger|acquisition|divest|takeover|buyout|asset sale|market exit)")),
        (EventFamilies.FinancingCapital, Rule(@"\b(financing|finance|financed|dividend|loan|debt|offering|ipo|initial public|capital|grant|payout|invest|funding|buyback|credit rating|fee)")),
        (EventFamilies.GuidanceOutlook, Rule(@"\b(guidance|forecast|outlook|estimate|projection|expectation)")),
        (EventFamilies.EmploymentLabor, Rule(@"\b(labor|employment|hiring|workforce|layoff|employee|union|strike|benefit)")),
        (EventFamilies.LeadershipGovernance, Rule(@"\b(leadership|governance|shareholder|board|executive|management|ceo|cfo|vote|corporate action)")),
        (EventFamilies.ProductService, Rule(@"\b(product|launch|rollout|development|pricing|marketing|restriction|subscription|platform|service|clinical|trial|drug|pipeline|project)")),
        (EventFamilies.SalesVolume, Rule(@"\b(sales|subscriber|traffic|volume|demand|inventory|box office|lending)")),
        (EventFamilies.FacilityOperations, Rule(@"\b(operational|operation|production|facility|capacity|route|expansion|disruption|suspension|restructur|plant|factory|store|network)")),
        (EventFamilies.MarketPrice, Rule(@"\b(price|stock|share|security|valuation|market metric|short interest|performance|movement|move|ranking)")),
        (EventFamilies.ExpenseCost, Rule(@"\b(expense|cost|spending|writedown|impairment|charge)")),
        (EventFamilies.FinancialResult, Rule(@"\b(result|earnings|revenue|profit|loss|margin|income|financial|metric|growth|beat|miss)")),
        (EventFamilies.MacroEconomy, Rule(@"\b(macro|econom|industry|political|election|interest rate|inflation|market trend|competition)")),
        (EventFamilies.BrandCsr, Rule(@"\b(brand|csr|reputation|crisis|public relation)")),
        (EventFamilies.DealPartnership, Rule(@"\b(deal|partner|contract|alliance|engagement|award)")),
    };

    private static readonly Dictionary<string, string> Special = new(StringComparer.Ordinal)
    {
        ["m a"] = EventFamilies.MergerAcquisition,
        ["m and a"] = EventFamilies.MergerAcquisition,
        ["mergers and acquisitions"] = EventFamilies.MergerAcquisition,
    };

    private static Regex Rule(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public EventFamilySet Extract(string? title, string? description)
    {
        var families = new List<string>(2);
        Add(families, FirstMatch(title));
        Add(families, FirstMatch(description));
        return EventFamilySet.From(families);
    }

    private static void Add(List<string> families, string? family)
    {
        if (family is not null && !families.Contains(family))
            families.Add(family);
    }

    // Normalize exactly like the research normalizer, then run the ordered
    // rules; the first hit is the family, null when nothing matches.
    public static string? FirstMatch(string? text)
    {
        var normalized = Normalize(text);
        if (normalized.Length == 0)
            return null;
        if (Special.TryGetValue(normalized, out var special))
            return special;
        foreach (var (family, pattern) in Rules)
            if (pattern.IsMatch(normalized))
                return family;
        return null;
    }

    public static string Normalize(string? text)
    {
        var s = (text ?? "").ToLowerInvariant()
            .Replace('_', ' ').Replace('-', ' ').Replace('/', ' ');
        s = Whitespace().Replace(s, " ").Trim();
        s = NonAlphanumeric().Replace(s, " ");
        return Whitespace().Replace(s, " ").Trim();
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[^a-z0-9 ]", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlphanumeric();
}
