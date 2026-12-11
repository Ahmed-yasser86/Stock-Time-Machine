namespace StockTimeMachine;

// Resampling schemes shared by the calibration analyses. All take an explicit
// SeededRandom so every report is reproducible from its recorded seed.
public static class Resampling
{
    public static T[] Permute<T>(IReadOnlyList<T> items, SeededRandom rng)
    {
        var copy = items.ToList();
        rng.Shuffle(copy);
        return copy.ToArray();
    }

    // Circular block permutation: rotate to a random offset, cut the circle
    // into consecutive blocks of `blockLength`, shuffle the block order and
    // concatenate. Without replacement, so the output is an exact permutation
    // of the input (marginals preserved) while local run structure survives
    // inside blocks. The right null for an autocorrelated series.
    public static T[] CircularBlockPermute<T>(IReadOnlyList<T> items, int blockLength, SeededRandom rng)
    {
        int n = items.Count;
        if (n == 0) return Array.Empty<T>();
        int length = Math.Clamp(blockLength, 1, n);
        int offset = rng.NextInt(n);
        var chunks = new List<List<T>>();
        for (int pos = 0; pos < n; pos += length)
        {
            var chunk = new List<T>(Math.Min(length, n - pos));
            for (int k = 0; k < length && pos + k < n; k++)
                chunk.Add(items[(offset + pos + k) % n]);
            chunks.Add(chunk);
        }
        rng.Shuffle(chunks);
        return chunks.SelectMany(c => c).ToArray();
    }

    // Latin hypercube over a box: every dimension is stratified into exactly
    // `samples` equal-probability cells, one point per cell, independently
    // permuted across dimensions. Better space coverage than plain random.
    public static double[][] LatinHypercube(
        int dimensions, int samples, IReadOnlyList<double> lower,
        IReadOnlyList<double> upper, SeededRandom rng)
    {
        var result = new double[samples][];
        for (int i = 0; i < samples; i++) result[i] = new double[dimensions];
        for (int d = 0; d < dimensions; d++)
        {
            var strata = Enumerable.Range(0, samples).ToArray();
            rng.Shuffle(strata);
            var span = upper[d] - lower[d];
            for (int i = 0; i < samples; i++)
                result[i][d] = lower[d] + (strata[i] + rng.NextDouble()) / samples * span;
        }
        return result;
    }
}
