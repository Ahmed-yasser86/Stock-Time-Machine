namespace StockTimeMachine.AttributionStudy;

public enum FixtureStratum
{
    SyndicationChain,
    IndependentPair,
    SameCompanyDifferentStory,
    SameStoryDifferentCompany,
    NearIdenticalTitleDifferentBody,
    CrawlLagReversed,
    UndatedPaywalled,
    SameDayDuplicate,
}

// One controlled story. The query is the narrative being attributed; documents
// are the candidate versions. Ground truth is part of the fixture definition,
// never "the earliest row in the dataset".
public sealed record StoryFixture(
    string Id,
    string Symbol,
    string QueryDocumentId,
    string QueryNarrative,
    FixtureStratum Stratum,
    IReadOnlyList<StudyDocument> Documents,
    StoryLabels Labels)
{
    public StudyDocument QueryDocument =>
        Documents.First(d => string.Equals(d.Id, QueryDocumentId, StringComparison.Ordinal));
}
