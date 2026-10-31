using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Matrix functions: det, inv, norm, rank, eig (symmetric), svd, lu, qr, chol…</summary>
public static class LinAlgFns
{
    static Mat Sq(MValue v, string fn)
    {
        var m = M(v, fn);
        if (m.Dims.Length != 2 || m.Dims[0] != m.Dims[1]) throw new MatException("MATLAB:square", "Matrix must be square.");
        return m;
    }

    public static void Register(Reg r)
    {
        r.F("det", a => Num(LinAlg.Det(Sq(a[0], "det"))));
        r.F("inv", a => LinAlg.Inv(Sq(a[0], "inv")));
        r.F("trace", a =>
        {
            var m = Sq(a[0], "trace");
            double s = 0; int n = m.Dims[0];
            for (int i = 0; i < n; i++) s += m.Re[i * n + i];
            return Num(s);
        });
        r.F("issymmetric", a =>
        {
            var m = M(a[0]);
            if (m.Dims.Length != 2 || m.Dims[0] != m.Dims[1]) return Bool(false);
            int n = m.Dims[0];
            for (int i = 0; i < n; i++) for (int j = 0; j < i; j++) if (m.Re[j * n + i] != m.Re[i * n + j]) return Bool(false);
            return Bool(true);
        });
        r.F("norm", a => Norm(M(a[0], "norm"), a.Length > 1 ? a[1] : null));
        r.F("rank", a =>
        {
            var m = M(a[0], "rank");
            var s = Svd(m, false).S;
            double tol = a.Length > 1 ? D(a[1]) : Math.Max(m.Dims[0], m.Dims[1]) * (s.Length > 0 ? s.Max() : 0) * 2.220446049250313e-16;
            return Num(s.Count(x => x > tol));
        });
        r.F("cond", a =>
        {
            var s = Svd(M(a[0], "cond"), false).S;
            return Num(s.Length == 0 ? 0 : s.Max() / s.Min());
        });
        r.N("svd", (it, a, nout) =>
        {
            var m = M(a[0], "svd");
            var (u, s, v) = Svd(m, nout > 1);
            if (nout <= 1) return One(Mat.Col(s));
            int k = s.Length;
            var S = new double[k * k];
            for (int i = 0; i < k; i++) S[i * k + i] = s[i];
            return new MValue[] { u!, new Mat(new[] { k, k }, S), v! };
        });
        r.F("pinv", a =>
        {
            var m = M(a[0], "pinv");
            var (u, s, v) = Svd(m, true);
            int k = s.Length;
            double tol = Math.Max(m.Dims[0], m.Dims[1]) * (k > 0 ? s.Max() : 0) * 2.220446049250313e-16;
            // V * diag(1/s) * U'
            var vs = new Mat(v!.Dims, (double[])v.Re.Clone());
            int n = m.Dims[1];
            for (int j = 0; j < k; j++) for (int i = 0; i < n; i++) vs.Re[j * n + i] *= s[j] > tol ? 1 / s[j] : 0;
            return LinAlg.MatMul(vs, (Mat)Ops.Transpose(u!, false));
        });
        r.N("eig", (it, a, nout) =>
        {
            var m = Sq(a[0], "eig");
            int n = m.Dims[0];
            bool sym = true;
            for (int i = 0; i < n && sym; i++) for (int j = 0; j < i; j++) if (Math.Abs(m.Re[j * n + i] - m.Re[i * n + j]) > 1e-12 * (1 + Math.Abs(m.Re[j * n + i]))) { sym = false; break; }
            if (!sym) throw new MatException("MATLAB:eig:nonsymmetric", "eig: only symmetric matrices are supported for now.");
            var (w, vec) = EigSym(m.Re, n);
            if (nout <= 1) return One(Mat.Col(w));
            var D = new double[n * n];
            for (int i = 0; i < n; i++) D[i * n + i] = w[i];
            return new MValue[] { new Mat(new[] { n, n }, vec), new Mat(new[] { n, n }, D) };
        });
        r.N("lu", (it, a, nout) =>
        {
            var m = Sq(a[0], "lu");
            int n = m.Dims[0];
            var f = LinAlg.Lu(m.Re, n);
            var L = new double[n * n]; var U = new double[n * n]; var P = new double[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    double v = f.LU[j * n + i];
                    if (i > j) L[j * n + i] = v; else U[j * n + i] = v;
                    if (i == j) L[j * n + i] = 1;
                }
            for (int i = 0; i < n; i++) P[f.Piv[i] * n + i] = 1;
            var Lm = new Mat(new[] { n, n }, L); var Um = new Mat(new[] { n, n }, U); var Pm = new Mat(new[] { n, n }, P);
            if (nout <= 1) return new MValue[] { new Mat(new[] { n, n }, (double[])f.LU.Clone()) };
            if (nout <= 2) return new MValue[] { LinAlg.MatMul((Mat)Ops.Transpose(Pm, false), Lm), Um };
            return new MValue[] { Lm, Um, Pm };
        });
        r.N("qr", (it, a, nout) =>
        {
            var m = M(a[0], "qr");
            int rows = m.Dims[0], cols = m.Dims[1];
            var (qr, tau) = LinAlg.HouseholderQr(m.Re, rows, cols);
            var R = new double[rows * cols];
            for (int j = 0; j < cols; j++) for (int i = 0; i <= Math.Min(j, rows - 1); i++) R[j * rows + i] = qr[j * rows + i];
            if (nout <= 1) return One(new Mat(new[] { rows, cols }, R));
            // Q = H0 H1 ... applied to the identity
            var Q = new double[rows * rows];
            for (int c = 0; c < rows; c++)
            {
                var y = new double[rows]; y[c] = 1;
                for (int k = Math.Min(rows, cols) - 1; k >= 0; k--)
                {
                    if (tau[k] == 0) continue;
                    double s = y[k];
                    for (int i = k + 1; i < rows; i++) s += qr[k * rows + i] * y[i];
                    s *= tau[k];
                    y[k] -= s;
                    for (int i = k + 1; i < rows; i++) y[i] -= s * qr[k * rows + i];
                }
                Array.Copy(y, 0, Q, c * rows, rows);
            }
            return new MValue[] { new Mat(new[] { rows, rows }, Q), new Mat(new[] { rows, cols }, R) };
        });
        r.N("chol", (it, a, nout) =>
        {
            var m = Sq(a[0], "chol");
            int n = m.Dims[0];
            var R = new double[n * n];
            for (int j = 0; j < n; j++)
            {
                double s = m.Re[j * n + j];
                for (int k = 0; k < j; k++) s -= R[j * n + k] * R[j * n + k];
                if (s <= 0)
                {
                    if (nout > 1) return new MValue[] { Mat.Empty(), Num(j + 1) };
                    throw new MatException("MATLAB:posdef", "Matrix must be positive definite.");
                }
                R[j * n + j] = Math.Sqrt(s);
                for (int i = j + 1; i < n; i++)
                {
                    double t = m.Re[i * n + j];
                    for (int k = 0; k < j; k++) t -= R[j * n + k] * R[i * n + k];
                    R[i * n + j] = t / R[j * n + j];
                }
            }
            return nout > 1 ? new MValue[] { new Mat(new[] { n, n }, R), Num(0) } : One(new Mat(new[] { n, n }, R));
        });
        r.F("expm", a => Expm(Sq(a[0], "expm")));
    }

    /// <summary>Matrix exponential by scaling and squaring with a Taylor series.</summary>
    internal static Mat Expm(Mat m)
    {
        int n = m.Dims[0];
        double nrm = Math.Max(1e-300, m.Re.Max(Math.Abs));
        int sq = Math.Max(0, (int)Math.Ceiling(Math.Log2(nrm * n)) + 1);
        var A0 = new Mat(m.Dims, m.Re.Select(x => x / Math.Pow(2, sq)).ToArray());
        Mat term = LinAlg.Identity(n), sum = LinAlg.Identity(n);
        for (int k = 1; k < 30; k++)
        {
            term = LinAlg.MatMul(term, A0);
            term = new Mat(term.Dims, term.Re.Select(x => x / k).ToArray());
            sum = new Mat(sum.Dims, sum.Re.Zip(term.Re, (p, q) => p + q).ToArray());
        }
        for (int i = 0; i < sq; i++) sum = LinAlg.MatMul(sum, sum);
        return sum;
    }

    static MValue Norm(Mat m, MValue? p)
    {
        bool vec = m.Dims.Length == 2 && (m.Dims[0] == 1 || m.Dims[1] == 1);
        string? ps = p != null && IsStr(p) ? S(p) : null;
        double pn = p != null && ps == null ? D(p) : 2;
        if (ps == "inf" || ps == "Inf") pn = double.PositiveInfinity;
        var abs = m.Im == null ? m.Re.Select(Math.Abs).ToArray() : m.Re.Select((x, i) => Math.Sqrt(x * x + m.Im[i] * m.Im[i])).ToArray();
        if (ps == "fro" || (vec && p == null)) return Num(Math.Sqrt(abs.Sum(x => x * x)));
        if (vec)
        {
            if (double.IsPositiveInfinity(pn)) return Num(abs.Length == 0 ? 0 : abs.Max());
            if (pn == 1) return Num(abs.Sum());
            if (pn == 2) return Num(Math.Sqrt(abs.Sum(x => x * x)));
            if (double.IsNegativeInfinity(pn)) return Num(abs.Min());
            return Num(Math.Pow(abs.Sum(x => Math.Pow(x, pn)), 1 / pn));
        }
        int rows = m.Dims[0], cols = m.Dims[1];
        if (pn == 1) return Num(Enumerable.Range(0, cols).Select(j => Enumerable.Range(0, rows).Sum(i => abs[j * rows + i])).DefaultIfEmpty(0).Max());
        if (double.IsPositiveInfinity(pn)) return Num(Enumerable.Range(0, rows).Select(i => Enumerable.Range(0, cols).Sum(j => abs[j * rows + i])).DefaultIfEmpty(0).Max());
        if (pn == 2) { var s = Svd(m, false).S; return Num(s.Length == 0 ? 0 : s.Max()); }
        throw new MatException("MATLAB:norm:unknownNorm", "Unknown norm type.");
    }

    // one-sided Jacobi (Hestenes) SVD; returns singular values in descending order
    public static (Mat? U, double[] S, Mat? V) Svd(Mat a, bool vectors)
    {
        int m = a.Dims[0], n = a.Dims[1];
        if (m < n)
        {
            var (ut, st, vt) = Svd((Mat)Ops.Transpose(a, false), vectors);
            return (vt, st, ut);
        }
        var U = (double[])a.Re.Clone();
        var V = new double[n * n];
        for (int i = 0; i < n; i++) V[i * n + i] = 1;
        for (int sweep = 0; sweep < 60; sweep++)
        {
            bool rotated = false;
            for (int p = 0; p < n - 1; p++)
                for (int q = p + 1; q < n; q++)
                {
                    double alpha = 0, beta = 0, gamma = 0;
                    for (int i = 0; i < m; i++)
                    {
                        double up = U[p * m + i], uq = U[q * m + i];
                        alpha += up * up; beta += uq * uq; gamma += up * uq;
                    }
                    if (Math.Abs(gamma) <= 1e-15 * Math.Sqrt(alpha * beta) || gamma == 0) continue;
                    rotated = true;
                    double zeta = (beta - alpha) / (2 * gamma);
                    double t = Math.Sign(zeta == 0 ? 1 : zeta) / (Math.Abs(zeta) + Math.Sqrt(1 + zeta * zeta));
                    double c = 1 / Math.Sqrt(1 + t * t), s = c * t;
                    for (int i = 0; i < m; i++)
                    {
                        double up = U[p * m + i], uq = U[q * m + i];
                        U[p * m + i] = c * up - s * uq; U[q * m + i] = s * up + c * uq;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        double vp = V[p * n + i], vq = V[q * n + i];
                        V[p * n + i] = c * vp - s * vq; V[q * n + i] = s * vp + c * vq;
                    }
                }
            if (!rotated) break;
        }
        var sv = new double[n];
        for (int j = 0; j < n; j++)
        {
            double s = 0;
            for (int i = 0; i < m; i++) s += U[j * m + i] * U[j * m + i];
            sv[j] = Math.Sqrt(s);
        }
        var order = Enumerable.Range(0, n).OrderByDescending(j => sv[j]).ToArray();
        var sorted = order.Select(j => sv[j]).ToArray();
        if (!vectors) return (null, sorted, null);
        var Uo = new double[m * n]; var Vo = new double[n * n];
        for (int k = 0; k < n; k++)
        {
            int j = order[k];
            for (int i = 0; i < m; i++) Uo[k * m + i] = sv[j] > 0 ? U[j * m + i] / sv[j] : 0;
            for (int i = 0; i < n; i++) Vo[k * n + i] = V[j * n + i];
        }
        return (new Mat(new[] { m, n }, Uo), sorted, new Mat(new[] { n, n }, Vo));
    }

    // cyclic Jacobi for symmetric matrices; eigenvalues ascending, eigenvectors as columns
    public static (double[] w, double[] v) EigSym(double[] a0, int n)
    {
        var a = (double[])a0.Clone();
        var v = new double[n * n];
        for (int i = 0; i < n; i++) v[i * n + i] = 1;
        for (int sweep = 0; sweep < 100; sweep++)
        {
            double off = 0;
            for (int i = 0; i < n; i++) for (int j = 0; j < i; j++) off += a[j * n + i] * a[j * n + i];
            if (off < 1e-30) break;
            for (int p = 0; p < n - 1; p++)
                for (int q = p + 1; q < n; q++)
                {
                    double apq = a[q * n + p];
                    if (Math.Abs(apq) < 1e-300) continue;
                    double theta = (a[q * n + q] - a[p * n + p]) / (2 * apq);
                    double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < n; k++)
                    {
                        double akp = a[p * n + k], akq = a[q * n + k];
                        a[p * n + k] = c * akp - s * akq; a[q * n + k] = s * akp + c * akq;
                    }
                    for (int k = 0; k < n; k++)
                    {
                        double apk = a[k * n + p], aqk = a[k * n + q];
                        a[k * n + p] = c * apk - s * aqk; a[k * n + q] = s * apk + c * aqk;
                    }
                    for (int k = 0; k < n; k++)
                    {
                        double vkp = v[p * n + k], vkq = v[q * n + k];
                        v[p * n + k] = c * vkp - s * vkq; v[q * n + k] = s * vkp + c * vkq;
                    }
                }
        }
        var order = Enumerable.Range(0, n).OrderBy(i => a[i * n + i]).ToArray();
        var w = order.Select(i => a[i * n + i]).ToArray();
        var vo = new double[n * n];
        for (int k = 0; k < n; k++)
        {
            int j = order[k];
            // sign convention: the largest component of each eigenvector is made... keep first non-zero component negative-free for stability
            for (int i = 0; i < n; i++) vo[k * n + i] = v[j * n + i];
        }
        return (w, vo);
    }
}
