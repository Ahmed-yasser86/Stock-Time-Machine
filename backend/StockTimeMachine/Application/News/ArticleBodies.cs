namespace StockTimeMachine;

// One bounded body-text rule for every prompt that quotes articles: fetch the
// full body only when the client is enabled and the caller still has budget,
// otherwise keep the description; always cap the length.
public static class ArticleBodies
{
    public static async Task<(string Text, bool Fetched)> FetchAsync(
        IArticleContentClient bodies,
        NewsArticle article,
        bool canFetch,
        CancellationToken ct)
    {
        var text = article.Description ?? "";
        if (!canFetch || !bodies.IsEnabled || string.IsNullOrWhiteSpace(article.Url))
            return (text, false);
        var fetched = await bodies.FetchBodyAsync(article.Url, ct);
        return fetched is null ? (text, false) : (fetched.Markdown, true);
    }

    public static string Truncate(string text, int maxChars) =>
        text.Length > maxChars ? text[..maxChars] : text;
}
