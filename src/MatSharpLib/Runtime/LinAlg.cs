using System.Numerics;

namespace MatSharpLib.Runtime;

/// <summary>Dense linear algebra on column-major storage: multiply, solve (LU / QR), inverse, determinant, matrix power.</summary>
public static class LinAlg
{
    static void Need2D(Mat a)
    {
        if (a.Dims.Length > 2) throw new MatException("MATLAB:square", "Operation is not defined for N-D arrays.");
    }

    public static Mat MatMul(Mat a, Mat b)
    {
        Need2D(a); Need2D(b);
        int m = a.Dims[0], k = a.Dims[1], n = b.Dims[1];
        if (k != b.Dims[0])
            throw new MatException("MATLAB:innerdim", "Incorrect dimensions for matrix multiplication. Check that the number of columns in the first matrix matches the number of rows in the second matrix. To operate on each element of the matrix individually, use TIMES (.*) for elementwise multiplication.");
        var rc = a.Class == MClass.Single || b.Class == MClass.Single ? MClass.Single : MClass.Double;
        if (a.Im != null || b.Im != null)
        {
            var re = new double[m * n];
            var im = new double[m * n];
            for (int j = 0; j < n; j++)
                for (int p = 0; p < k; p++)
                {
                    double br = b.Re[j * k + p], bi = b.Im?[j * k + p] ?? 0;
                    for (int i = 0; i < m; i++)
                    {
                        double ar = a.Re[p * m + i], ai = a.Im?[p * m + i] ?? 0;
                        re[j * m + i] += ar * br - ai * bi;
                        im[j * m + i] += ar * bi + ai * br;
                    }
                }
            return Ops.Normalize(new Mat(rc, new[] { m, n }, re, im));
        }
        var c = new double[m * n];
        var A = a.Re; var B = b.Re;
        for (int j = 0; j < n; j++)
        {
            int cj = j * m;
            for (int p = 0; p < k; p++)
            {
                double bv = B[j * k + p];
                if (bv == 0) continue;
                int ap = p * m;
                for (int i = 0; i < m; i++) c[cj + i] += A[ap + i] * bv;
            }
        }
        if (rc == MClass.Single) for (int i = 0; i < c.Length; i++) c[i] = (float)c[i];
        return new Mat(rc, new[] { m, n }, c);
    }

    // ---- LU with partial pivoting ----
    public sealed class LuResult
    {
        public double[] LU = Array.Empty<double>();
        public int[] Piv = Array.Empty<int>();
        public int N;
        public int Sign = 1;
        public bool Singular;
    }

    public static LuResult Lu(double[] a, int n)
    {
        var lu = (double[])a.Clone();
        var piv = new int[n];
        for (int i = 0; i < n; i++) piv[i] = i;
        var res = new LuResult { LU = lu, Piv = piv, N = n };
        double scale = 0;
        foreach (var x in a) scale = Math.Max(scale, Math.Abs(x));
        for (int k = 0; k < n; k++)
        {
            int p = k;
            double best = Math.Abs(lu[k * n + k]);
            for (int i = k + 1; i < n; i++)
            {
                double v = Math.Abs(lu[k * n + i]);
                if (v > best) { best = v; p = i; }
            }
            if (best <= scale * n * 2.220446049250313e-16) res.Singular = true;
            if (best == 0) continue;
            if (p != k)
            {
                for (int j = 0; j < n; j++) (lu[j * n + k], lu[j * n + p]) = (lu[j * n + p], lu[j * n + k]);
                (piv[k], piv[p]) = (piv[p], piv[k]);
                res.Sign = -res.Sign;
            }
            double d = lu[k * n + k];
            for (int i = k + 1; i < n; i++) lu[k * n + i] /= d;
            for (int j = k + 1; j < n; j++)
            {
                double f = lu[j * n + k];
                if (f == 0) continue;
                for (int i = k + 1; i < n; i++) lu[j * n + i] -= lu[k * n + i] * f;
            }
        }
        return res;
    }

    static double[] LuSolve(LuResult f, double[] b, int nrhs)
    {
        int n = f.N;
        var x = new double[n * nrhs];
        for (int c = 0; c < nrhs; c++)
        {
            for (int i = 0; i < n; i++) x[c * n + i] = b[c * n + f.Piv[i]];
            for (int k = 0; k < n; k++)
            {
                double xk = x[c * n + k];
                if (xk == 0) continue;
                for (int i = k + 1; i < n; i++) x[c * n + i] -= f.LU[k * n + i] * xk;
            }
            for (int k = n - 1; k >= 0; k--)
            {
                x[c * n + k] /= f.LU[k * n + k];
                double xk = x[c * n + k];
                for (int i = 0; i < k; i++) x[c * n + i] -= f.LU[k * n + i] * xk;
            }
        }
        return x;
    }

    public static Mat LDivide(Mat a, Mat b)
    {
        Need2D(a); Need2D(b);
        if (a.Im != null || b.Im != null) throw new MatException("MATLAB:UndefinedFunction", "Complex linear solves are not supported yet.");
        int m = a.Dims[0], n = a.Dims[1];
        if (b.Dims[0] != m)
            throw new MatException("MATLAB:dimagree", "Matrix dimensions must agree.");
        int nrhs = b.Dims[1];
        if (m == n)
        {
            var f = Lu(a.Re, n);
            if (f.Singular) Ops.EmitWarning("Matrix is singular to working precision.");
            return new Mat(MClass.Double, new[] { n, nrhs }, LuSolve(f, b.Re, nrhs));
        }
        return new Mat(MClass.Double, new[] { n, nrhs }, LeastSquares(a.Re, m, n, b.Re, nrhs));
    }

    public static Mat RDivide(Mat a, Mat b)
    {
        // a / b = (b' \ a')'
        var r = LDivide((Mat)Ops.Transpose(b, false), (Mat)Ops.Transpose(a, false));
        return (Mat)Ops.Transpose(r, false);
    }

    // least squares (m > n) or minimum-norm (m < n) through Householder QR
    static double[] LeastSquares(double[] a, int m, int n, double[] b, int nrhs)
    {
        if (m >= n)
        {
            var (qr, tau) = HouseholderQr(a, m, n);
            var x = new double[n * nrhs];
            for (int c = 0; c < nrhs; c++)
            {
                var y = new double[m];
                Array.Copy(b, c * m, y, 0, m);
                for (int k = 0; k < n; k++) ApplyReflector(qr, m, k, tau[k], y);
                for (int k = n - 1; k >= 0; k--)
                {
                    double s = y[k];
                    for (int j = k + 1; j < n; j++) s -= qr[j * m + k] * x[c * n + j];
                    x[c * n + k] = s / qr[k * m + k];
                }
            }
            return x;
        }
        // minimum norm: A' = QR, x = Q * (R' \ b)
        var at = new double[n * m];
        for (int i = 0; i < m; i++) for (int j = 0; j < n; j++) at[i * n + j] = a[j * m + i];
        var (qr2, tau2) = HouseholderQr(at, n, m);
        var xr = new double[n * nrhs];
        for (int c = 0; c < nrhs; c++)
        {
            var z = new double[m];
            for (int k = 0; k < m; k++)
            {
                double s = b[c * m + k];
                for (int j = 0; j < k; j++) s -= qr2[k * n + j] * z[j];
                z[k] = s / qr2[k * n + k];
            }
            var y = new double[n];
            Array.Copy(z, y, m);
            for (int k = m - 1; k >= 0; k--) ApplyReflector(qr2, n, k, tau2[k], y);
            Array.Copy(y, 0, xr, c * n, n);
        }
        return xr;
    }

    // in-place Householder QR; reflectors stored below the diagonal, R on and above
    public static (double[] qr, double[] tau) HouseholderQr(double[] a, int m, int n)
    {
        var qr = (double[])a.Clone();
        int kmax = Math.Min(m, n);
        var tau = new double[kmax];
        for (int k = 0; k < kmax; k++)
        {
            if (k == m - 1) continue;   // one element left: H = I, as in LAPACK (keeps the sign)
            double norm = 0;
            for (int i = k; i < m; i++) norm = Math.Sqrt(norm * norm + qr[k * m + i] * qr[k * m + i]);
            if (norm == 0) continue;
            double alpha = qr[k * m + k];
            double beta = alpha >= 0 ? -norm : norm;
            tau[k] = (beta - alpha) / beta;
            double scale = 1.0 / (alpha - beta);
            for (int i = k + 1; i < m; i++) qr[k * m + i] *= scale;
            qr[k * m + k] = beta;
            for (int j = k + 1; j < n; j++)
            {
                double s = qr[j * m + k];
                for (int i = k + 1; i < m; i++) s += qr[k * m + i] * qr[j * m + i];
                s *= tau[k];
                qr[j * m + k] -= s;
                for (int i = k + 1; i < m; i++) qr[j * m + i] -= s * qr[k * m + i];
            }
        }
        return (qr, tau);
    }

    static void ApplyReflector(double[] qr, int m, int k, double tau, double[] y)
    {
        if (tau == 0) return;
        double s = y[k];
        for (int i = k + 1; i < m; i++) s += qr[k * m + i] * y[i];
        s *= tau;
        y[k] -= s;
        for (int i = k + 1; i < m; i++) y[i] -= s * qr[k * m + i];
    }

    public static Mat Inv(Mat a)
    {
        Need2D(a);
        if (a.Dims[0] != a.Dims[1]) throw new MatException("MATLAB:square", "Argument must be a square matrix.");
        if (a.Im != null) throw new MatException("MATLAB:UndefinedFunction", "Complex inverse is not supported yet.");
        int n = a.Dims[0];
        var f = Lu(a.Re, n);
        if (f.Singular) Ops.EmitWarning("Matrix is singular to working precision.");
        var id = new double[n * n];
        for (int i = 0; i < n; i++) id[i * n + i] = 1;
        if (f.Singular && Enumerable.Range(0, n).Any(i => f.LU[i * n + i] == 0))
        {
            var inf = new double[n * n];
            Array.Fill(inf, double.PositiveInfinity);
            return new Mat(MClass.Double, new[] { n, n }, inf);
        }
        return new Mat(MClass.Double, new[] { n, n }, LuSolve(f, id, n));
    }

    public static double Det(Mat a)
    {
        Need2D(a);
        if (a.Dims[0] != a.Dims[1]) throw new MatException("MATLAB:square", "Matrix must be square.");
        int n = a.Dims[0];
        if (n == 0) return 1;
        var f = Lu(a.Re, n);
        double d = f.Sign;
        for (int i = 0; i < n; i++) d *= f.LU[i * n + i];
        return d;
    }

    public static Mat MatPower(Mat a, Mat b)
    {
        if (b.Re.Length == 1 && a.Re.Length != 1)
        {
            Need2D(a);
            if (a.Dims[0] != a.Dims[1]) throw new MatException("MATLAB:square", "For x^y, at least one argument must be scalar. Use POWER (.^) for elementwise power.");
            double p = b.Re[0];
            if (p != Math.Floor(p)) throw new MatException("MATLAB:UndefinedFunction", "Non-integer matrix powers are not supported yet.");
            int n = a.Dims[0];
            Mat baseM = a;
            long e = (long)p;
            if (e < 0) { baseM = Inv(a); e = -e; }
            var result = Identity(n);
            while (e > 0)
            {
                if ((e & 1) == 1) result = MatMul(result, baseM);
                baseM = MatMul(baseM, baseM);
                e >>= 1;
            }
            return result;
        }
        if (a.Re.Length == 1 && b.Re.Length != 1 && a.Im == null && a.Re[0] > 0)
        {
            Need2D(b);
            if (b.Dims[0] != b.Dims[1]) throw new MatException("MATLAB:square", "For x^y, at least one argument must be scalar. Use POWER (.^) for elementwise power.");
            // s^A = expm (log (s) * A)
            double ls = Math.Log(a.Re[0]);
            return Builtins.LinAlgFns.Expm(new Mat(b.Dims, b.Re.Select(x => x * ls).ToArray()));
        }
        throw new MatException("MATLAB:UndefinedFunction", "For x^y, at least one argument must be scalar. Use POWER (.^) for elementwise power.");
    }

    public static Mat Identity(int n, int m = -1)
    {
        if (m < 0) m = n;
        var d = new double[n * m];
        for (int i = 0; i < Math.Min(n, m); i++) d[i * n + i] = 1;
        return new Mat(MClass.Double, new[] { n, m }, d);
    }
}
