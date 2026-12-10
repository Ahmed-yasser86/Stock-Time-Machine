namespace StockTimeMachine.Web.Health;

// Readiness is expressed through a probe so the degraded path can be verified
// without a real database. Liveness never consults it.
public interface IDatabaseHealthProbe
{
    Task<bool> CanConnectAsync(CancellationToken ct = default);
}

public sealed class DatabaseHealthProbe : IDatabaseHealthProbe
{
    private readonly StockTimeMachineDbContext _db;

    public DatabaseHealthProbe(StockTimeMachineDbContext db) => _db = db;

    public Task<bool> CanConnectAsync(CancellationToken ct = default) => _db.Database.CanConnectAsync(ct);
}
