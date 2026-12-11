using System.Text.Json;

namespace StockTimeMachine.RealBenchmark;

// Article-level embedding store. JSONL of id<TAB>base64(float32) so a rerun
// only embeds what is new; the existing Evaluation corpus format is exported
// alongside it for compatibility with the production-primitive runners.
public sealed class ArticleEmbeddingStore
{
    private readonly Dictionary<string, float[]> _vectors = new(StringComparer.Ordinal);
    private readonly string _path;
    private readonly object _lock = new();

    public ArticleEmbeddingStore(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;
        foreach (var line in File.ReadLines(path))
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            var id = line[..tab];
            var bytes = Convert.FromBase64String(line[(tab + 1)..]);
            var vector = new float[bytes.Length / sizeof(float)];
            Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
            _vectors[id] = vector;
        }
    }

    public int Count => _vectors.Count;
    public bool Contains(string id) => _vectors.ContainsKey(id);
    public float[] this[string id] => _vectors[id];
    public IReadOnlyDictionary<string, float[]> All => _vectors;

    public void Add(string id, float[] vector)
    {
        lock (_lock)
        {
            if (_vectors.ContainsKey(id)) return;
            _vectors[id] = vector;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var bytes = new byte[vector.Length * sizeof(float)];
            Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
            File.AppendAllText(_path, id + "\t" + Convert.ToBase64String(bytes) + "\n");
        }
    }

    public void ExportCorpus(string path, IReadOnlyDictionary<string, string> companyByArticle)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer = new StreamWriter(path);
        foreach (var (id, vector) in _vectors.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var company = companyByArticle.TryGetValue(id, out var c) ? c : "UNKNOWN";
            writer.WriteLine($"{id}|{company}|{JsonSerializer.Serialize(vector)}");
        }
    }
}
