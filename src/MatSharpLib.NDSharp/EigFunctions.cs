using System.Numerics;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using NDSharp;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.NDSharpBridge;

/// <summary>
/// General eigenvalue problem for the interpreter: <c>eig</c> (non-symmetric and complex matrices, via <c>np.Eig</c>),
/// <c>roots</c> and <c>poly</c>. Real symmetric matrices keep going through the interpreter's own Jacobi solver, which returns
/// them in ascending order as MATLAB does.
/// </summary>
static class EigFunctions
{
    public static void Register(Interp it)
    {
        var r = new Reg(it);
        var symmetric = it.Builtins["eig"];                      // the core Jacobi implementation, kept for symmetric input

        r.N("eig", (i, a, nout) =>
        {
            if (a.Length != 1) throw new MatException("MATLAB:eig:generalized", "eig: generalized problems (eig(A,B)) and option arguments are not supported yet.");
            var m = M(a[0], "eig");
            if (m.Dims.Length != 2 || m.Dims[0] != m.Dims[1]) throw new MatException("MATLAB:eig:square", "Argument must be a square matrix.");
            if (m.Im == null && (m.Dims[0] <= 1 || IsSymmetric(m))) return symmetric(i, a, nout);
            return General(m, nout);
        });

        // roots: eigenvalues of the companion matrix, after stripping leading and trailing zero coefficients
        r.F("roots", a =>
        {
            var p = M(a[0], "roots");
            if (!(p.Dims.Length == 2 && (p.Dims[0] == 1 || p.Dims[1] == 1)) && p.Numel > 0)
                throw new MatException("MATLAB:roots:NonVectorInput", "Input must be a vector.");
            if (p.Re.Any(x => !double.IsFinite(x))) throw new MatException("MATLAB:roots:NonFiniteInput", "Input to ROOTS must not contain NaN or Inf.");
            var c = p.Re.Zip(p.Im ?? new double[p.Numel], (re, im) => new Complex(re, im)).ToList();
            int lead = c.FindIndex(z => z != Complex.Zero);
            if (lead < 0) return Mat.Empty();
            c = c.Skip(lead).ToList();
            int trailing = 0;
            while (c.Count > 0 && c[^1] == Complex.Zero) { c.RemoveAt(c.Count - 1); trailing++; }
            int n = c.Count - 1;                                  // degree after stripping
            var roots = new List<Complex>();
            if (n >= 1)
            {
                var comp = new Complex[n * n];
                for (int j = 0; j < n; j++) comp[j] = -c[j + 1] / c[0];
                for (int i = 1; i < n; i++) comp[i * n + i - 1] = Complex.One;
                var nd = new NDArray(DType.Complex128, comp, new[] { n, n });
                // a real companion matrix is solved as real so that real roots come back exactly real
                if (comp.All(z => z.Imaginary == 0))
                    nd = new NDArray(DType.Float64, comp.Select(z => z.Real).ToArray(), new[] { n, n });
                roots.AddRange(np.Eigvals(nd).AsType(DType.Complex128).ToArray<Complex>());
            }
            roots.AddRange(Enumerable.Repeat(Complex.Zero, trailing));
            // decreasing modulus (what the QR deflation on a companion matrix typically yields, and the order of MATLAB's
            // documented examples); ties: positive imaginary part first, then larger real part
            roots = roots.OrderByDescending(z => Math.Round(Complex.Abs(z), 10)).ThenByDescending(z => Math.Round(z.Imaginary, 10)).ThenByDescending(z => z.Real).ToList();
            return ColumnOf(roots);
        });

        // poly: polynomial with the given roots (vector) or the characteristic polynomial of a square matrix
        r.F("poly", a =>
        {
            var m = M(a[0], "poly");
            Complex[] roots;
            bool isMatrix = m.Dims.Length == 2 && m.Dims[0] == m.Dims[1] && m.Dims[0] > 1;
            if (isMatrix)
            {
                var w = General(m, 1)[0];
                roots = ToComplex((Mat)w);
            }
            else if (m.Numel == 0) return Num(1);
            else roots = ToComplex(m);
            var c = new List<Complex> { Complex.One };
            foreach (var z in roots)
            {
                var next = new List<Complex>(c.Count + 1);
                for (int i = 0; i <= c.Count; i++)
                    next.Add((i < c.Count ? c[i] : Complex.Zero) - (i > 0 ? z * c[i - 1] : Complex.Zero));
                c = next;
            }
            // real roots, or roots in conjugate pairs, give real coefficients (up to rounding)
            bool real = m.Im == null && (isMatrix || roots.All(z => z.Imaginary == 0) || ConjugateClosed(roots));
            if (real) return Mat.Row(c.Select(z => z.Real).ToArray());
            return Ops.Normalize(new Mat(MClass.Double, new[] { 1, c.Count }, c.Select(z => z.Real).ToArray(), c.Select(z => z.Imaginary).ToArray()));
        });
    }

    static bool IsSymmetric(Mat m)
    {
        int n = m.Dims[0];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < i; j++)
                if (m.Re[j * n + i] != m.Re[i * n + j]) return false;
        return true;
    }

    static bool ConjugateClosed(Complex[] roots)
    {
        var free = roots.ToList();
        while (free.Count > 0)
        {
            var z = free[0]; free.RemoveAt(0);
            if (z.Imaginary == 0) continue;
            int k = free.FindIndex(w => Complex.Abs(w - Complex.Conjugate(z)) <= 1e-9 * (1 + Complex.Abs(z)));
            if (k < 0) return false;
            free.RemoveAt(k);
        }
        return true;
    }

    static bool IsHermitian(Mat m)
    {
        int n = m.Dims[0];
        for (int i = 0; i < n; i++)
            for (int j = 0; j <= i; j++)
            {
                double scale = 1e-12 * (1 + Math.Abs(m.Re[j * n + i]) + Math.Abs(m.Im?[j * n + i] ?? 0));
                if (Math.Abs(m.Re[j * n + i] - m.Re[i * n + j]) > scale || Math.Abs((m.Im?[j * n + i] ?? 0) + (m.Im?[i * n + j] ?? 0)) > scale) return false;
            }
        return true;
    }

    static Complex[] ToComplex(Mat m) => Enumerable.Range(0, m.Numel).Select(i => new Complex(m.Re[i], m.Im?[i] ?? 0)).ToArray();

    static Mat ColumnOf(IReadOnlyList<Complex> z)
    {
        var re = z.Select(x => x.Real).ToArray();
        var im = z.Select(x => x.Imaginary).ToArray();
        return Ops.Normalize(new Mat(MClass.Double, new[] { z.Count, 1 }, re, im));
    }

    static MValue[] General(Mat m, int nout)
    {
        int n = m.Dims[0];
        NDArray nd = Bridge.ToNd(m);
        NDArray w, v = null!;
        try
        {
            if (nout > 1) (w, v) = np.Eig(nd); else w = np.Eigvals(nd);
        }
        catch (NDException ex) { throw new MatException("MATLAB:eig:nonFinite", "eig: " + (ex.Message.Contains("infs or NaNs") ? "input matrix must not contain NaN or Inf." : ex.Message)); }

        var W = w.AsType(DType.Complex128).ToArray<Complex>();
        // MATLAB's order is LAPACK-defined; this one is deterministic: ascending real part, conjugate pairs with +imag first
        var order = Enumerable.Range(0, n).OrderBy(i => Math.Round(W[i].Real, 12)).ThenByDescending(i => W[i].Imaginary).ToArray();
        var sorted = order.Select(i => W[i]).ToArray();
        // A Hermitian matrix has real eigenvalues: what the general method leaves as imaginary part is rounding.
        if (IsHermitian(m)) sorted = sorted.Select(z => new Complex(z.Real, 0)).ToArray();
        if (nout <= 1) return One(ColumnOf(sorted));

        var V = Bridge.FromNd(v);                                // n x n, column-major, columns = eigenvectors
        var vre = new double[n * n];
        double[]? vim = V.Im != null ? new double[n * n] : null;
        for (int k = 0; k < n; k++)
            for (int i = 0; i < n; i++)
            {
                vre[k * n + i] = V.Re[order[k] * n + i];
                if (vim != null) vim[k * n + i] = V.Im![order[k] * n + i];
            }
        bool allReal = sorted.All(z => z.Imaginary == 0);
        // Real eigenvalues do not make the eigenvectors real: a Hermitian matrix has complex ones.
        var vm = new Mat(MClass.Double, new[] { n, n }, vre, vim is null || vim.All(x => x == 0) ? null : vim);
        var dre = new double[n * n]; var dim = new double[n * n];
        for (int k = 0; k < n; k++) { dre[k * n + k] = sorted[k].Real; dim[k * n + k] = sorted[k].Imaginary; }
        var dm = new Mat(MClass.Double, new[] { n, n }, dre, allReal ? null : dim);
        return new MValue[] { Ops.Normalize(vm), Ops.Normalize(dm) };
    }
}


