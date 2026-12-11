using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// The detached pipeline task is fire-and-forget by design, but its failure
// still has to be observed: an unobserved faulted task disappears silently
// and the only trace left is a missing log line. The continuation must log
// the exception and return the capacity slot.
public class InvestigationJobRunnerErrorObservationTests
{
    private sealed class ScopeFactory : IServiceScopeFactory
    {
        private readonly IServiceProvider _provider;
        public ScopeFactory(IServiceProvider provider) => _provider = provider;
        public IServiceScope CreateScope() => new Scope(_provider);

        private sealed class Scope : IServiceScope
        {
            public Scope(IServiceProvider provider) => ServiceProvider = provider;
            public IServiceProvider ServiceProvider { get; }
            public void Dispose() { }
        }
    }

    private sealed class Provider : IServiceProvider
    {
        private readonly IInvestigationJobStore _store;
        public Provider(IInvestigationJobStore store) => _store = store;

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IInvestigationJobStore))
                return _store;
            // Resolution happens before the pipeline's own try/catch, so the
            // detached task faults instead of being turned into a failed job.
            if (serviceType == typeof(IMoveDetectionService))
                throw new InvalidOperationException("pipeline dependency exploded");
            return null;
        }
    }

    private sealed class CapturingLogger : ILogger<InvestigationJobRunner>
    {
        public ConcurrentQueue<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, exception, formatter(state, exception)));
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }

    [Fact]
    public async Task FaultedPipelineTask_IsObservedAndLogged_AndSlotIsReleased()
    {
        var store = new Mock<IInvestigationJobStore>();
        store.Setup(s => s.CreateAsync(It.IsAny<InvestigationJob>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((InvestigationJob job, CancellationToken _) => job);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:MaxConcurrent"] = "1",
        }).Build();
        var logger = new CapturingLogger();
        var runner = new InvestigationJobRunner(
            new ScopeFactory(new Provider(store.Object)), config, logger);

        await runner.StartAsync("AAPL", new DateOnly(2026, 6, 15), NewsSources.Gdelt);

        var observed = await WaitUntilAsync(
            () => logger.Entries.Any(e => e.Level == LogLevel.Error), TimeSpan.FromSeconds(5));
        Assert.True(observed, "the faulted pipeline task was never observed or logged");
        Assert.Contains(logger.Entries, e =>
            e.Exception is AggregateException aggregate && aggregate.InnerException is InvalidOperationException);

        // Capacity was returned: a second job is admitted instead of 429-ing.
        await runner.StartAsync("MSFT", new DateOnly(2026, 6, 15), NewsSources.Gdelt);
    }
}
