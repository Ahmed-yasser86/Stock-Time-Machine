namespace StockTimeMachine.Evaluation;

// Numerical building blocks shared by the pooling mechanisms: log-domain
// Sinkhorn primitives and a rectangular Hungarian assignment.
internal static class MechanismMath
{
    public static double LogSumExp(ReadOnlySpan<double> xs)
    {
        if (xs.Length == 0) return double.NegativeInfinity;
        double max = xs[0];
        for (int i = 1; i < xs.Length; i++) if (xs[i] > max) max = xs[i];
        if (double.IsNegativeInfinity(max)) return max;
        double sum = 0;
        for (int i = 0; i < xs.Length; i++) sum += Math.Exp(xs[i] - max);
        return max + Math.Log(sum);
    }

    // Balanced entropic OT: returns the plan for cost C and marginals p, q.
    // Log-domain so tiny regularizations stay stable; converged when the
    // largest potential update is below tolerance.
    public static double[,] Sinkhorn(
        double[,] cost, double[] p, double[] q, double epsilon, int maxIterations, double tolerance = 1e-9)
    {
        int n = p.Length, m = q.Length;
        var scaled = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) scaled[i, j] = cost[i, j] / epsilon;
        var logP = new double[n];
        var logQ = new double[m];
        for (int i = 0; i < n; i++) logP[i] = Math.Log(Math.Max(p[i], 1e-300));
        for (int j = 0; j < m; j++) logQ[j] = Math.Log(Math.Max(q[j], 1e-300));

        var f = new double[n];
        var g = new double[m];
        var scratch = new double[Math.Max(n, m)];
        for (int it = 0; it < maxIterations; it++)
        {
            double change = 0;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < m; j++) scratch[j] = g[j] / epsilon - scaled[i, j];
                var next = epsilon * (logP[i] - LogSumExp(scratch.AsSpan(0, m)));
                change = Math.Max(change, Math.Abs(next - f[i]));
                f[i] = next;
            }
            for (int j = 0; j < m; j++)
            {
                for (int i = 0; i < n; i++) scratch[i] = f[i] / epsilon - scaled[i, j];
                var next = epsilon * (logQ[j] - LogSumExp(scratch.AsSpan(0, n)));
                change = Math.Max(change, Math.Abs(next - g[j]));
                g[j] = next;
            }
            if (change < tolerance) break;
        }
        var plan = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
                plan[i, j] = Math.Exp((f[i] + g[j]) / epsilon - scaled[i, j]);
        return plan;
    }

    // Unbalanced OT with KL marginal penalties (generalized Sinkhorn). The
    // exponent rho/(rho+epsilon) is what lets transported mass shrink when no
    // cheap match exists instead of forcing every cluster to match.
    public static double[,] UnbalancedSinkhorn(
        double[,] cost, double[] p, double[] q, double epsilon, double penalty,
        int maxIterations, double tolerance = 1e-9)
    {
        int n = p.Length, m = q.Length;
        var scaled = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) scaled[i, j] = cost[i, j] / epsilon;
        var logP = new double[n];
        var logQ = new double[m];
        for (int i = 0; i < n; i++) logP[i] = Math.Log(Math.Max(p[i], 1e-300));
        for (int j = 0; j < m; j++) logQ[j] = Math.Log(Math.Max(q[j], 1e-300));

        var f = new double[n];
        var g = new double[m];
        var scratch = new double[Math.Max(n, m)];
        var exponent = penalty / (penalty + epsilon);
        for (int it = 0; it < maxIterations; it++)
        {
            double change = 0;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < m; j++) scratch[j] = g[j] / epsilon - scaled[i, j];
                var next = exponent * epsilon * (logP[i] - LogSumExp(scratch.AsSpan(0, m)));
                change = Math.Max(change, Math.Abs(next - f[i]));
                f[i] = next;
            }
            for (int j = 0; j < m; j++)
            {
                for (int i = 0; i < n; i++) scratch[i] = f[i] / epsilon - scaled[i, j];
                var next = exponent * epsilon * (logQ[j] - LogSumExp(scratch.AsSpan(0, n)));
                change = Math.Max(change, Math.Abs(next - g[j]));
                g[j] = next;
            }
            if (change < tolerance) break;
        }
        var plan = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
                plan[i, j] = Math.Exp((f[i] + g[j]) / epsilon - scaled[i, j]);
        return plan;
    }

    // Minimum-cost assignment, rows <= cols after internal padding.
    // Returns the column chosen for each row (-1 when a padded row).
    public static int[] Assign(double[,] cost)
    {
        int n = cost.GetLength(0), m = cost.GetLength(1);
        if (n == 0 || m == 0) return Enumerable.Repeat(-1, n).ToArray();
        int size = Math.Max(n, m);
        var a = new double[size + 1, size + 1];
        double pad = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
            {
                a[i + 1, j + 1] = cost[i, j];
                pad = Math.Max(pad, Math.Abs(cost[i, j]));
            }
        for (int i = n; i < size; i++)
            for (int j = 1; j <= size; j++) a[i + 1, j] = pad + 1;
        for (int j = m; j < size; j++)
            for (int i = 1; i <= size; i++) a[i, j + 1] = pad + 1;

        var u = new double[size + 1];
        var v = new double[size + 1];
        var p = new int[size + 1];
        var way = new int[size + 1];
        for (int i = 1; i <= size; i++)
        {
            p[0] = i;
            int j0 = 0;
            var minv = Enumerable.Repeat(double.PositiveInfinity, size + 1).ToArray();
            var used = new bool[size + 1];
            do
            {
                used[j0] = true;
                int i0 = p[j0], j1 = 0;
                double delta = double.PositiveInfinity;
                for (int j = 1; j <= size; j++)
                {
                    if (used[j]) continue;
                    double cur = a[i0, j] - u[i0] - v[j];
                    if (cur < minv[j])
                    {
                        minv[j] = cur;
                        way[j] = j0;
                    }
                    if (minv[j] < delta)
                    {
                        delta = minv[j];
                        j1 = j;
                    }
                }
                for (int j = 0; j <= size; j++)
                {
                    if (used[j])
                    {
                        u[p[j]] += delta;
                        v[j] -= delta;
                    }
                    else
                    {
                        minv[j] -= delta;
                    }
                }
                j0 = j1;
            } while (p[j0] != 0);
            do
            {
                int j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            } while (j0 != 0);
        }

        var result = Enumerable.Repeat(-1, n).ToArray();
        for (int j = 1; j <= size; j++)
            if (p[j] >= 1 && p[j] <= n && j <= m) result[p[j] - 1] = j - 1;
        return result;
    }
}
