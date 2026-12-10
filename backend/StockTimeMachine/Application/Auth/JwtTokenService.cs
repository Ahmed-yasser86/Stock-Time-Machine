using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace StockTimeMachine;

public sealed record AuthenticatedUser(string Id, string Username);

// Minimal HS256 JWT: no external package (the project's no-new-packages rule).
// Only our own token shape is accepted: `alg` must be exactly HS256, the
// signature is compared in constant time, and expiry/issuer/audience are
// required. "none" and algorithm-confusion tokens never reach a comparison.
public sealed class JwtTokenService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly byte[] _secret;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly TimeSpan _lifetime;

    public JwtTokenService(IConfiguration config)
    {
        _secret = Encoding.UTF8.GetBytes(config["Auth:JwtSecret"] ?? "");
        _issuer = config["Auth:Issuer"] ?? "stock-time-machine";
        _audience = config["Auth:Audience"] ?? "stock-time-machine-ui";
        _lifetime = TimeSpan.FromMinutes(
            int.TryParse(config["Auth:AccessTokenMinutes"], out var m) && m > 0 ? m : 480);
    }

    public bool IsConfigured => _secret.Length >= 32;
    public TimeSpan Lifetime => _lifetime;

    public string Issue(AuthenticatedUser user)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Auth:JwtSecret must be at least 32 characters.");
        var now = DateTimeOffset.UtcNow;
        var header = Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }, Json));
        var payload = Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            sub = user.Id,
            name = user.Username,
            iss = _issuer,
            aud = _audience,
            iat = now.ToUnixTimeSeconds(),
            exp = now.Add(_lifetime).ToUnixTimeSeconds(),
        }, Json));
        var signingInput = header + "." + payload;
        return signingInput + "." + Encode(Sign(signingInput));
    }

    public AuthenticatedUser? Validate(string? token)
    {
        if (!IsConfigured || string.IsNullOrEmpty(token))
            return null;
        var parts = token.Split('.');
        if (parts.Length != 3)
            return null;
        try
        {
            using (var header = JsonDocument.Parse(Decode(parts[0])))
            {
                if (!header.RootElement.TryGetProperty("alg", out var alg) ||
                    !string.Equals(alg.GetString(), "HS256", StringComparison.Ordinal))
                    return null;
            }
            var expected = Sign(parts[0] + "." + parts[1]);
            var actual = Decode(parts[2]);
            if (actual.Length != expected.Length ||
                !CryptographicOperations.FixedTimeEquals(actual, expected))
                return null;

            using var payload = JsonDocument.Parse(Decode(parts[1]));
            var root = payload.RootElement;
            if (!root.TryGetProperty("exp", out var exp) ||
                exp.GetInt64() <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return null;
            if (!root.TryGetProperty("iss", out var iss) || iss.GetString() != _issuer)
                return null;
            if (!root.TryGetProperty("aud", out var aud) || aud.GetString() != _audience)
                return null;
            var id = root.TryGetProperty("sub", out var sub) ? sub.GetString() ?? "" : "";
            var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            return id.Length == 0 ? null : new AuthenticatedUser(id, name);
        }
        catch (JsonException) { return null; }
        catch (FormatException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private byte[] Sign(string input) =>
        HMACSHA256.HashData(_secret, Encoding.ASCII.GetBytes(input));

    private static string Encode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
