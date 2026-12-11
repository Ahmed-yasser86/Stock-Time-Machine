using System.Security.Cryptography;
using System.Text;

namespace StockTimeMachine.SignalReferenceStudy;

public sealed record ModelReply(string? Text, bool FromCache, long PromptChars, long ResponseChars);

public interface IStudyModel
{
    string ModelId { get; }
    Task<ModelReply> GenerateAsync(string prompt, CancellationToken ct = default);
}

// Thin adapter over the project's configured Gemini client. The study supplies
// its own prompts; the client supplies transport, credentials and pacing.
public sealed class GeminiStudyModel : IStudyModel
{
    private readonly IGeminiClient _gemini;

    public GeminiStudyModel(IGeminiClient gemini) =>
        _gemini = gemini ?? throw new ArgumentNullException(nameof(gemini));

    public string ModelId => _gemini.SummaryModel;

    public async Task<ModelReply> GenerateAsync(string prompt, CancellationToken ct = default)
    {
        var text = await _gemini.GenerateJsonAsync(prompt, ct);
        return new ModelReply(text, false, prompt.Length, text?.Length ?? 0);
    }
}

// Content-addressed disk cache: the key covers model, prompt version and the
// full prompt, so an identical call is deterministic and free. Failed or empty
// replies are never cached.
public sealed class CachingStudyModel : IStudyModel
{
    public const string DefaultPromptVersion = "study-v1";

    private readonly IStudyModel _inner;
    private readonly string _cacheDirectory;
    private readonly string _promptVersion;

    public CachingStudyModel(IStudyModel inner, string cacheDirectory, string promptVersion = DefaultPromptVersion)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (string.IsNullOrWhiteSpace(cacheDirectory))
            throw new ArgumentException("cache directory is required", nameof(cacheDirectory));
        _cacheDirectory = cacheDirectory;
        _promptVersion = promptVersion;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public string ModelId => _inner.ModelId;

    public static string CacheKey(string modelId, string promptVersion, string prompt) =>
        Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{modelId}\n{promptVersion}\ntemperature=0\n{prompt}")));

    public async Task<ModelReply> GenerateAsync(string prompt, CancellationToken ct = default)
    {
        var key = CacheKey(_inner.ModelId, _promptVersion, prompt);
        var path = Path.Combine(_cacheDirectory, key + ".txt");
        if (File.Exists(path))
        {
            var cached = await File.ReadAllTextAsync(path, ct);
            return new ModelReply(cached, true, prompt.Length, cached.Length);
        }

        var reply = await _inner.GenerateAsync(prompt, ct);
        if (!string.IsNullOrWhiteSpace(reply.Text))
        {
            var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(temp, reply.Text, ct);
            File.Move(temp, path, overwrite: true);
        }
        return reply;
    }
}
