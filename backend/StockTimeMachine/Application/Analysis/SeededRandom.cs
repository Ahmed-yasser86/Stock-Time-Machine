namespace StockTimeMachine;

// SplitMix64: tiny, fast, fully deterministic PRNG used to record and replay
// every resampling seed in the calibration reports. Not cryptographic.
public sealed class SeededRandom
{
    private ulong _state;

    public SeededRandom(ulong seed) => _state = seed;

    public ulong NextULong()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    // [0, 1) with 53 bits of precision.
    public double NextDouble() => (NextULong() >> 11) * (1.0 / 9007199254740992.0);

    public int NextInt(int exclusiveMax)
    {
        if (exclusiveMax <= 1) return 0;
        return (int)(NextDouble() * exclusiveMax);
    }

    public void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = NextInt(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}
