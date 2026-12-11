using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The SSE job stream keeps its store alive for up to an hour while polling.
// The store must therefore create and dispose a context per operation instead
// of holding one for the lifetime of the request.
public class InvestigationJobStoreContextLifetimeTests
{
    private sealed class TrackingFactory : IDbContextFactory<StockTimeMachineDbContext>
    {
        private readonly string _dbName = Guid.NewGuid().ToString();

        public int Created { get; private set; }
        public int Disposed { get; private set; }

        public StockTimeMachineDbContext CreateDbContext()
        {
            Created++;
            var options = new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(_dbName).Options;
            return new TrackedDbContext(options, () => Disposed++);
        }

        public Task<StockTimeMachineDbContext> CreateDbContextAsync(CancellationToken ct = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class TrackedDbContext : StockTimeMachineDbContext
    {
        private readonly Action _onDispose;
        private bool _counted;

        public TrackedDbContext(DbContextOptions<StockTimeMachineDbContext> options, Action onDispose)
            : base(options) => _onDispose = onDispose;

        private void Count()
        {
            if (_counted) return;
            _counted = true;
            _onDispose();
        }

        public override void Dispose()
        {
            Count();
            base.Dispose();
        }

        public override ValueTask DisposeAsync()
        {
            Count();
            return base.DisposeAsync();
        }
    }

    [Fact]
    public async Task GetAsync_EachCallCreatesAndDisposesItsOwnContext()
    {
        var factory = new TrackingFactory();
        var store = new InvestigationJobStore(factory, NullLogger<InvestigationJobStore>.Instance);

        Assert.Null(await store.GetAsync("missing-1"));
        Assert.Null(await store.GetAsync("missing-2"));

        // One context per poll, all returned: nothing is held between calls.
        Assert.Equal(2, factory.Created);
        Assert.Equal(2, factory.Disposed);
    }
}
