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
        using var db = new StockTimeMachineDbContext(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        db.InvestigationJobs.Add(new InvestigationJob
        {
            Status = JobStatuses.Running,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-2),
        });
        await db.SaveChangesAsync();

        var store = new InvestigationJobStore(db, NullLogger<InvestigationJobStore>.Instance);
        await store.ReapStaleAsync(TimeSpan.FromMinutes(30));

        var job = await db.InvestigationJobs.SingleAsync();
        Assert.Equal(JobStatuses.Timeout, job.Status);
        Assert.Contains("30-minute", job.Error);
    }
}
