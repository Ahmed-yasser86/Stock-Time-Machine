using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Local accounts, PBKDF2 password storage, HS256 JWTs, and the
// private-by-default API policy. The contract suite runs with auth disabled;
// this suite runs it enabled against an isolated in-memory database.
public class AuthTests : IClassFixture<AuthTests.Factory>
{
    private readonly Factory _factory;

    public AuthTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        // One database for the whole factory: setup and later requests must
        // observe the same account rows.
        private readonly string _dbName = Guid.NewGuid().ToString();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Auth:RequireAuthentication", "true");
            builder.UseSetting("Auth:JwtSecret", "test-secret-that-is-at-least-32-chars!!");
            builder.ConfigureServices(services =>
            {
                var stale = services
                    .Where(d => d.ServiceType == typeof(DbContextOptions<StockTimeMachineDbContext>) ||
                                d.ServiceType == typeof(DbContextOptions) ||
                                d.ServiceType == typeof(StockTimeMachineDbContext) ||
                                d.ServiceType == typeof(IDbContextFactory<StockTimeMachineDbContext>))
                    .ToList();
                foreach (var d in stale) services.Remove(d);
                services.AddScoped(_ => new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                    .UseInMemoryDatabase(_dbName).Options);
                services.AddScoped<StockTimeMachineDbContext>();
                services.AddScoped<IDbContextFactory<StockTimeMachineDbContext>>(sp =>
                {
                    var options = sp.GetRequiredService<DbContextOptions<StockTimeMachineDbContext>>();
                    return new DelegateDbContextFactory<StockTimeMachineDbContext>(
                        () => new StockTimeMachineDbContext(options));
                });
            });
        }
    }

    private static JwtTokenService Tokens(string secret = "test-secret-that-is-at-least-32-chars!!") =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:JwtSecret"] = secret,
            ["Auth:Issuer"] = "iss",
            ["Auth:Audience"] = "aud",
            ["Auth:AccessTokenMinutes"] = "60",
        }).Build());

    private static string Mint(string secret, string header, string payload)
    {
        static string Enc(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var input = Enc(header) + "." + Enc(payload);
        var sig = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes(input));
        return input + "." + Convert.ToBase64String(sig).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    [Fact]
    public void Jwt_IssueThenValidate_Roundtrips()
    {
        var tokens = Tokens();
        var token = tokens.Issue(new AuthenticatedUser("u1", "owner"));

        var user = tokens.Validate(token);

        Assert.NotNull(user);
        Assert.Equal("u1", user!.Id);
        Assert.Equal("owner", user.Username);
    }

    [Fact]
    public void Jwt_WrongSecret_Rejected()
    {
        var token = Tokens().Issue(new AuthenticatedUser("u1", "owner"));

        Assert.Null(Tokens("another-secret-that-is-at-least-32-ch!").Validate(token));
    }

    [Fact]
    public void Jwt_TamperedPayload_Rejected()
    {
        var tokens = Tokens();
        var token = tokens.Issue(new AuthenticatedUser("u1", "owner"));
        var parts = token.Split('.');
        var payload = JsonSerializer.Serialize(new { sub = "admin", name = "admin", iss = "iss", aud = "aud", exp = 9999999999 });

        var forged = parts[0] + "." + Convert.ToBase64String(Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_') + "." + parts[2];

        Assert.Null(tokens.Validate(forged));
    }

    [Fact]
    public void Jwt_Expired_Rejected()
    {
        var secret = "test-secret-that-is-at-least-32-chars!!";
        var token = Mint(secret, """{"alg":"HS256","typ":"JWT"}""",
            $$"""{"sub":"u1","name":"owner","iss":"iss","aud":"aud","exp":{{DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds()}}}""");

        Assert.Null(Tokens(secret).Validate(token));
    }

    [Fact]
    public void Jwt_AlgNone_Rejected()
    {
        var secret = "test-secret-that-is-at-least-32-chars!!";
        static string Enc(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var token = Enc("""{"alg":"none","typ":"JWT"}""") + "." +
                    Enc($$"""{"sub":"u1","iss":"iss","aud":"aud","exp":{{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}}}""") + ".";

        Assert.Null(Tokens(secret).Validate(token));
    }

    [Fact]
    public void Jwt_UnconfiguredSecret_RejectsEverything()
    {
        var tokens = Tokens(secret: "");

        Assert.False(tokens.IsConfigured);
        Assert.Null(tokens.Validate("anything"));
        Assert.Throws<InvalidOperationException>(() => tokens.Issue(new AuthenticatedUser("u1", "owner")));
    }

    [Fact]
    public void PasswordHash_VerifyRoundtrip_AndRejectsWrong()
    {
        var stored = PasswordHasher.Hash("correct horse");

        Assert.True(PasswordHasher.Verify("correct horse", stored));
        Assert.False(PasswordHasher.Verify("wrong horse", stored));
        Assert.False(PasswordHasher.Verify("correct horse", "not-a-hash"));
        Assert.NotEqual(stored, PasswordHasher.Hash("correct horse"));
    }

    [Fact]
    public async Task Api_AnonymousRequest_IsRejected()
    {
        var client = _factory.CreateClient();

        var resp = await client.GetAsync("/api/timemachine/methodology");

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Api_SetupLoginAndAccessControl()
    {
        var client = _factory.CreateClient();

        var state = await client.GetFromJsonAsync<JsonElement>("/api/auth/state");
        Assert.False(state.GetProperty("hasUsers").GetBoolean());

        var setup = await client.PostAsJsonAsync("/api/auth/setup",
            new { username = "Owner", password = "correct horse" });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var setupBody = await setup.Content.ReadFromJsonAsync<JsonElement>();
        var token = setupBody.GetProperty("token").GetString();
        Assert.Equal("owner", setupBody.GetProperty("username").GetString());

        var secondSetup = await client.PostAsJsonAsync("/api/auth/setup",
            new { username = "other", password = "password123" });
        Assert.Equal(HttpStatusCode.Conflict, secondSetup.StatusCode);

        var wrong = await client.PostAsJsonAsync("/api/auth/login",
            new { username = "owner", password = "wrong horse" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        // Bearer path (API clients).
        var bearer = _factory.CreateClient();
        bearer.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK,
            (await bearer.GetAsync("/api/timemachine/methodology")).StatusCode);

        // Cookie path (the SPA and EventSource).
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { username = "owner", password = "correct horse" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.Add("Cookie", cookie);
        var meResp = await client.SendAsync(me);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var meBody = await meResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("owner", meBody.GetProperty("username").GetString());

        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout)).StatusCode);
    }
}
