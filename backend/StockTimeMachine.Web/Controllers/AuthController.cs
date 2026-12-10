using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockTimeMachine.Web.Middleware;

namespace StockTimeMachine.Web.Controllers;

// Local account flow: first-run setup, sign in/out and a state probe the UI
// uses to choose between "create account" and "sign in". Sessions are HS256
// JWTs delivered as an httpOnly cookie (EventSource cannot set headers) and
// also returned in the body for API clients.
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private static readonly Regex UsernameShape = new("^[a-z0-9._-]+$", RegexOptions.Compiled);

    private readonly StockTimeMachineDbContext _db;
    private readonly JwtTokenService _tokens;

    public AuthController(StockTimeMachineDbContext db, JwtTokenService tokens)
    {
        _db = db;
        _tokens = tokens;
    }

    public sealed record Credentials(string? Username, string? Password);
    public sealed record AuthState(bool HasUsers, bool Authenticated, string? Username);
    public sealed record AuthResponse(string Token, DateTimeOffset ExpiresAt, string Username);

    [HttpGet("state")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthState>> State(CancellationToken ct)
    {
        var hasUsers = await _db.AppUsers.AnyAsync(ct);
        var name = User.Identity?.IsAuthenticated == true ? User.Identity.Name : null;
        return Ok(new AuthState(hasUsers, name is not null, name));
    }

    // First-run only: once any account exists, registration is closed.
    [HttpPost("setup")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Setup([FromBody] Credentials request, CancellationToken ct)
    {
        if (await _db.AppUsers.AnyAsync(ct))
            return Conflict(new ProblemDetails { Detail = "An account already exists. Sign in instead." });
        if (Validate(request) is { } problem)
            return BadRequest(new ProblemDetails { Detail = problem });
        var user = new AppUser
        {
            Username = Normalize(request.Username),
            PasswordHash = PasswordHasher.Hash(request.Password!),
        };
        _db.AppUsers.Add(user);
        await _db.SaveChangesAsync(ct);
        return Ok(Issue(user));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] Credentials request, CancellationToken ct)
    {
        var username = Normalize(request.Username);
        var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Username == username, ct);
        // Same work and same answer for unknown users and wrong passwords.
        var ok = user is not null && PasswordHasher.Verify(request.Password ?? "", user.PasswordHash);
        if (!ok)
            return Unauthorized(new ProblemDetails { Detail = "Wrong username or password." });
        return Ok(Issue(user!));
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete(JwtCookieAuthenticationHandler.CookieName);
        return NoContent();
    }

    [HttpGet("me")]
    public ActionResult<AuthState> Me() =>
        Ok(new AuthState(true, true, User.Identity?.Name));

    private AuthResponse Issue(AppUser user)
    {
        var token = _tokens.Issue(new AuthenticatedUser(user.Id, user.Username));
        Response.Cookies.Append(JwtCookieAuthenticationHandler.CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = "/",
            MaxAge = _tokens.Lifetime,
        });
        return new AuthResponse(token, DateTimeOffset.UtcNow.Add(_tokens.Lifetime), user.Username);
    }

    private static string Normalize(string? username) =>
        (username ?? "").Trim().ToLowerInvariant();

    private static string? Validate(Credentials request)
    {
        var username = Normalize(request.Username);
        if (username.Length is < 3 or > 64 || !UsernameShape.IsMatch(username))
            return "Username must be 3-64 characters: letters, digits, dot, underscore or dash.";
        if ((request.Password ?? "").Length < 8)
            return "Password must be at least 8 characters.";
        return null;
    }
}
