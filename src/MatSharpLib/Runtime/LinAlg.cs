using System.Numerics;
using MathemaSharp.Kernels;
using MathemaSharp.LinearAlgebra;
using MatSharpLib.Builtins;

namespace MatSharpLib.Runtime;

/// <summary>MATLAB's linear algebra over column-major storage: multiply, solve, inverse, determinant, matrix power. The arithmetic is that of
/// <c>MathemaSharp.Kernels</c> and <c>MathemaSharp.LinearAlgebra</c>, in single precision for single data.</summary>
public static class LinAlg
{
    static void Need2D(Mat a)
    {
        if (a.Dims.Length > 2) throw new MatException("MATLAB:square", "Operation is not defined for N-D arrays.");
    }

    static bool IsSingle(Mat a, Mat b) => a.Class == MClass.Single || b.Class == MClass.Single;

    // MatSharp stores by columns, the shared factorisations by rows
    static T[] Rows<T>(double[] columns, int m, int n) where T : IFloatingPointIeee754<T>
    {
        var rows = new T[m * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < m; i++) rows[i * n + j] = T.CreateTruncating(columns[j * m + i]);
        return rows;
    }

    static double[] Columns<T>(T[] rows, int m, int n) where T : IFloatingPointIeee754<T>
    {
        var columns = new double[m * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < m; i++) columns[j * m + i] = double.CreateTruncating(rows[i * n + j]);
        return columns;
    }

    public static Mat MatMul(Mat a, Mat b)
    {
        Need2D(a); Need2D(b);
        int m = a.Dims[0], k = a.Dims[1], n = b.Dims[1];
        if (k != b.Dims[0])
            throw new MatException("MATLAB:innerdim", "Incorrect dimensions for matrix multiplication. Check that the number of columns in the first matrix matches the number of rows in the second matrix. To operate on each element of the matrix individually, use TIMES (.*) for elementwise multiplication.");
        bool single = IsSingle(a, b);
        var rc = single ? MClass.Single : MClass.Double;
        if (a.Im != null || b.Im != null)
            return single ? ComplexProduct<float>(a, b, m, k, n, rc) : ComplexProduct<double>(a, b, m, k, n, rc);
        var c = new double[m * n];
        // (a·b) by columns is (bᵀ·aᵀ) by rows, so the storage goes to the row-major kernel as it is
        if (single)
        {
            var product = new float[m * n];
            Products.MatMul<float>(Numeric.Narrow(b.Re), Numeric.Narrow(a.Re), product, n, k, m);
            for (int i = 0; i < c.Length; i++) c[i] = product[i];
        }
        else Products.MatMul<double>(b.Re, a.Re, c, n, k, m);
        return new Mat(rc, new[] { m, n }, c);
    }

    static Mat ComplexProduct<T>(Mat a, Mat b, int m, int k, int n, MClass rc) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        static Complex<T>[] Values(Mat x)
        {
            var z = new Complex<T>[x.Re.Length];
            for (int i = 0; i < z.Length; i++) z[i] = new(T.CreateTruncating(x.Re[i]), x.Im is null ? T.Zero : T.CreateTruncating(x.Im[i]));
            return z;
        }
        var c = new Complex<T>[m * n];
        Products.MatMul<Complex<T>>(Values(b), Values(a), c, n, k, m);
        var re = new double[m * n]; var im = new double[m * n];
        for (int i = 0; i < c.Length; i++) { re[i] = double.CreateTruncating(c[i].Real); im[i] = double.CreateTruncating(c[i].Imaginary); }
        return Ops.Normalize(new Mat(rc, new[] { m, n }, re, im));
    }

    // ---- LU with partial pivoting (MathemaSharp.LinearAlgebra) ----
    public sealed class LuResult
    {
        /// <summary>L below the diagonal (unit, implicit) and U on and above it, by columns.</summary>
        public double[] LU = Array.Empty<double>();
        /// <summary>Row <c>i</c> of the factorisation is row <c>Piv[i]</c> of the matrix.</summary>
        public int[] Piv = Array.Empty<int>();
        public int N;
        public int Sign = 1;
        /// <summary>A pivot is zero to working precision.</summary>
        public bool Singular;
    }

    public static LuResult Lu(double[] a, int n) => Factor<double>(a, n).Result;

    static (LuResult Result, T[] Rows, int[] Swaps) Factor<T>(double[] a, int n) where T : IFloatingPointIeee754<T>
    {
        var rows = Rows<T>(a, n, n);
        T scale = T.Zero;
        foreach (var x in rows) scale = T.Max(scale, T.Abs(x));
        var swaps = new int[n];
        DenseLinearAlgebra.Lu(rows, n, swaps);
        var result = new LuResult { N = n, LU = Columns(rows, n, n), Piv = Enumerable.Range(0, n).ToArray() };
        T tolerance = scale * T.CreateTruncating(n) * (T.BitIncrement(T.One) - T.One);
        for (int k = 0; k < n; k++)
        {
            if (swaps[k] != k)
            {
                (result.Piv[k], result.Piv[swaps[k]]) = (result.Piv[swaps[k]], result.Piv[k]);
                result.Sign = -result.Sign;
            }
            if (T.Abs(rows[k * n + k]) <= tolerance) result.Singular = true;
        }
        return (result, rows, swaps);
    }

    public static Mat LDivide(Mat a, Mat b)
    {
        Need2D(a); Need2D(b);
        int m = a.Dims[0], n = a.Dims[1];
        if (b.Dims[0] != m)
            throw new MatException("MATLAB:dimagree", "Matrix dimensions must agree.");
        int nrhs = b.Dims[1];
        bool single = IsSingle(a, b);
        if (a.Im != null || b.Im != null) return single ? ComplexDivide<float>(a, b, m, n, nrhs) : ComplexDivide<double>(a, b, m, n, nrhs);
        var x = single ? Divide<float>(a.Re, m, n, b.Re, nrhs) : Divide<double>(a.Re, m, n, b.Re, nrhs);
        return new Mat(single ? MClass.Single : MClass.Double, new[] { n, nrhs }, x);
    }

    /// <summary>Square systems by LU, the others by Householder QR (least squares, or least norm when underdetermined).</summary>
    static double[] Divide<T>(double[] a, int m, int n, double[] b, int nrhs) where T : IFloatingPointIeee754<T>
    {
        var right = Rows<T>(b, m, nrhs);
        if (m != n) return Columns(HouseholderQr.Solve<T>(Rows<T>(a, m, n), m, n, right, nrhs), n, nrhs);
        var (result, lu, swaps) = Factor<T>(a, n);
        if (result.Singular) Ops.EmitWarning("Matrix is singular to working precision.");
        DenseLinearAlgebra.LuSolve(lu, n, swaps, right, nrhs);
        return Columns(right, n, nrhs);
    }

    public static Mat RDivide(Mat a, Mat b)
    {
        // a / b = (b' \ a')'
        var r = LDivide((Mat)Ops.Transpose(b, false), (Mat)Ops.Transpose(a, false));
        return (Mat)Ops.Transpose(r, false);
    }

    public static Mat Inv(Mat a)
    {
        Need2D(a);
        if (a.Dims[0] != a.Dims[1]) throw new MatException("MATLAB:square", "Argument must be a square matrix.");
        int n = a.Dims[0];
        bool single = a.Class == MClass.Single;
        if (a.Im != null) return single ? ComplexInverse<float>(a, n) : ComplexInverse<double>(a, n);
        var rc = single ? MClass.Single : MClass.Double;
        return new Mat(rc, new[] { n, n }, single ? Inverse<float>(a.Re, n) : Inverse<double>(a.Re, n));
    }

    static double[] Inverse<T>(double[] a, int n) where T : IFloatingPointIeee754<T>
    {
        var (result, lu, swaps) = Factor<T>(a, n);
        if (result.Singular) Ops.EmitWarning("Matrix is singular to working precision.");
        if (result.Singular && Enumerable.Range(0, n).Any(i => lu[i * n + i] == T.Zero))
        {
            var infinite = new double[n * n];
            Array.Fill(infinite, double.PositiveInfinity);
            return infinite;
        }
        var identity = new T[n * n];
        for (int i = 0; i < n; i++) identity[i * n + i] = T.One;
        DenseLinearAlgebra.LuSolve(lu, n, swaps, identity, n);
        return Columns(identity, n, n);
    }

    public static Mat Det(Mat a)
    {
        Need2D(a);
        if (a.Dims[0] != a.Dims[1]) throw new MatException("MATLAB:square", "Matrix must be square.");
        int n = a.Dims[0];
        if (a.Im != null) return a.Class == MClass.Single ? ComplexDet<float>(a, n) : ComplexDet<double>(a, n);
        if (n == 0) return Mat.Scalar(1);
        var f = Lu(a.Re, n);
        double d = f.Sign;
        for (int i = 0; i < n; i++) d *= f.LU[i * n + i];
        return Mat.Scalar(d);
    }

    // ---- complex matrices (MathemaSharp.LinearAlgebra.ComplexLinearAlgebra) ----

    /// <summary>A matrix by rows, for the shared factorisations; <paramref name="adjoint"/> gives its conjugate transpose instead.</summary>
    internal static Complex<T>[] ComplexRows<T>(Mat a, bool adjoint = false) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        int m = a.Dims[0], n = a.Dims[1];
        var rows = new Complex<T>[m * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < m; i++)
            {
                T re = T.CreateTruncating(a.Re[j * m + i]), im = a.Im is null ? T.Zero : T.CreateTruncating(a.Im[j * m + i]);
                if (adjoint) rows[j * m + i] = new(re, -im); else rows[i * n + j] = new(re, im);
            }
        return rows;
    }

    internal static Mat FromComplexRows<T>(Complex<T>[] rows, int m, int n) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        double[] re = new double[m * n], im = new double[m * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < m; i++)
            {
                re[j * m + i] = double.CreateTruncating(rows[i * n + j].Real);
                im[j * m + i] = double.CreateTruncating(rows[i * n + j].Imaginary);
            }
        return Ops.Normalize(new Mat(typeof(T) == typeof(float) ? MClass.Single : MClass.Double, new[] { m, n }, re, im));
    }

    static Mat ComplexDivide<T>(Mat a, Mat b, int m, int n, int nrhs) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        var right = ComplexRows<T>(b);
        var left = ComplexRows<T>(a);
        if (m != n) return FromComplexRows(ComplexLinearAlgebra.LeastSquares<T>(left, m, n, right, nrhs), n, nrhs);
        var pivots = new int[n];
        if (ComplexLinearAlgebra.Lu<T>(left, n, pivots)) Ops.EmitWarning("Matrix is singular to working precision.");
        ComplexLinearAlgebra.LuSolve<T>(left, n, pivots, right, nrhs);
        return FromComplexRows(right, n, nrhs);
    }

    static Mat ComplexInverse<T>(Mat a, int n) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        var lu = ComplexRows<T>(a);
        var pivots = new int[n];
        if (ComplexLinearAlgebra.Lu<T>(lu, n, pivots))
        {
            Ops.EmitWarning("Matrix is singular to working precision.");
            if (Enumerable.Range(0, n).Any(i => lu[i * n + i] == Complex<T>.Zero))
            {
                var infinite = new double[n * n];
                Array.Fill(infinite, double.PositiveInfinity);
                return new Mat(typeof(T) == typeof(float) ? MClass.Single : MClass.Double, new[] { n, n }, infinite);
            }
        }
        var identity = new Complex<T>[n * n];
        for (int i = 0; i < n; i++) identity[i * n + i] = Complex<T>.One;
        ComplexLinearAlgebra.LuSolve<T>(lu, n, pivots, identity, n);
        return FromComplexRows(identity, n, n);
    }

    static Mat ComplexDet<T>(Mat a, int n) where T : IFloatingPointIeee754<T>, IMinMaxValue<T> =>
        FromComplexRows(new[] { ComplexLinearAlgebra.Determinant<T>(ComplexRows<T>(a), n) }, 1, 1);

    /// <summary>The packed LU of a complex square matrix, and the row of the matrix that each row of the factorisation is.</summary>
    public static (Mat LU, int[] Permutation) ComplexLu(Mat a)
    {
        return a.Class == MClass.Single ? Factor<float>() : Factor<double>();
        (Mat, int[]) Factor<T>() where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            int n = a.Dims[0];
            var lu = ComplexRows<T>(a);
            var pivots = new int[n];
            ComplexLinearAlgebra.Lu<T>(lu, n, pivots);
            var permutation = Enumerable.Range(0, n).ToArray();
            for (int k = 0; k < n; k++) (permutation[k], permutation[pivots[k]]) = (permutation[pivots[k]], permutation[k]);
            return (FromComplexRows(lu, n, n), permutation);
        }
    }

    /// <summary>Q (null without <paramref name="withQ"/>) and R of a complex matrix; <paramref name="economy"/> as in <see cref="Qr"/>.</summary>
    public static (Mat? Q, Mat R) ComplexQr(Mat a, bool economy, bool withQ)
    {
        return a.Class == MClass.Single ? Factor<float>() : Factor<double>();
        (Mat?, Mat) Factor<T>() where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            int m = a.Dims[0], n = a.Dims[1], k = economy ? Math.Min(m, n) : m;
            var qr = ComplexRows<T>(a);
            var tau = new Complex<T>[Math.Min(m, n)];
            ComplexLinearAlgebra.QrFactor<T>(qr, m, n, tau);
            var r = new Complex<T>[k * n];
            for (int i = 0; i < Math.Min(k, n); i++)
                for (int j = i; j < n; j++) r[i * n + j] = qr[i * n + j];
            if (!withQ) return (null, FromComplexRows(r, k, n));
            var q = new Complex<T>[m * k];
            for (int i = 0; i < k; i++) q[i * k + i] = Complex<T>.One;
            ComplexLinearAlgebra.ApplyQ<T>(qr, m, n, tau, q, k, conjugateTranspose: false);
            return (FromComplexRows(q, m, k), FromComplexRows(r, k, n));
        }
    }

    /// <summary>Q and R of a by columns; <paramref name="economy"/> keeps min(m, n) columns of Q and rows of R.</summary>
    public static (double[]? Q, double[] R, int QColumns, int RRows) Qr(double[] a, int m, int n, bool economy, bool withQ)
    {
        var qr = Rows<double>(a, m, n);
        var tau = new double[Math.Min(m, n)];
        HouseholderQr.Factor<double>(qr, m, n, tau);
        int k = economy ? Math.Min(m, n) : m;
        var r = new double[k * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i <= Math.Min(j, k - 1); i++) r[j * k + i] = qr[i * n + j];
        if (!withQ) return (null, r, k, k);
        var q = new double[m * k];
        for (int i = 0; i < k; i++) q[i * k + i] = 1;
        HouseholderQr.ApplyQ<double>(qr, m, n, tau, q, k, transpose: false);
        return (Columns(q, m, k), r, k, k);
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
            return Builtins.LinAlgFns.Expm(Ops.Scale(b, ls));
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
