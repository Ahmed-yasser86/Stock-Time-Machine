namespace StockTimeMachine;

// Typed view of the "Qdrant" configuration section. Host and key remain
// server-side secrets; the store is simply unavailable when either is empty.
public sealed class QdrantOptions
{
    public const string SectionName = "Qdrant";
    public const int DefaultPort = 6334;

    public string Host { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public int Port { get; set; } = DefaultPort;
}
