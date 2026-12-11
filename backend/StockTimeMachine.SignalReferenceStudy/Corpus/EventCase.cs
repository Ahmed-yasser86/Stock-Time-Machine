namespace StockTimeMachine.SignalReferenceStudy;

// The harness's own view of a frozen case snapshot. It deliberately mirrors
// only the fields the study uses: no production type is referenced, and the
// post-peak reaction series is not represented at all, so hindsight cannot
// leak into a reviewer prompt.
public sealed class EventCase
{
    public string CompanySymbol { get; set; } = "";
    public DateOnly PeakDate { get; set; }
    public double DailyReturnPct { get; set; }
    public List<string> Flags { get; set; } = new();
    public string SentimentDirection { get; set; } = "";
    public List<EventThread> PrePeakThreads { get; set; } = new();
    public Dictionary<string, string> RegimePath { get; set; } = new();
    public EventEvidence Evidence { get; set; } = new();
    public Dictionary<string, string> CompletenessByArea { get; set; } = new();
}

public sealed class EventThread
{
    public List<string> LabelTerms { get; set; } = new();
    public string RepresentativeTitle { get; set; } = "";
    public List<string> ArticleIds { get; set; } = new();
    public Dictionary<string, DateOnly> ArticleDates { get; set; } = new();
    public double? RelevanceRate { get; set; }
    public string TopCategory { get; set; } = "";
    public string CategoryBasis { get; set; } = "";
}

public sealed class EventEvidence
{
    public int NewsCount { get; set; }
    public int FilingCount { get; set; }
    public int SocialCount { get; set; }
    public List<string> UnavailableLayers { get; set; } = new();
    public List<EventNewsItem> News { get; set; } = new();
    public List<EventFiling> Filings { get; set; } = new();
}

public sealed class EventNewsItem
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime PublishedAt { get; set; }
}

public sealed class EventFiling
{
    public string FormType { get; set; } = "";
    public DateTime FiledAt { get; set; }
}
