using Microsoft.EntityFrameworkCore;

namespace StockTimeMachine;

// EF Core adapter for the account port. The DbContext stays confined to
// Infrastructure; controllers only see IAppUserStore.
public sealed class AppUserStore : IAppUserStore
{
    private readonly StockTimeMachineDbContext _db;

    public AppUserStore(StockTimeMachineDbContext db) => _db = db;

    public Task<bool> AnyAsync(CancellationToken ct = default) => _db.AppUsers.AnyAsync(ct);

    public Task<AppUser?> FindByUsernameAsync(string username, CancellationToken ct = default) =>
        _db.AppUsers.FirstOrDefaultAsync(u => u.Username == username, ct);

    public async Task AddAsync(AppUser user, CancellationToken ct = default)
    {
        _db.AppUsers.Add(user);
        await _db.SaveChangesAsync(ct);
    }
}
