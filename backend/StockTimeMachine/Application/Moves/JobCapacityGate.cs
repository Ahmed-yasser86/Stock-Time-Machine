namespace StockTimeMachine;

// Bounds how many background investigations may run at once. Each successful
// entry must be paired with exactly one Exit; callers own that pairing.
public sealed class JobCapacityGate : IDisposable
{
    private readonly SemaphoreSlim _slots;

    public int Capacity { get; }

    public JobCapacityGate(int capacity)
    {
        Capacity = capacity < 1 ? 1 : capacity;
        _slots = new SemaphoreSlim(Capacity, Capacity);
    }

    public int Available => _slots.CurrentCount;

    public bool TryEnter() => _slots.Wait(0);

    public void Exit() => _slots.Release();

    public void Dispose() => _slots.Dispose();
}
