namespace StockTimeMachine;

// Closed event-family taxonomy, ported unchanged from the research taxonomy
// (experiments/event-representation/mv_taxonomy.py). It is a general financial
// event vocabulary defined independently of any benchmark label; the string
// keys are stable because they cross the API boundary.
//
// The taxonomy is the *symbolic* half of the event layer: exact family keys
// compare with set arithmetic at zero embedding cost. The free-text detail
// behind each family stays out of the score.
public static class EventFamilies
{
    public const string FinancialResult = "financial_result";
    public const string GuidanceOutlook = "guidance_outlook";
    public const string MarketPrice = "market_price";
    public const string AnalystRating = "analyst_rating";
    public const string SalesVolume = "sales_volume";
    public const string ProductService = "product_service";
    public const string MergerAcquisition = "merger_acquisition";
    public const string DealPartnership = "deal_partnership";
    public const string LegalRegulatory = "legal_regulatory";
    public const string LeadershipGovernance = "leadership_governance";
    public const string EmploymentLabor = "employment_labor";
    public const string FinancingCapital = "financing_capital";
    public const string ExpenseCost = "expense_cost";
    public const string FacilityOperations = "facility_operations";
    public const string MacroEconomy = "macro_economy";
    public const string BrandCsr = "brand_csr";
    // Not an event: the honest "no family matched" bucket. It is never put in
    // an event set (two unrelated articles must not match on it) and it counts
    // against coverage instead.
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = new[]
    {
        FinancialResult, GuidanceOutlook, MarketPrice, AnalystRating,
        SalesVolume, ProductService, MergerAcquisition, DealPartnership,
        LegalRegulatory, LeadershipGovernance, EmploymentLabor,
        FinancingCapital, ExpenseCost, FacilityOperations, MacroEconomy,
        BrandCsr, Other,
    };

    // Human label for the UI contract. Never invents a family outside All.
    public static string Label(string family) => family switch
    {
        FinancialResult => "Financial result",
        GuidanceOutlook => "Guidance / outlook",
        MarketPrice => "Market price",
        AnalystRating => "Analyst rating",
        SalesVolume => "Sales / volume",
        ProductService => "Product / service",
        MergerAcquisition => "Merger / acquisition",
        DealPartnership => "Deal / partnership",
        LegalRegulatory => "Legal / regulatory",
        LeadershipGovernance => "Leadership / governance",
        EmploymentLabor => "Employment / labor",
        FinancingCapital => "Financing / capital",
        ExpenseCost => "Expense / cost",
        FacilityOperations => "Facility / operations",
        MacroEconomy => "Macro / economy",
        BrandCsr => "Brand / CSR",
        _ => "Other",
    };
}
