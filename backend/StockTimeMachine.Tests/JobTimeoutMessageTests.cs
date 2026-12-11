using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The reaper's message must state the timeout that was actually applied,
// not a hard-coded 60 minutes (the value is configurable).
public class JobTimeoutMessageTests
{
    [Fact]
    public async Task ReapStale_Message_ReflectsConfiguredTimeout()
    {
        var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        using var db = new StockTimeMachineDbContext(options);
        db.InvestigationJobs.Add(new InvestigationJob
        {
            Status = JobStatuses.Running,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-2),
        });
        await db.SaveChangesAsync();

        var store = new InvestigationJobStore(
            new DelegateDbContextFactory<StockTimeMachineDbContext>(
                () => new StockTimeMachineDbContext(options)),
            NullLogger<InvestigationJobStore>.Instance);
        await store.ReapStaleAsync(TimeSpan.FromMinutes(30));

        // The reaper wrote through its own context; drop this context's
        // tracked copy so the assertion reads the committed row.
        db.ChangeTracker.Clear();
        var job = await db.InvestigationJobs.AsNoTracking().SingleAsync();
        Assert.Equal(JobStatuses.Timeout, job.Status);
        Assert.Contains("30-minute", job.Error);
    }
}
