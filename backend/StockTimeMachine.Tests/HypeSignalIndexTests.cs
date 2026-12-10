using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// PERF-004: the signals request must read supporters from a persisted signal
// index instead of loading and re-evaluating the whole registry. These tests
// pin the index's correctness against the full-scan oracle and its lifecycle
// (written on save, rebuilt by backfill, version-aware).
public class HypeSignalIndexTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static StockTimeMachineDbContext NewDb() => new(
        new DbContextOptionsBuilder<StockTimeMachineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static HypeCaseStore NewStore(StockTimeMachineDbContext db) =>
        new(db, NullLogger<HypeCaseStore>.Instance);

    private static HypeCase Case(
        string symbol, DateOnly peak, string direction = SentimentDivergence.Disagree,
        string? caseJson = null)
    {
        var detail = new HypeCaseDetail
        {
            CompanySymbol = symbol,
            PeakDate = peak,
            SentimentDirection = direction,
        };
        return new HypeCase
        {
            Id = symbol + ":" + peak.ToString("yyyy-MM-dd"),
            CompanySymbol = symbol,
            PeakDate = peak,
            DecisionDate = peak,
            Completeness = HypeCompleteness.Full,
            SentimentDirection = direction,
            CaseJson = caseJson ?? JsonSerializer.Serialize(detail, WebJson),
        };
    }

    [Fact]
    public async Task SaveAsync_IndexesFiredSignals()
    {
        var db = NewDb();
        var store = NewStore(db);
        var row = Case("NFLX", new DateOnly(2026, 6, 10));

        await store.SaveAsync(row);

        Assert.True(await store.SignalsIndexIsCurrentAsync());
        var supporters = await store.ListBySignalAsync(
            "sentiment-split", new DateOnly(2026, 6, 15), "");
        Assert.Single(supporters);
        Assert.Equal(row.Id, supporters[0].Id);
    }

    [Fact]
    public async Task SaveAsync_DetailChange_RemovesStaleSignal()
    {
        var db = NewDb();
        var store = NewStore(db);
        var row = Case("NFLX", new DateOnly(2026, 6, 10));
        await store.SaveAsync(row);

        row.SentimentDirection = SentimentDivergence.Unknown;
        row.CaseJson = JsonSerializer.Serialize(new HypeCaseDetail
        {
            CompanySymbol = row.CompanySymbol,
            PeakDate = row.PeakDate,
            SentimentDirection = SentimentDivergence.Unknown,
        }, WebJson);
        await store.SaveAsync(row);

        Assert.Empty(await store.ListBySignalAsync(
            "sentiment-split", new DateOnly(2026, 6, 15), ""));
    }

    [Fact]
    public async Task ListBySignalAsync_ExcludesSelfAndFuture()
    {
        var db = NewDb();
        var store = NewStore(db);
        var early = Case("AAA", new DateOnly(2026, 6, 1));
        var late = Case("BBB", new DateOnly(2026, 6, 20));
        await store.SaveAsync(early);
        await store.SaveAsync(late);

        var bounded = await store.ListBySignalAsync(
            "sentiment-split", new DateOnly(2026, 6, 10), "");
        var excluding = await store.ListBySignalAsync(
            "sentiment-split", new DateOnly(2026, 6, 20), early.Id);

        Assert.Equal(new[] { early.Id }, bounded.Select(r => r.Id));
        Assert.Equal(new[] { late.Id }, excluding.Select(r => r.Id));
    }

    [Fact]
    public async Task BackfillSignalsAsync_IndexesCasesWrittenBeforeTheIndex()
    {
        var db = NewDb();
        var legacy = Case("NFLX", new DateOnly(2026, 6, 10));
        db.HypeCases.Add(legacy);
        await db.SaveChangesAsync();
        var store = NewStore(db);

        Assert.False(await store.SignalsIndexIsCurrentAsync());

        var changed = await store.BackfillSignalsAsync();

        Assert.True(changed > 0);
        Assert.True(await store.SignalsIndexIsCurrentAsync());
        Assert.Single(await store.ListBySignalAsync(
            "sentiment-split", new DateOnly(2026, 6, 15), ""));
        Assert.Equal(0, await store.BackfillSignalsAsync());
    }

    [Fact]
    public async Task ListBySignalAsync_MatchesFullScanForEverySignal()
    {
        var db = NewDb();
        var store = NewStore(db);
        var rows = new[]
        {
            Case("AAA", new DateOnly(2026, 6, 1)),
            Case("BBB", new DateOnly(2026, 6, 2), SentimentDivergence.Unknown),
            Case("CCC", new DateOnly(2026, 6, 3)),
            Case("DDD", new DateOnly(2026, 6, 4), caseJson: "{not json"),
        };
        foreach (var row in rows)
            await store.SaveAsync(row);

        var library = await store.ListAllAsync();
        var signals = library
            .Select(HypeCaseLibrary.TryReadDetail)
            .Where(d => d is not null)
            .SelectMany(d => HypeSignals.Evaluate(d!).Select(m => m.SignalId))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(signals);

        foreach (var signal in signals)
        {
            var oracle = HypeSupport.FindSupportingCases(
                    library, signal, "", new DateOnly(2026, 6, 15), NullLogger.Instance)
                .Select(s => s.Row.Id).OrderBy(id => id).ToList();
            var indexed = (await store.ListBySignalAsync(
                    signal, new DateOnly(2026, 6, 15), ""))
                .Select(r => r.Id).OrderBy(id => id).ToList();
            Assert.Equal(oracle, indexed);
        }
    }

    [Fact]
    public async Task ListForMiningAsync_MatchesListAllTake()
    {
        var db = NewDb();
        var store = NewStore(db);
        foreach (var (symbol, day) in new[] { ("CCC", 3), ("AAA", 1), ("BBB", 2), ("DDD", 4) })
            await store.SaveAsync(Case(symbol, new DateOnly(2026, 6, day)));

        var all = await store.ListAllAsync();
        var bounded = await store.ListForMiningAsync(3);

        Assert.Equal(all.Take(3).Select(r => r.Id), bounded.Select(r => r.Id));
    }
}
