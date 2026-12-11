namespace StockTimeMachine.Web.Hosting;

// Bounds how many Server-Sent Events responses one process keeps open. A live
// stream holds a request, its DI scope and its response for as long as the
// client stays connected, so an unbounded count is an unbounded resource
// leak. Bounded waiting lets a short burst queue instead of failing; a client
// that waits too long is rejected explicitly (the EventSource reconnects).
public sealed class SseConnectionGate
{
    private readonly SemaphoreSlim _slots;
    private int _active;

    public SseConnectionGate(int capacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity), "SSE capacity must be at least one.");
        Capacity = capacity;
        _slots = new SemaphoreSlim(capacity, capacity);
    }

    public int Capacity { get; }
    public int Active => Volatile.Read(ref _active);

    // Returns a lease that releases exactly once, or null when the bounded wait
    // expires first.
    public async Task<IDisposable?> TryAcquireAsync(TimeSpan wait, CancellationToken ct)
    {
        if (!await _slots.WaitAsync(wait, ct))
            return null;
        Interlocked.Increment(ref _active);
        return new Lease(this);
    }

    private void Release()
    {
        Interlocked.Decrement(ref _active);
        _slots.Release();
    }

    private sealed class Lease : IDisposable
    {
        private SseConnectionGate? _gate;
        public Lease(SseConnectionGate gate) => _gate = gate;
        // Exchange guarantees a double Dispose cannot hand the slot back twice.
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
