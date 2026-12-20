using System.Numerics;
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
        r.F("det", a => LinAlg.Det(Sq(a[0], "det")));
        r.F("inv", a => LinAlg.Inv(Sq(a[0], "inv")));
        r.F("trace", a =>
        {
            var m = Sq(a[0], "trace");
            double s = 0, imaginary = 0; int n = m.Dims[0];
            for (int i = 0; i < n; i++) { s += m.Re[i * n + i]; if (m.Im != null) imaginary += m.Im[i * n + i]; }
            return m.Im == null ? Num(s) : Ops.Normalize(new Mat(m.Class == MClass.Single ? MClass.Single : MClass.Double, new[] { 1, 1 }, new[] { s }, new[] { imaginary }));
        });
        r.F("issymmetric", a =>
        {
            var m = M(a[0]);
            if (m.Dims.Length != 2 || m.Dims[0] != m.Dims[1]) return Bool(false);
            int n = m.Dims[0];
            for (int i = 0; i < n; i++) for (int j = 0; j < i; j++) if (m.Re[j * n + i] != m.Re[i * n + j] || (m.Im != null && m.Im[j * n + i] != m.Im[i * n + j])) return Bool(false);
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
            var vs = new Mat(MClass.Double, v!.Dims, (double[])v.Re.Clone(), (double[]?)v.Im?.Clone());
            int n = m.Dims[1];
            for (int j = 0; j < k; j++)
                for (int i = 0; i < n; i++)
                {
                    double w = s[j] > tol ? 1 / s[j] : 0;
                    vs.Re[j * n + i] *= w;
                    if (vs.Im != null) vs.Im[j * n + i] *= w;
                }
            return LinAlg.MatMul(vs, (Mat)Ops.Transpose(u!, true));
        });
        r.N("eig", (it, a, nout) =>
        {
            var m = Sq(a[0], "eig");
            if (m.Im != null) throw new MatException("MATLAB:eig:nonsymmetric", "eig: only real symmetric matrices are supported without the NDSharp package.");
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
            if (m.Im != null) return ComplexLu(m, nout);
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
            // qr(A, 0) and qr(A, "econ") give the economy form
            bool economy = a.Length > 1 && (a[1] is Mat { IsChar: true } s ? s.AsString() == "econ" : a[1].Numel == 1 && M(a[1]).Re[0] == 0);
            if (m.Im != null)
            {
                var (complexQ, complexR) = LinAlg.ComplexQr(m, economy && rows > cols, nout > 1);
                return complexQ is null ? One(complexR) : new MValue[] { complexQ, complexR };
            }
            var (q, r, qColumns, rRows) = LinAlg.Qr(m.Re, rows, cols, economy && rows > cols, nout > 1);
            var R = new Mat(new[] { rRows, cols }, r);
            return q is null ? One(R) : new MValue[] { new Mat(new[] { rows, qColumns }, q), R };
        });
        r.N("chol", (it, a, nout) =>
        {
            var m = Sq(a[0], "chol");
            int n = m.Dims[0];
            if (m.Im != null) return ComplexChol(m, nout);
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

    static MValue[] ComplexLu(Mat m, int nout)
    {
        int n = m.Dims[0];
        var (lu, permutation) = LinAlg.ComplexLu(m);
        if (nout <= 1) return One(lu);
        var dims = new[] { n, n };
        double[] packedIm = lu.Im ?? new double[n * n], lr = new double[n * n], li = new double[n * n], ur = new double[n * n], ui = new double[n * n], p = new double[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int at = j * n + i;
                if (i > j) { lr[at] = lu.Re[at]; li[at] = packedIm[at]; }
                else { ur[at] = lu.Re[at]; ui[at] = packedIm[at]; }
                if (i == j) lr[at] = 1;
            }
        for (int i = 0; i < n; i++) p[permutation[i] * n + i] = 1;
        Mat L = Ops.Normalize(new Mat(lu.Class, dims, lr, li)), U = Ops.Normalize(new Mat(lu.Class, dims, ur, ui)), P = new Mat(dims, p);
        return nout == 2 ? new MValue[] { LinAlg.MatMul((Mat)Ops.Transpose(P, false), L), U } : new MValue[] { L, U, P };
    }

    /// <summary>R with Rᴴ·R = A for a Hermitian positive definite matrix, from its upper triangle.</summary>
    static MValue[] ComplexChol(Mat m, int nout)
    {
        int n = m.Dims[0];
        var a = LinAlg.ComplexRows<double>(m);
        var r = new Complex<double>[n * n];
        for (int j = 0; j < n; j++)
        {
            double s = a[j * n + j].Real;
            for (int k = 0; k < j; k++) s -= r[k * n + j].Real * r[k * n + j].Real + r[k * n + j].Imaginary * r[k * n + j].Imaginary;
            if (!(s > 0) || a[j * n + j].Imaginary != 0)
            {
                if (nout > 1) return new MValue[] { Mat.Empty(), Num(j + 1) };
                throw new MatException("MATLAB:posdef", "Matrix must be positive definite.");
            }
            double d = Math.Sqrt(s);
            r[j * n + j] = new(d, 0);
            for (int i = j + 1; i < n; i++)
            {
                var t = a[j * n + i];
                for (int k = 0; k < j; k++) t -= new Complex<double>(r[k * n + j].Real, -r[k * n + j].Imaginary) * r[k * n + i];
                r[j * n + i] = new(t.Real / d, t.Imaginary / d);
            }
        }
        var R = LinAlg.FromComplexRows(r, n, n);
        return nout > 1 ? new MValue[] { R, Num(0) } : One(R);
    }

    /// <summary>Matrix exponential by scaling and squaring with a Taylor series.</summary>
    internal static Mat Expm(Mat m)
    {
        int n = m.Dims[0];
        if (n == 0) return m;
        double nrm = Math.Max(1e-300, Math.Max(m.Re.Max(Math.Abs), m.Im?.Max(Math.Abs) ?? 0));
        int sq = Math.Max(0, (int)Math.Ceiling(Math.Log2(nrm * n)) + 1);
        var A0 = Ops.Scale(m, 1 / Math.Pow(2, sq));
        Mat term = LinAlg.Identity(n), sum = LinAlg.Identity(n);
        for (int k = 1; k < 30; k++)
        {
            term = LinAlg.MatMul(term, A0);
            term = Ops.Scale(term, 1.0 / k);
            sum = (Mat)Ops.Binary("+", sum, term);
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
        if (a.Im != null) return ComplexSvd(a, vectors);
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

    static (Mat? U, double[] S, Mat? V) ComplexSvd(Mat a, bool vectors)
    {
        int m = a.Dims[0], n = a.Dims[1];
        bool wide = m < n;                       // aᴴ = U·S·Vᴴ gives a = V·S·Uᴴ
        int rows = Math.Max(m, n), columns = Math.Min(m, n);
        var (u, s, v) = MathemaSharp.LinearAlgebra.ComplexLinearAlgebra.ThinSvd<double>(LinAlg.ComplexRows<double>(a, adjoint: wide), rows, columns);
        if (!vectors) return (null, s, null);
        Mat left = LinAlg.FromComplexRows(u, rows, columns), right = LinAlg.FromComplexRows(v, columns, columns);
        return wide ? (right, s, left) : (left, s, right);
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
