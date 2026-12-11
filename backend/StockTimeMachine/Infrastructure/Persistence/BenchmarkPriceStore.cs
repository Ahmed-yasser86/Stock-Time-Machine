using Microsoft.EntityFrameworkCore;

namespace StockTimeMachine;

// EF implementation of the benchmark-close cache. Sits under Infrastructure
// like every other persistence adapter; callers depend on the port only.
public class BenchmarkPriceStore : IBenchmarkPriceStore
{
    private readonly StockTimeMachineDbContext _db;

    public BenchmarkPriceStore(StockTimeMachineDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<BenchmarkPrice>> GetRangeAsync(
        string benchmarkSymbol, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var symbol = benchmarkSymbol.Trim().ToUpperInvariant();
        return await _db.BenchmarkPrices
            .AsNoTracking()
            .Where(p => p.BenchmarkSymbol == symbol && p.Date >= from && p.Date <= to)
            .OrderBy(p => p.Date)
            .ToListAsync(ct);
    }

    public async Task StoreAsync(IEnumerable<BenchmarkPrice> prices, CancellationToken ct = default)
    {
        var incoming = prices
            .Where(p => !string.IsNullOrWhiteSpace(p.BenchmarkSymbol))
            .Select(p => new BenchmarkPrice
            {
                BenchmarkSymbol = p.BenchmarkSymbol.Trim().ToUpperInvariant(),
                Date = p.Date,
                Close = p.Close,
            })
            .GroupBy(p => (p.BenchmarkSymbol, p.Date))
            .Select(g => g.Last())
            .ToList();
        if (incoming.Count == 0)
            return;

        // Key-set read: only the symbols/dates in hand, never the whole cache.
        var symbols = incoming.Select(p => p.BenchmarkSymbol).Distinct().ToList();
        var minDate = incoming.Min(p => p.Date);
        var maxDate = incoming.Max(p => p.Date);
        var existingRows = await _db.BenchmarkPrices
            .Where(p => symbols.Contains(p.BenchmarkSymbol) && p.Date >= minDate && p.Date <= maxDate)
            .ToListAsync(ct);
        var existing = existingRows.ToDictionary(p => (p.BenchmarkSymbol, p.Date));

        foreach (var row in incoming)
        {
            if (existing.TryGetValue((row.BenchmarkSymbol, row.Date), out var stored))
                stored.Close = row.Close;
            else
                _db.BenchmarkPrices.Add(row);
        }
        await _db.SaveChangesAsync(ct);
    }
}
