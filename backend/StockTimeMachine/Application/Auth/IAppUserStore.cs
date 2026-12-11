namespace StockTimeMachine;

// Account persistence port: the web layer validates and issues tokens, the
// Infrastructure adapter owns EF Core. Keeps controllers free of DbContext.
public interface IAppUserStore
{
    Task<bool> AnyAsync(CancellationToken ct = default);
    Task<AppUser?> FindByUsernameAsync(string username, CancellationToken ct = default);
    Task AddAsync(AppUser user, CancellationToken ct = default);
}
