using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StockTimeMachine;

namespace StockTimeMachine.Web.Hosting;

// Job-table housekeeping off the request path: at startup and then on an
// interval it reaps running rows whose process died and prunes terminal rows
// past retention. Every replica runs it; reaping is guarded by the row
// concurrency token and pruning is idempotent, so overlapping passes
// converge instead of conflicting.
public sealed class InvestigationJobMaintenanceService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _retention;
    private readonly TimeSpan _interval;
    private readonly ILogger<InvestigationJobMaintenanceService> _logger;

    public InvestigationJobMaintenanceService(
        IServiceScopeFactory scopes,
        IConfiguration config,
        ILogger<InvestigationJobMaintenanceService> logger)
    {
        _scopes = scopes;
        _logger = logger;
        _timeout = TimeSpan.FromMinutes(ReadPositive(config["Jobs:TimeoutMinutes"], 60));
        _retention = TimeSpan.FromDays(ReadPositive(config["Jobs:RetentionDays"], 7));
        _interval = TimeSpan.FromMinutes(ReadPositive(config["Jobs:MaintenanceIntervalMinutes"], 5));
    }

    private static double ReadPositive(string? raw, double fallback) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IInvestigationJobStore>();
        await store.ReapStaleAsync(_timeout, ct);
        await store.PruneAsync(_retention, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation job maintenance pass failed; retrying next interval");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                    return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
