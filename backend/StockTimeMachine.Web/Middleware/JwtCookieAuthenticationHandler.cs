using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace StockTimeMachine.Web.Middleware;

// Authenticates the HS256 JWT carried either as the stm_token cookie (so
// EventSource, which cannot set headers, still authenticates) or as an
// Authorization bearer header (API clients). Anything invalid stays
// anonymous; the authorization fallback policy decides what that may reach.
// Part of the shared framework: no package is added.
public sealed class JwtCookieAuthenticationHandler
    : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "local-jwt";
    public const string CookieName = "stm_token";

    public JwtCookieAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var tokens = Context.RequestServices.GetRequiredService<JwtTokenService>();
        var token = Request.Cookies[CookieName];
        if (string.IsNullOrEmpty(token))
        {
            var header = Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                token = header["Bearer ".Length..].Trim();
        }
        var user = tokens.Validate(token);
        if (user is null)
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Username),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(principal, SchemeName)));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.ContentType = "application/problem+json";
        await Response.WriteAsync("{\"title\":\"Sign in required\",\"detail\":\"Sign in to use the investigation API.\",\"status\":401}");
    }
}
