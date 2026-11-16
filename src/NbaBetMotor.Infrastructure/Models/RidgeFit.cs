namespace NbaBetMotor.Infrastructure.Models;

internal sealed class RidgeFit(int columns, int minRows)
{
    private readonly double[,] xtx = new double[columns, columns];
    private readonly double[] xty = new double[columns];
    public int Rows { get; private set; }

    public void Add(double[] x, int y)
    {
        for (var i = 0; i < columns; i++)
        {
            if (x[i] == 0) continue;
            xty[i] += x[i] * y;
            for (var j = 0; j <= i; j++) xtx[i, j] += x[i] * x[j];
        }
        Rows++;
    }

    public double[]? Solve(int n) => Solve(n, null);

    // Select a subset of the common design matrix for paired feature comparisons.
    public double[]? Solve(int[] selected) => Solve(selected.Length, selected);

    private double[]? Solve(int n, int[]? selected)
    {
        if (Rows < minRows) return null;
        // Cholesky decomposition of the positive-definite ridge matrix; intercept is unpenalized.
        var lower = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j <= i; j++)
            {
                var a = selected?[i] ?? i;
                    var b = selected?[j] ?? j;
                    var value = xtx[Math.Max(a, b), Math.Min(a, b)] + (i == j && i != 0 ? 1 : 0);
                for (var k = 0; k < j; k++) value -= lower[i, k] * lower[j, k];
                lower[i, j] = i == j ? Math.Sqrt(value) : value / lower[j, j];
            }
        }
        var w = new double[n];
        for (var i = 0; i < n; i++)
        {
            var value = xty[selected?[i] ?? i];
            for (var j = 0; j < i; j++) value -= lower[i, j] * w[j];
            w[i] = value / lower[i, i];
        }
        for (var i = n - 1; i >= 0; i--)
        {
            var value = w[i];
            for (var j = i + 1; j < n; j++) value -= lower[j, i] * w[j];
            w[i] = value / lower[i, i];
        }
        return w;
    }
}
