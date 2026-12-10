namespace StockTimeMachine;

// Local account for the research UI. Passwords are stored only as a PBKDF2
// digest; sessions are stateless HS256 JWTs signed with Auth:JwtSecret.
public class AppUser
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
