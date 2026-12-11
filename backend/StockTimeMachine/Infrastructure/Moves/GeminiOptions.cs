namespace StockTimeMachine;

// Typed view of the "Gemini" configuration section. The API key stays
// server-side; an empty key disables the client instead of failing requests.
public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";

    public string ApiKey { get; set; } = "";
    public string EmbeddingModel { get; set; } = "gemini-embedding-2-preview";
    public string SummaryModel { get; set; } = "gemini-3.5-flash-lite";
}
