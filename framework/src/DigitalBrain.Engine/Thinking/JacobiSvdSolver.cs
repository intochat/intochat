namespace DigitalBrain.Engine.Thinking;

public static class JacobiSvdSolver
{
    public static float[] SolveOrthogonalProcrustes(ReadOnlySpan<float> crossCovariance, int rows, int cols)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(rows, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(cols, 0);
        if (crossCovariance.Length != rows * cols)
        {
            throw new ArgumentException("Cross-covariance length must equal rows * cols.", nameof(crossCovariance));
        }

        var m = new double[crossCovariance.Length];
        for (var i = 0; i < crossCovariance.Length; i++) { m[i] = crossCovariance[i]; }
        return SolveOrthogonalProcrustes(m, rows, cols);
    }

    public static float[] SolveOrthogonalProcrustes(double[] m, int rows, int cols)
    {
        if (rows < cols) { return SolveTransposed(m, rows, cols); }
        var g = BuildGramMatrix(m, rows, cols);
        var (eigVals, vMat) = SymmetricJacobiEigen(g, cols, maxSweeps: 18);
        var w = BuildWhiteningTransform(eigVals, vMat, cols);
        var p = new float[rows * cols];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var acc = 0.0;
                for (var k = 0; k < cols; k++) { acc += m[(r * cols) + k] * w[(k * cols) + c]; }
                p[(r * cols) + c] = (float)acc;
            }
        }
        return p;
    }

    private static float[] SolveTransposed(double[] m, int rows, int cols)
    {
        var mt = new double[cols * rows];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++) { mt[(c * rows) + r] = m[(r * cols) + c]; }
        }
        var pt = SolveOrthogonalProcrustes(mt, cols, rows);
        var p = new float[rows * cols];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++) { p[(r * cols) + c] = pt[(c * rows) + r]; }
        }
        return p;
    }

    private static double[] BuildGramMatrix(double[] m, int rows, int cols)
    {
        var g = new double[cols * cols];
        for (var r = 0; r < rows; r++)
        {
            var rOff = r * cols;
            for (var i = 0; i < cols; i++)
            {
                var mri = m[rOff + i];
                if (Math.Abs(mri) <= 1e-15) { continue; }
                for (var j = i; j < cols; j++) { g[(i * cols) + j] += mri * m[rOff + j]; }
            }
        }
        for (var i = 0; i < cols; i++) { for (var j = 0; j < i; j++) { g[(i * cols) + j] = g[(j * cols) + i]; } }
        return g;
    }

    private static double[] BuildWhiteningTransform(double[] eigVals, double[] vMat, int cols)
    {
        var w = new double[cols * cols];
        for (var k = 0; k < cols; k++)
        {
            if (eigVals[k] <= 1e-10) { continue; }
            var invSigma = 1.0 / Math.Sqrt(eigVals[k]);
            for (var i = 0; i < cols; i++)
            {
                var vik = vMat[(i * cols) + k] * invSigma;
                for (var j = 0; j < cols; j++) { w[(i * cols) + j] += vik * vMat[(j * cols) + k]; }
            }
        }
        return w;
    }

    public static (double[] Eigenvalues, double[] Eigenvectors) SymmetricJacobiEigen(double[] a, int n, int maxSweeps = 20)
    {
        var work = (double[])a.Clone();
        var v = new double[n * n];
        for (var i = 0; i < n; i++) { v[(i * n) + i] = 1.0; }
        for (var sweep = 0; sweep < maxSweeps; sweep++)
        {
            if (RunJacobiSweep(work, v, n) <= 1e-10) { break; }
        }
        var eig = new double[n];
        for (var i = 0; i < n; i++) { eig[i] = work[(i * n) + i]; }
        return (eig, v);
    }

    private static double RunJacobiSweep(double[] work, double[] v, int n)
    {
        var maxOff = 0.0;
        for (var p = 0; p < n - 1; p++)
        {
            for (var q = p + 1; q < n; q++)
            {
                var apq = work[(p * n) + q];
                var abs = Math.Abs(apq);
                if (abs > maxOff) { maxOff = abs; }
                if (abs > 1e-11) { RotateJacobiPair(work, v, n, p, q, apq); }
            }
        }
        return maxOff;
    }

    private static void RotateJacobiPair(double[] work, double[] v, int n, int p, int q, double apq)
    {
        double app = work[(p * n) + p], aqq = work[(q * n) + q], tau = (aqq - app) / (2.0 * apq);
        var t = tau >= 0.0 ? 1.0 / (tau + Math.Sqrt(1.0 + (tau * tau))) : -1.0 / (-tau + Math.Sqrt(1.0 + (tau * tau)));
        double c = 1.0 / Math.Sqrt(1.0 + (t * t)), s = t * c;
        work[(p * n) + p] = app - (t * apq);
        work[(q * n) + q] = aqq + (t * apq);
        work[(p * n) + q] = work[(q * n) + p] = 0.0;
        for (var r = 0; r < n; r++)
        {
            if (r != p && r != q)
            {
                double arp = work[(r * n) + p], arq = work[(r * n) + q];
                work[(r * n) + p] = work[(p * n) + r] = (c * arp) - (s * arq);
                work[(r * n) + q] = work[(q * n) + r] = (s * arp) + (c * arq);
            }
            double vrp = v[(r * n) + p], vrq = v[(r * n) + q];
            v[(r * n) + p] = (c * vrp) - (s * vrq);
            v[(r * n) + q] = (s * vrp) + (c * vrq);
        }
    }
}
