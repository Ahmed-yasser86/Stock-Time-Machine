using System.Text.Json.Serialization;

namespace StockTimeMachine.Web.Models.Dto;

// DTOs for the moves investigation surface. Separate file (not ApiDtos.cs) so
// the existing snapshot contract is never touched by moves work.
public sealed record KeyMoveDto(
    DateOnly Date,
    decimal Close,
    decimal DailyReturnPct,
    double ZScore,
    double VolumeRatio,
    decimal FiveDayMomentumPct,
    double Score,
    IReadOnlyList<string> Flags,
    string SentimentDirection);

public sealed record MarketReactionDto(DateOnly Date, decimal Close);

public sealed record MoveFilingDto(string AccessionNumber, string FormType, DateTime FiledAt, string Url);

public sealed record MoveNewsDto(string Id, string Title, string Source, DateTime PublishedAt, string Url, decimal? SentimentScore);

public sealed record SocialSignalDto(
    string Provider,
    string Community,
    string Title,
    string Excerpt,
    string Url,
    DateTime CreatedAt,
    int Score,
    int CommentCount,
    string? Flair);

public sealed record ArrivalEntryDto(
    string Layer,
    DateTime? FirstSeen,
    string State,
    double? LagHours,
    string Detail);

public sealed record MoveEvidenceDto(
    IReadOnlyList<MoveFilingDto> Filings,
    IReadOnlyList<MoveNewsDto> News,
    IReadOnlyList<SocialSignalDto> Social,
    IReadOnlyList<MarketReactionDto> Reaction,
    IReadOnlyList<string> UnavailableLayers,
    // Proof-of-work for empty news (see MoveEvidence.NewsFetchedLive).
    bool NewsFetchedLive,
    IReadOnlyList<ArrivalEntryDto> Arrival);

public sealed record WindowSummaryDto(
    int TradingDays,
    decimal CumulativeReturnPct,
    double Volatility,
    decimal MaxDrawdownPct,
    DateOnly? BestDay,
    decimal BestDayReturnPct,
    DateOnly? WorstDay,
    decimal WorstDayReturnPct,
    bool SufficientHistory);

public sealed record UncertaintyComponentDto(string Name, double Weight, double Value, string Detail, string Status);

public sealed record UncertaintyIndexDto(double Score, IReadOnlyList<UncertaintyComponentDto> Components, string Confidence, string Version, string Model);

public sealed record ClusterBriefDto(
    string Summary,
    IReadOnlyList<string> KeyPoints,
    string Model);

public sealed record TopicClusterDto(
    IReadOnlyList<string> LabelTerms,
    IReadOnlyList<string> ArticleIds,
    string RepresentativeTitle,
    DateTime? SpanStart,
    DateTime? SpanEnd,
    ClusterBriefDto? Brief,
    double? RelevanceRate,
    string TopCategory);

public sealed record NarrativesResponse(
    CompanySummaryDto Company,
    DateOnly AsOfDate,
    string NewsSource,
    int ArticlesConsidered,
    int ArticlesEvaluated,
    int ArticlesClustered,
    int RelevantCount,
    int IrrelevantCount,
    int UncertainCount,
    int ExpansionQueries,
    int ExpansionNew,
    int ExpansionRelevant,
    string ClusteringMethod,
    IReadOnlyList<TopicClusterDto> Topics,
    string EmbeddingModel);

public sealed record NewsCandidateDto(
    MoveNewsDto Article,
    string Decision,
    string DecisionSource,
    string Category,
    double Confidence,
    string Reason);

public sealed record CandidatesResponse(
    string Symbol,
    DateOnly AsOfDate,
    string NewsSource,
    IReadOnlyList<NewsCandidateDto> Items);

// Thread member inspection (traceability): the exact cached articles behind
// the requested ids — the same rows the clustering consumed. RequestedCount
// vs Items.Count exposes cache shortfalls; missing ids are skipped loudly
// server-side, never invented.
public sealed record ThreadArticlesResponse(
    string Symbol,
    DateOnly AsOfDate,
    string NewsSource,
    int RequestedCount,
    IReadOnlyList<NewsCandidateDto> Items);

public sealed record CompareBriefResponse(
    IReadOnlyList<string> Symbols,
    DateOnly AsOfDate,
    string NewsSource,
    IReadOnlyList<string> Terms,
    ClusterBriefDto? Brief);

public sealed record CrossThreadArticleDto(string Id, string Title, string Url);

public sealed record CrossThreadPairDto(
    string ASymbol,
    string ATitle,
    string BSymbol,
    string BTitle,
    double MeanSimilarity,
    double BestMatch,
    double BestMatchShared,
    double BestMatchSpecific,
    double? CohesionA,
    double? CohesionB,
    IReadOnlyList<string> SharedTerms,
    IReadOnlyList<CrossThreadArticleDto> AMembers,
    IReadOnlyList<CrossThreadArticleDto> BMembers,
    double PValue,
    double AdjustedPValue,
    bool Significant,
    // Per-dimension contract, present only when the feature flags are on.
    // Omitted from the JSON entirely when null, so the flag-off payload is
    // byte-identical to the previous response.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    SimilarityContract? Dimensions = null);

public sealed record CompareThreadsResponse(
    IReadOnlyList<string> Symbols,
    DateOnly AsOfDate,
    string NewsSource,
    IReadOnlyList<CrossThreadPairDto> Pairs,
    int DuplicatePairsSkipped,
    int TestedPairs,
    string EmbeddingModel);

public sealed record CopilotBriefResponse(
    string Symbol,
    DateOnly AsOfDate,
    string Action,
    ClusterBriefDto? Brief);

public sealed record NoteIssueDto(string Ref, string Verdict, string Detail);

public sealed record ExplainerResponse(
    string Question,
    string Answer,
    IReadOnlyList<string> CitedSections,
    string Model);

public sealed record ReviewResponse(
    string Symbol,
    DateOnly AsOfDate,
    IReadOnlyList<NoteIssueDto> Issues);

public sealed record MovesResponse(
    CompanySummaryDto Company,
    DateOnly DecisionDate,
    string NewsSource,
    WindowSummaryDto Summary,
    IReadOnlyList<KeyMoveDto> KeyMoves,
    Dictionary<string, MoveEvidenceDto> EvidenceByDate,
    IReadOnlyList<PricePointDto> WindowPrices,
    UncertaintyIndexDto Uncertainty,
    Dictionary<string, string> Regimes);
