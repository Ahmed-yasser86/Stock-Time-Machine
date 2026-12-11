using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StockTimeMachine.AttributionStudy;

// Owner-only blinding manifest. Registry ids are "SYMBOL:yyyy-MM-dd", so any
// unkeyed hash of them can be brute-forced over a date range. Case ids are
// therefore HMAC-SHA256(registryId) under a random per-study salt, and this
// manifest is the only way back. It is study-owner material and must never be
// shipped with a review packet: anyone holding the salt can enumerate dates.
public sealed class CaseIndex
{
    private readonly Dictionary<string, string> _registryToCase = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _caseToRegistry = new(StringComparer.Ordinal);
    private readonly byte[] _salt;

    private CaseIndex(byte[] salt) => _salt = salt;

    public string Salt => Convert.ToBase64String(_salt);

    public IReadOnlyDictionary<string, string> Cases => _caseToRegistry;

    public static CaseIndex CreateNew() => new(RandomNumberGenerator.GetBytes(32));

    public static CaseIndex FromSalt(string salt) =>
        new(Convert.FromBase64String(salt));

    public string CaseId(string registryId)
    {
        if (_registryToCase.TryGetValue(registryId, out var existing))
            return existing;

        var baseId = "case-" + Convert.ToHexString(
            HMACSHA256.HashData(_salt, Encoding.UTF8.GetBytes(registryId)))[..10].ToLowerInvariant();
        var candidate = baseId;
        var suffix = 0;
        while (_caseToRegistry.ContainsKey(candidate))
            candidate = baseId + "-" + (++suffix).ToString(CultureInfo.InvariantCulture);

        _registryToCase[registryId] = candidate;
        _caseToRegistry[candidate] = registryId;
        return candidate;
    }

    public string? RegistryId(string caseId) =>
        _caseToRegistry.TryGetValue(caseId, out var registryId) ? registryId : null;

    public string ToJson() => JsonSerializer.Serialize(
        new { salt = Salt, cases = _caseToRegistry },
        new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });

    public static CaseIndex Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("salt", out var saltElement) ||
            saltElement.ValueKind != JsonValueKind.String)
            throw new FormatException("case index needs a base64 salt");

        var index = FromSalt(saltElement.GetString() ?? "");
        if (root.TryGetProperty("cases", out var cases) && cases.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in cases.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String)
                    continue;
                var registryId = entry.Value.GetString() ?? "";
                index._caseToRegistry[entry.Name] = registryId;
                index._registryToCase[registryId] = entry.Name;
            }
        }
        return index;
    }
}
