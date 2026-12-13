using MathemaSharp.Kernels;
using System.Text.RegularExpressions;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>
/// Octave-compatible additions found through the Octave test harness (ops/OctaveSuite.cs, docs/octave-suite.md): extra output arguments
/// of existing functions, a few missing helpers, and a dense emulation of sparse matrices (a flag on <see cref="Mat"/>: values are stored
/// densely, so memory use is not sparse, but <c>issparse</c>, <c>full</c>, <c>nnz</c> and the constructors behave as in Octave).
/// </summary>
public static class OctaveFns
{
    /// <summary>Functions for which Octave's own tests expect an error when they are called with no arguments (the list holds only names).</summary>
    const string RequiresArguments = "abs acos acosh arg asin asinh atan atan2 atanh cbrt ceil cell2struct conj cos cosh det diag diff dot eig endsWith erf erfc erfinv exp expm1 fix floor gamma histc idivide imag index interp1 is_function_handle isalnum isalpha ischar iscolumn iscomplex isdigit isfinite isinf isinteger isletter islower ismatrix isnan ispunct isrow isscalar isspace issparse issquare isupper isvarname isvector log log10 log1p logspace max min norm ostrsplit plus randi real regexp regexpi rem rot90 round rows sign sin single sinh sqrt startsWith strcmp strfind strrep substr svd tan tanh";

    static void Wrap(Interp it, string name, Func<BuiltinFn, Interp, MValue[], int, MValue[]> f)
    {
        var old = it.Builtins[name];
        it.Builtins[name] = (i, a, n) => f(old, i, a, n);
    }

    static MValue Call(Interp it, string name, params MValue[] args) => it.Builtins[name](it, args, 1)[0];

    public static void Register(Reg r)
    {
        var it = r.Interp;

        // ---- extra outputs of existing functions ----
        r.N("cummax", (_, a, n) => CumExtremum(a, n, true));
        r.N("cummin", (_, a, n) => CumExtremum(a, n, false));
        r.N("mode", (_, a, n) => Mode(a, n));
        Wrap(it, "var", (old, i, a, n) => n < 2 ? old(i, a, n) : new[] { old(i, a, 1)[0], Call(i, "mean", a.Length > 2 ? new[] { a[0], a[2] } : new[] { a[0] }) });
        foreach (var op in new[] { "intersect", "union", "setdiff" })
        {
            var name = op;
            Wrap(it, name, (old, i, a, n) => n < 2 || a.Length < 2 || a[0] is MCell || a[1] is MCell || a.Length > 2 ? old(i, a, n) : SetOpIndices(name, a, n));
        }
        r.F("rcond", a => Num(RCond(it, a[0])));
        r.F("idivide", a =>
        {
            string op = a.Length > 2 && IsStr(a[2]) ? S(a[2]) : "fix";
            Func<double, double, double> f = op switch
            {
                "ceil" => (x, y) => Math.Ceiling(x / y),
                "floor" => (x, y) => Math.Floor(x / y),
                "round" => (x, y) => Math.Round(x / y, MidpointRounding.AwayFromZero),
                "fix" => (x, y) => Math.Truncate(x / y),
                _ => throw new MatException("Octave:invalid-input-arg", "idivide: unrecognized rounding type \"" + op + "\""),
            };
            return MathFns.Binary(a[0], a[1], f, "idivide");
        });
        // s = disp (x) returns the text instead of printing it
        Wrap(it, "disp", (old, i, a, n) =>
        {
            if (n < 1) return old(i, a, n);
            var sw = new StringWriter(); var saved = i.Out; i.Out = sw;
            try { old(i, a, 0); } finally { i.Out = saved; }
            return new MValue[] { Mat.Str(sw.ToString()) };
        });
        // asin of a real argument outside [-1, 1] is complex: sign(x)*pi/2 - sign(x)*i*log(|x| + sqrt(x^2 - 1)), as in MATLAB and Octave
        Wrap(it, "asin", (old, i, a, n) =>
        {
            if (a.Length != 1 || a[0] is not Mat { Im: null, IsChar: false } x || !x.Re.Any(v => Math.Abs(v) > 1)) return old(i, a, n);
            var re = new double[x.Numel]; var im = new double[x.Numel];
            for (int k = 0; k < re.Length; k++)
            {
                double v = x.Re[k];
                if (Math.Abs(v) <= 1 || double.IsNaN(v)) { re[k] = Math.Asin(v); continue; }
                re[k] = Math.Sign(v) * Math.PI / 2;
                im[k] = -Math.Sign(v) * Math.Log(Math.Abs(v) + Math.Sqrt(v * v - 1));
            }
            return new MValue[] { Ops.Normalize(new Mat(MClass.Double, x.Dims, re, im)) };
        });
        r.N("sortrows", (_, a, n) => SortRows(a, n));
        Wrap(it, "unique", (old, i, a, n) => a.Length > 1 && a.Skip(1).Any(v => v is Mat { IsChar: true } s && s.AsString() == "rows") ? UniqueRows(a, n) : old(i, a, n));
        r.F("polyder", a =>
        {
            var p = M(a[0], "polyder"); int len = p.Numel;
            if (len <= 1) return Mat.Scalar(0);
            var d = new double[len - 1];
            for (int k = 0; k < d.Length; k++) d[k] = p.Re[k] * (len - 1 - k);
            int first = 0; while (first < d.Length - 1 && d[first] == 0) first++;
            return Mat.Row(d[first..]);
        });
        r.F("polyint", a =>
        {
            var p = M(a[0], "polyint"); double c = a.Length > 1 ? D(a[1]) : 0; int len = p.Numel;
            var res = new double[len + 1];
            for (int k = 0; k < len; k++) res[k] = p.Re[k] / (len - k);
            res[len] = c;
            return Mat.Row(res);
        });
        // the original linear/nearest/previous/next interp1 stays for the plain forms; the new one handles spline, pchip/cubic, "extrap" and an extrapolation value
        Wrap(it, "interp1", (old, i, a, n) =>
        {
            bool modern = a.Skip(1).Any(v => v is Mat { IsChar: true } s && s.AsString().ToLowerInvariant() is "spline" or "pchip" or "cubic" or "extrap")
                || (a.Length > 4 && a[3] is Mat { IsChar: true } && a[4] is Mat { IsChar: false });
            bool plainVectors = a.Length >= 3 && a[0] is Mat { IsChar: false } x0 && a[1] is Mat { IsChar: false } y0 && a[2] is Mat { IsChar: false } && IsVector(x0) && IsVector(y0);
            return modern && plainVectors ? new[] { Interp1(a) } : old(i, a, n);
        });
        Wrap(it, "inv", (old, i, a, n) => n < 2 ? old(i, a, n) : new[] { old(i, a, 1)[0], Num(RCond(i, a[0])) });
        Wrap(it, "det", (old, i, a, n) => n < 2 ? old(i, a, n) : new[] { old(i, a, 1)[0], Num(RCond(i, a[0])) });
        Wrap(it, "factor", (old, i, a, n) => n < 2 ? old(i, a, n) : FactorWithCounts(old(i, a, 1)[0]));
        Wrap(it, "log2", (old, i, a, n) => n < 2 ? old(i, a, n) : Log2Parts(a[0]));
        Wrap(it, "gcd", (old, i, a, n) => n < 2 || a.Length != 2 ? old(i, a, n) : ExtendedGcd(a[0], a[1], n));

        // ---- modern reduction options: "omitnan", "all", vector dimensions ----
        foreach (var name in new[] { "sum", "prod", "mean", "median", "var", "std", "mode", "range" })
        {
            var fn = name;
            Wrap(it, fn, (old, i, a, n) => Reduction(old, i, a, n, fn));
        }

        // ---- functions that cannot be called without arguments (MATLAB: "Not enough input arguments"; Octave: "Invalid call to NAME") ----
        foreach (var name in RequiresArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var fn = name;
            if (!it.Builtins.ContainsKey(fn)) continue;
            Wrap(it, fn, (old, i, a, n) => a.Length == 0 ? throw new MatException("Octave:invalid-fun-call", "Invalid call to " + fn) : old(i, a, n));
        }

        // ---- helpers the Octave tests rely on ----
        r.FI("fail", (i, a) => Fail(i, a));
        r.F("sumsq", a =>
        {
            var m = M(a[0], "sumsq");
            var sq = new Mat(MClass.Double, m.Dims, m.Re.Select((x, k) => x * x + (m.Im == null ? 0 : m.Im[k] * m.Im[k])).ToArray());
            return Call(it, "sum", a.Length > 1 ? new MValue[] { sq, a[1] } : new MValue[] { sq });
        });
        r.F("size_equal", a =>
        {
            for (int k = 1; k < a.Length; k++) if (!Dm.Eq(a[0].Dims, a[k].Dims)) return Mat.Bool(false);
            return Mat.Bool(true);
        });
        r.F("isdiag", a =>
        {
            if (a[0] is not Mat m || m.Dims.Length != 2 || m.IsChar) return Mat.Bool(false);
            int rows = m.Dims[0], cols = m.Dims[1];
            for (int c = 0; c < cols; c++) for (int rr = 0; rr < rows; rr++) if (rr != c && (m.Re[c * rows + rr] != 0 || (m.Im != null && m.Im[c * rows + rr] != 0))) return Mat.Bool(false);
            return Mat.Bool(true);
        });
        r.F("toeplitz", a =>
        {
            var c = M(a[0], "toeplitz"); var rw = a.Length > 1 ? M(a[1], "toeplitz") : c;
            int m = c.Numel, n = rw.Numel;
            var res = new double[m * n];
            for (int col = 0; col < n; col++) for (int row = 0; row < m; row++) res[col * m + row] = row >= col ? c.Re[row - col] : rw.Re[col - row];
            if (a.Length < 2) for (int col = 0; col < n; col++) for (int row = 0; row < col; row++) res[col * m + row] = c.Re[col - row];
            return Mat.Matrix(m, n, res);
        });
        r.F("erfinv", a =>
        {
            var m = M(a[0], "erfinv");
            var res = new double[m.Numel];
            for (int k = 0; k < res.Length; k++) res[k] = ErfInv(it, m.Re[k]);
            return new Mat(m.Class == MClass.Single ? MClass.Single : MClass.Double, m.Dims, res);
        });

        // ---- sparse emulation ----
        r.N("deconv", (_, a, n) => Deconv(a, n));
        r.F("issparse", a => Mat.Bool(a.Length > 0 && a[0] is Mat { Sparse: true }));
        r.F("full", a => a[0] is Mat { Sparse: true } m ? new Mat(m.Class, m.Dims, (double[])m.Re.Clone(), (double[]?)m.Im?.Clone()) : a[0]);
        r.F("nzmax", a => Num(M(a[0]).Re.Count(x => x != 0)));
        r.F("spones", a => { var m = M(a[0]); return new Mat(MClass.Double, m.Dims, m.Re.Select(x => x != 0 ? 1.0 : 0.0).ToArray()) { Sparse = true }; });
        r.F("sparse", Sparse);
        r.F("speye", a =>
        {
            int rows, cols;
            if (a.Length == 1 && a[0].Numel == 2) { rows = (int)M(a[0]).Re[0]; cols = (int)M(a[0]).Re[1]; }
            else { rows = I(a[0]); cols = a.Length > 1 ? I(a[1]) : rows; }
            var res = new double[rows * cols];
            for (int k = 0; k < Math.Min(rows, cols); k++) res[k * rows + k] = 1;
            return new Mat(MClass.Double, new[] { rows, cols }, res) { Sparse = true };
        });
        foreach (var name in new[] { "sprand", "sprandn" })
        {
            var fn = name;
            r.F(fn, a =>
            {
                int rows, cols; double density;
                if (a.Length == 1 && a[0] is Mat { Sparse: true } s) { rows = s.Dims[0]; cols = s.Dims[1]; density = -1; }
                else { rows = I(a[0]); cols = I(a[1]); density = D(a[2]); }
                var src = Call(it, fn == "sprand" ? "rand" : "randn", Mat.Scalar(rows), Mat.Scalar(cols)) as Mat ?? Mat.Zeros(rows, cols);
                var mask = Call(it, "rand", Mat.Scalar(rows), Mat.Scalar(cols)) as Mat ?? Mat.Zeros(rows, cols);
                var res = new double[rows * cols];
                for (int k = 0; k < res.Length; k++)
                {
                    bool keep = density < 0 ? ((Mat)a[0]).Re[k] != 0 : mask.Re[k] < density;
                    res[k] = keep ? (src.Re[k] == 0 ? 0.5 : src.Re[k]) : 0;
                }
                return new Mat(MClass.Double, new[] { rows, cols }, res) { Sparse = true };
            });
        }
    }

    static bool IsVector(Mat m) => m.Dims.Length == 2 && (m.Dims[0] == 1 || m.Dims[1] == 1);

    // ---------------------------------------------------------------- sortrows, unique rows
    static MValue[] SortRows(MValue[] a, int nargout)
    {
        var m = M(a[0], "sortrows");
        if (m.Dims.Length != 2) throw new MatException("Octave:invalid-input-arg", "sortrows: only 2-D arrays are supported");
        int rows = m.Dims[0], cols = m.Dims[1];
        int[] spec = a.Length > 1 && a[1] is Mat c && !c.IsChar ? c.Re.Select(v => (int)v).ToArray() : Enumerable.Range(1, cols).ToArray();
        foreach (var s in spec) if (s == 0 || Math.Abs(s) > cols) throw new MatException("Octave:index-out-of-bounds", "sortrows: invalid column specification");
        var order = Enumerable.Range(0, rows).ToArray();
        int Cmp(int p, int q)
        {
            foreach (var s in spec)
            {
                int col = Math.Abs(s) - 1;
                double x = m.Re[col * rows + p], y = m.Re[col * rows + q];
                int c1 = double.IsNaN(x) ? (double.IsNaN(y) ? 0 : 1) : double.IsNaN(y) ? -1 : x.CompareTo(y);   // NaN sorts last
                if (c1 != 0) return s < 0 ? -c1 : c1;
            }
            return p.CompareTo(q);   // stable
        }
        Array.Sort(order, Cmp);
        var res = new double[m.Numel];
        for (int j = 0; j < cols; j++) for (int i = 0; i < rows; i++) res[j * rows + i] = m.Re[j * rows + order[i]];
        var sorted = new Mat(m.Class, m.Dims, res);
        return nargout < 2 ? new MValue[] { sorted } : new MValue[] { sorted, Mat.Col(order.Select(k => k + 1.0).ToArray()) };
    }

    static MValue[] UniqueRows(MValue[] a, int nargout)
    {
        var m = M(a[0], "unique");
        int rows = m.Dims[0], cols = m.Numel / Math.Max(rows, 1);
        var order = Enumerable.Range(0, rows).ToArray();
        int Cmp(int p, int q)
        {
            for (int j = 0; j < cols; j++) { int c1 = m.Re[j * rows + p].CompareTo(m.Re[j * rows + q]); if (c1 != 0) return c1; }
            return p.CompareTo(q);
        }
        Array.Sort(order, Cmp);
        var keep = new List<int>();   // first occurrence of each distinct row, in sorted order
        var lastIdx = new List<int>();
        for (int k = 0; k < order.Length; k++)
        {
            if (k > 0 && Cmp(order[k - 1], order[k]) is var d && Enumerable.Range(0, cols).All(j => m.Re[j * rows + order[k - 1]] == m.Re[j * rows + order[k]])) { lastIdx[^1] = order[k]; continue; }
            keep.Add(order[k]); lastIdx.Add(order[k]);
        }
        var res = new double[keep.Count * cols];
        for (int j = 0; j < cols; j++) for (int i = 0; i < keep.Count; i++) res[j * keep.Count + i] = m.Re[j * rows + keep[i]];
        var u = new Mat(m.Class, new[] { keep.Count, cols }, res);
        if (nargout < 2) return new MValue[] { u };
        var iIdx = Mat.Col(lastIdx.Select(k => k + 1.0).ToArray());
        var jIdx = new double[rows];
        for (int i = 0; i < rows; i++)
            for (int g = 0; g < keep.Count; g++)
                if (Enumerable.Range(0, cols).All(j => m.Re[j * rows + i] == m.Re[j * rows + keep[g]])) { jIdx[i] = g + 1; break; }
        return new MValue[] { u, iIdx, Mat.Col(jIdx) }[..Math.Min(3, nargout)];
    }

    // ---------------------------------------------------------------- interp1 (linear, nearest, previous, next, pchip/cubic, spline; "extrap" or a value)
    static MValue Interp1(MValue[] a)
    {
        var args = a.ToList();
        bool extrapolate = false; double extrapValue = double.NaN; string method = "linear";
        for (int k = args.Count - 1; k >= 1; k--)
        {
            if (args[k] is Mat { IsChar: true } s)
            {
                var t = s.AsString().ToLowerInvariant();
                if (t == "extrap") extrapolate = true;
                else if (t is "linear" or "nearest" or "previous" or "next" or "pchip" or "cubic" or "spline") method = t;
                else if (t == "left" || t == "right") { }
                else throw new MatException("Octave:invalid-input-arg", "interp1: invalid METHOD '" + t + "'");
                args.RemoveAt(k);
            }
        }
        // interp1 (y, xi) uses x = 1:n; a trailing numeric after xi is the extrapolation value
        MValue[] rest = args.ToArray();
        Mat x, y, xi;
        if (rest.Length == 2) { y = M(rest[0]); x = Mat.Row(Enumerable.Range(1, y.Numel).Select(v => (double)v).ToArray()); xi = M(rest[1]); }
        else
        {
            x = M(rest[0]); y = M(rest[1]); xi = M(rest[2]);
            if (rest.Length > 3) { extrapValue = D(rest[3]); extrapolate = false; }
        }
        if (x.Numel != y.Numel) throw new MatException("Octave:invalid-input-arg", "interp1: X and Y must be vectors of the same length");
        if (x.Numel < 2) throw new MatException("Octave:invalid-input-arg", "interp1: minimum of 2 points required in each dimension");
        var idx = Enumerable.Range(0, x.Numel).OrderBy(i => x.Re[i]).ToArray();
        var xs = idx.Select(i => x.Re[i]).ToArray(); var ys = idx.Select(i => y.Re[i]).ToArray();
        for (int k = 1; k < xs.Length; k++) if (xs[k] == xs[k - 1]) throw new MatException("Octave:invalid-input-arg", "interp1: discontinuities not supported for METHOD '" + method + "'");
        Func<double, double>? curve = method switch { "spline" => Spline(xs, ys), "pchip" or "cubic" => Pchip(xs, ys), _ => null };
        var res = new double[xi.Numel];
        for (int k = 0; k < res.Length; k++)
        {
            double q = xi.Re[k];
            if (double.IsNaN(q)) { res[k] = double.NaN; continue; }
            bool outside = q < xs[0] || q > xs[^1];
            if (outside && !extrapolate) { res[k] = extrapValue; continue; }
            if (curve != null) { res[k] = curve(q); continue; }
            int lo = Array.BinarySearch(xs, q);
            if (lo >= 0) { res[k] = ys[lo]; continue; }
            int ins = Math.Clamp(~lo, 1, xs.Length - 1);
            double x0 = xs[ins - 1], x1 = xs[ins], y0 = ys[ins - 1], y1 = ys[ins];
            res[k] = method switch
            {
                "nearest" => q < x0 ? y0 : q > x1 ? y1 : (q - x0 < x1 - q ? y0 : y1),
                "previous" => q >= x1 ? y1 : y0,
                "next" => q <= x0 ? y0 : y1,
                _ => y0 + (y1 - y0) * (q - x0) / (x1 - x0),
            };
        }
        return new Mat(MClass.Double, xi.Dims, res);
    }

    /// <summary>Cubic spline with the not-a-knot end conditions (MATLAB's and Octave's default spline).</summary>
    static Func<double, double> Spline(double[] x, double[] y)
    {
        int n = x.Length;
        if (n == 2) return q => y[0] + (y[1] - y[0]) * (q - x[0]) / (x[1] - x[0]);
        if (n == 3)
        {
            // not-a-knot with three points: the parabola through them
            double d1 = (y[1] - y[0]) / (x[1] - x[0]), d2 = (y[2] - y[1]) / (x[2] - x[1]);
            double c = (d2 - d1) / (x[2] - x[0]);
            return q => y[0] + d1 * (q - x[0]) + c * (q - x[0]) * (q - x[1]);
        }
        var h = new double[n - 1]; var d = new double[n - 1];
        for (int i = 0; i < n - 1; i++) { h[i] = x[i + 1] - x[i]; d[i] = (y[i + 1] - y[i]) / h[i]; }
        // unknown slopes s[i]; interior equations h[i]*s[i-1] + 2(h[i-1]+h[i]) s[i] + h[i-1]*s[i+1] = 3(h[i]*d[i-1] + h[i-1]*d[i])
        var A = new double[n, n]; var rhs = new double[n];
        for (int i = 1; i < n - 1; i++)
        {
            A[i, i - 1] = h[i]; A[i, i] = 2 * (h[i - 1] + h[i]); A[i, i + 1] = h[i - 1];
            rhs[i] = 3 * (h[i] * d[i - 1] + h[i - 1] * d[i]);
        }
        A[0, 0] = h[1]; A[0, 1] = h[0] + h[1];
        rhs[0] = ((2 * h[0] + 3 * h[1]) * h[1] * d[0] + h[0] * h[0] * d[1]) / (h[0] + h[1]);
        A[n - 1, n - 2] = h[n - 2] + h[n - 3]; A[n - 1, n - 1] = h[n - 3];
        rhs[n - 1] = (h[n - 2] * h[n - 2] * d[n - 3] + (2 * h[n - 2] + 3 * h[n - 3]) * h[n - 3] * d[n - 2]) / (h[n - 3] + h[n - 2]);
        var s = SolveDense(A, rhs);
        return q =>
        {
            int i = Array.BinarySearch(x, q); if (i < 0) i = ~i - 1; i = Math.Clamp(i, 0, n - 2);
            double t = q - x[i], hh = h[i];
            double c2 = (3 * d[i] - 2 * s[i] - s[i + 1]) / hh, c3 = (s[i] + s[i + 1] - 2 * d[i]) / (hh * hh);
            return y[i] + s[i] * t + c2 * t * t + c3 * t * t * t;
        };
    }

    /// <summary>Piecewise cubic Hermite interpolation (Fritsch-Carlson slopes), as pchip and the "cubic" method.</summary>
    static Func<double, double> Pchip(double[] x, double[] y)
    {
        int n = x.Length;
        var h = new double[n - 1]; var d = new double[n - 1];
        for (int i = 0; i < n - 1; i++) { h[i] = x[i + 1] - x[i]; d[i] = (y[i + 1] - y[i]) / h[i]; }
        var s = new double[n];
        if (n == 2) { s[0] = s[1] = d[0]; }
        else
        {
            for (int i = 1; i < n - 1; i++)
            {
                if (d[i - 1] * d[i] <= 0) { s[i] = 0; continue; }
                double w1 = 2 * h[i] + h[i - 1], w2 = h[i] + 2 * h[i - 1];
                s[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i]);
            }
            s[0] = EndSlope(h[0], h[1], d[0], d[1]); s[n - 1] = EndSlope(h[n - 2], h[n - 3], d[n - 2], d[n - 3]);
        }
        return q =>
        {
            int i = Array.BinarySearch(x, q); if (i < 0) i = ~i - 1; i = Math.Clamp(i, 0, n - 2);
            double t = q - x[i], hh = h[i];
            double c2 = (3 * d[i] - 2 * s[i] - s[i + 1]) / hh, c3 = (s[i] + s[i + 1] - 2 * d[i]) / (hh * hh);
            return y[i] + s[i] * t + c2 * t * t + c3 * t * t * t;
        };
        static double EndSlope(double h0, double h1, double d0, double d1)
        {
            double v = ((2 * h0 + h1) * d0 - h0 * d1) / (h0 + h1);
            if (Math.Sign(v) != Math.Sign(d0)) return 0;
            if (Math.Sign(d0) != Math.Sign(d1) && Math.Abs(v) > 3 * Math.Abs(d0)) return 3 * d0;
            return v;
        }
    }

    static double[] SolveDense(double[,] A, double[] b)
    {
        int n = b.Length;
        for (int c = 0; c < n; c++)
        {
            int piv = c;
            for (int r = c + 1; r < n; r++) if (Math.Abs(A[r, c]) > Math.Abs(A[piv, c])) piv = r;
            if (piv != c) { for (int k = 0; k < n; k++) (A[c, k], A[piv, k]) = (A[piv, k], A[c, k]); (b[c], b[piv]) = (b[piv], b[c]); }
            for (int r = c + 1; r < n; r++)
            {
                double f = A[r, c] / A[c, c];
                if (f == 0) continue;
                for (int k = c; k < n; k++) A[r, k] -= f * A[c, k];
                b[r] -= f * b[c];
            }
        }
        var x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = b[r];
            for (int k = r + 1; k < n; k++) s -= A[r, k] * x[k];
            x[r] = s / A[r, r];
        }
        return x;
    }

    // ---------------------------------------------------------------- deconv: polynomial long division
    static MValue[] Deconv(MValue[] a, int nargout)
    {
        var y = M(a[0], "deconv"); var d = M(a[1], "deconv");
        if (d.Numel == 0 || d.Re[0] == 0) throw new MatException("Octave:invalid-input-arg", "deconv: divisor cannot be zero");
        int ly = y.Numel, ld = d.Numel;
        if (ly < ld) return new MValue[] { Mat.Scalar(0), y }[..Math.Max(1, nargout)];
        var q = new double[ly - ld + 1];
        var rem = (double[])y.Re.Clone();
        for (int k = 0; k < q.Length; k++)
        {
            q[k] = rem[k] / d.Re[0];
            for (int j = 0; j < ld; j++) rem[k + j] -= q[k] * d.Re[j];
        }
        for (int k = 0; k < q.Length; k++) rem[k] = 0;
        bool col = y.Dims[1] == 1 && y.Numel > 1;
        MValue quotient = col ? Mat.Col(q) : Mat.Row(q);
        MValue remainder = new Mat(MClass.Double, y.Dims, rem);
        return new[] { quotient, remainder }[..Math.Max(1, Math.Min(2, nargout))];
    }

    // ---------------------------------------------------------------- reduction options
    static MValue[] Reduction(BuiltinFn old, Interp it, MValue[] args, int nargout, string name)
    {
        var (previousOutput, previousInclude) = (ReduceFns.OutputType, ReduceFns.IncludeNan);
        try { return Reduction(old, it, args, nargout, name, ReduceFns.OutputType, ReduceFns.IncludeNan); }
        finally { (ReduceFns.OutputType, ReduceFns.IncludeNan) = (previousOutput, previousInclude); }
    }

    static MValue[] Reduction(BuiltinFn old, Interp it, MValue[] args, int nargout, string name, string? outerOutput, bool outerInclude)
    {
        bool omit = false, all = false, include = false;
        string? output = null;
        var rest = new List<MValue>();
        foreach (var v in args)
        {
            if (v is Mat { IsChar: true } s)
            {
                switch (s.AsString().ToLowerInvariant())
                {
                    case "omitnan": omit = true; continue;
                    case "includenan": include = true; continue;
                    case "all": all = true; continue;
                    case "double": case "default": case "native": output = s.AsString().ToLowerInvariant(); continue;
                }
            }
            rest.Add(v);
        }
        // the options hold for this call, and for the reductions it makes on its behalf
        (ReduceFns.OutputType, ReduceFns.IncludeNan) = (output ?? outerOutput, include || outerInclude);
        int dimPos = name is "var" or "std" ? 2 : 1;
        if (!omit && !all && rest.Count == args.Length && !(rest.Count > dimPos && rest[dimPos].Numel > 1)) return old(it, args, nargout);
        var x = M(rest[0], name);
        if (all)
        {
            while (rest.Count < dimPos) rest.Add(Mat.Empty());
            rest[0] = new Mat(x.Class, new[] { x.Numel, 1 }, x.Re, x.Im);
            if (rest.Count > dimPos) rest.RemoveRange(dimPos, rest.Count - dimPos);
            rest.Add(Mat.Scalar(1));
        }
        else if (rest.Count > dimPos && rest[dimPos].Numel > 1)
        {
            // vector of dimensions: bring them first, merge them into one, reduce along it, then restore the singleton dimensions
            var vec = M(rest[dimPos]).Re.Select(d => (int)d - 1).Distinct().OrderBy(d => d).ToArray();
            int nd = Math.Max(x.Dims.Length, vec.Max() + 1);
            var size = new int[nd];
            for (int k = 0; k < nd; k++) size[k] = k < x.Dims.Length ? x.Dims[k] : 1;
            var others = Enumerable.Range(0, nd).Where(k => !vec.Contains(k)).ToArray();
            var order = vec.Concat(others).Select(k => (double)(k + 1)).ToArray();
            var permuted = (Mat)Call(it, "permute", x, Mat.Row(order));
            // weights shaped like the data move with it
            bool shapedWeights = name is "var" or "std" && rest[1] is Mat w && w.Numel == x.Numel && w.Numel > 1;
            if (shapedWeights) rest[1] = Call(it, "permute", rest[1], Mat.Row(order));
            var merged = new List<double> { vec.Aggregate(1, (acc, k) => acc * size[k]) };
            merged.AddRange(others.Select(k => (double)size[k]));
            if (merged.Count == 1) merged.Add(1);
            rest[0] = Call(it, "reshape", permuted, Mat.Row(merged.ToArray()));
            if (shapedWeights) rest[1] = Call(it, "reshape", rest[1], Mat.Row(merged.ToArray()));
            rest[dimPos] = Mat.Scalar(1);
            bool prev = ReduceFns.OmitNan; ReduceFns.OmitNan = omit;
            MValue[] reduced;
            try { reduced = old(it, rest.ToArray(), nargout); } finally { ReduceFns.OmitNan = prev; }
            var outDims = (int[])size.Clone();
            foreach (var k in vec) outDims[k] = 1;
            var shaped = Call(it, "reshape", reduced[0], Mat.Row(outDims.Select(d => (double)d).ToArray()));
            return reduced.Length > 1 ? new[] { shaped }.Concat(reduced.Skip(1)).ToArray() : new[] { shaped };
        }
        bool previous = ReduceFns.OmitNan; ReduceFns.OmitNan = omit;
        try { return old(it, rest.ToArray(), nargout); } finally { ReduceFns.OmitNan = previous; }
    }

    // ---------------------------------------------------------------- sparse(...)
    static MValue Sparse(MValue[] a)
    {
        if (a.Length == 1)
        {
            var m = M(a[0], "sparse");
            return new Mat(m.Class == MClass.Logical ? MClass.Logical : MClass.Double, m.Dims, (double[])m.Re.Clone(), (double[]?)m.Im?.Clone()) { Sparse = true };
        }
        if (a.Length == 2)
        {
            var z = Mat.Zeros(I(a[0]), I(a[1]));
            z.Sparse = true;
            return z;
        }
        var ii = M(a[0], "sparse"); var jj = M(a[1], "sparse"); var sv = M(a[2], "sparse");
        int n = Math.Max(ii.Numel, Math.Max(jj.Numel, sv.Numel));
        double At(Mat x, int k) => x.Numel == 1 ? x.Re[0] : x.Re[k];
        int rows = a.Length > 3 ? I(a[3]) : 0, cols = a.Length > 4 ? I(a[4]) : 0;
        for (int k = 0; k < n; k++)
        {
            if (At(ii, k) < 1 || At(jj, k) < 1) throw new MatException("Octave:index-out-of-bounds", "sparse: index out of bounds, indices must be positive integers");
            if (a.Length <= 3) { rows = Math.Max(rows, (int)At(ii, k)); cols = Math.Max(cols, (int)At(jj, k)); }
            else if (At(ii, k) > rows || At(jj, k) > cols) throw new MatException("Octave:index-out-of-bounds", "sparse: row or column index out of bounds");
        }
        var res = new double[rows * cols];
        for (int k = 0; k < n; k++) res[((int)At(jj, k) - 1) * rows + (int)At(ii, k) - 1] += At(sv, k);
        return new Mat(sv.Class == MClass.Logical ? MClass.Logical : MClass.Double, new[] { rows, cols }, res) { Sparse = true };
    }

    // ---------------------------------------------------------------- cummax / cummin
    static MValue[] CumExtremum(MValue[] a, int nargout, bool max)
    {
        // options: "reverse" scans from the end, "includenan" lets NaN propagate, "linear" returns linear indices
        bool reverse = false, includeNaN = false, linear = false;
        var args = new List<MValue>();
        foreach (var v in a)
        {
            if (v is Mat { IsChar: true } s)
            {
                switch (s.AsString().ToLowerInvariant())
                {
                    case "reverse": reverse = true; continue;
                    case "includenan": includeNaN = true; continue;
                    case "omitnan": continue;
                    case "linear": linear = true; continue;
                    default: throw new MatException("Octave:invalid-input-arg", (max ? "cummax" : "cummin") + ": invalid option '" + s.AsString() + "'");
                }
            }
            args.Add(v);
        }
        var m = M(args[0], max ? "cummax" : "cummin");
        int dim = ReduceFns.DimArg(args.ToArray(), 1);
        if (dim < 0) dim = ReduceFns.DefaultDim(m);
        var lane = ReduceFns.LaneOf(m.Dims, dim);
        var res = new double[m.Re.Length];
        var at = new int[m.Re.Length];
        Scans.RunningExtremum<double>(m.Re, lane, res, at, max, reverse ? ScanDirection.Reverse : ScanDirection.Forward,
            includeNaN ? NanPolicy.Propagate : NanPolicy.Omit);
        var idx = new double[m.Re.Length];
        for (int l = 0; l < lane.Count; l++)
            for (int k = 0, p = lane.Start(l); k < lane.Length; k++, p += lane.Inner)
                idx[p] = linear ? lane.Start(l) + at[p] * lane.Inner + 1 : at[p] + 1;
        var rc = m.IsInteger || m.Class == MClass.Single ? m.Class : MClass.Double;
        var values = new Mat(rc, m.Dims, res);
        return nargout < 2 ? new MValue[] { values } : new MValue[] { values, new Mat(MClass.Double, m.Dims, idx) };
    }

    // ---------------------------------------------------------------- mode [m, f, c]
    static MValue[] Mode(MValue[] a, int nargout)
    {
        var m = M(a[0], "mode");
        int dim = ReduceFns.DimArg(a, 1);
        if (dim == -2) { m = new Mat(m.Class, new[] { m.Numel, 1 }, m.Re); dim = 0; }
        if (dim < 0)
        {
            if (m.Dims.Length == 2 && m.Dims[0] == 0 && m.Dims[1] == 0)
            {
                var cell0 = new MCell(new[] { 1, 1 }, new MValue[] { Mat.Empty() }); MValue.Bind(cell0.Data[0]);
                return new MValue[] { Mat.Scalar(double.NaN), Mat.Scalar(0), cell0 }[..Math.Max(1, nargout)];
            }
            dim = ReduceFns.DefaultDim(m);
        }
        var ln = ReduceFns.LaneOf(m.Dims, dim);
        int k = Math.Max(m.Dims.Length, dim + 1);
        var od = new int[k];
        for (int i = 0; i < k; i++) od[i] = i < m.Dims.Length ? m.Dims[i] : 1;
        od[dim] = 1;
        int count = ln.Inner * ln.Outer;
        var mv = new double[count]; var fv = new double[count]; var cells = new MValue[count];
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Length * ln.Inner + i;
                var lane = new List<double>();
                for (int q = 0; q < ln.Length; q++) { double v = m.Re[b + q * ln.Inner]; if (!double.IsNaN(v)) lane.Add(v); }
                var groups = lane.GroupBy(x => x).Select(g => (Value: g.Key, Count: g.Count())).OrderBy(g => g.Value).ToList();
                int best = groups.Count == 0 ? 0 : groups.Max(g => g.Count);
                var winners = groups.Where(g => g.Count == best).Select(g => g.Value).ToArray();
                int pos = o * ln.Inner + i;
                mv[pos] = winners.Length == 0 ? double.NaN : winners[0];
                fv[pos] = best;
                cells[pos] = Mat.Col(winners);
                MValue.Bind(cells[pos]);
            }
        var rc = m.IsInteger || m.Class == MClass.Single ? m.Class : MClass.Double;
        var all = new MValue[] { new Mat(rc, od, mv), new Mat(MClass.Double, od, fv), new MCell(od, cells) };
        return all[..Math.Max(1, Math.Min(3, nargout))];
    }

    // ---------------------------------------------------------------- set operations with index outputs
    static MValue[] SetOpIndices(string op, MValue[] a, int nargout)
    {
        var p = M(a[0]); var q = M(a[1]);
        IEnumerable<double> combined = op switch { "intersect" => p.Re.Intersect(q.Re), "union" => p.Re.Union(q.Re), _ => p.Re.Except(q.Re) };
        var arr = combined.Distinct().OrderBy(v => v).ToArray();
        int First(double[] src, double v) { for (int k = 0; k < src.Length; k++) if (src[k] == v) return k + 1; return 0; }
        bool col = p.Dims[1] == 1 && p.Numel > 1 && (op == "setdiff" || q.Dims[1] == 1);
        MValue c = col ? Mat.Col(arr) : Mat.Row(arr);
        var ia = new List<double>(); var ib = new List<double>();
        foreach (var v in arr)
        {
            int ka = First(p.Re, v);
            if (op == "intersect") { ia.Add(ka); ib.Add(First(q.Re, v)); }
            else if (op == "setdiff") ia.Add(ka);
            else if (ka > 0) ia.Add(ka); else ib.Add(First(q.Re, v));
        }
        var result = new List<MValue> { c, Mat.Col(ia.ToArray()) };
        if (nargout > 2) result.Add(Mat.Col(ib.ToArray()));
        return result.Take(nargout).ToArray();
    }

    // ---------------------------------------------------------------- rcond, factor, log2, gcd
    static double RCond(Interp it, MValue x)
    {
        var m = M(x, "rcond");
        if (m.Dims.Length != 2 || m.Dims[0] != m.Dims[1]) throw new MatException("Octave:nonconformant-args", "rcond: A must be a square matrix");
        if (m.Numel == 0) return double.PositiveInfinity;
        try
        {
            double n1 = ((Mat)Call(it, "norm", m, Mat.Scalar(1))).Re[0];
            if (n1 == 0) return 0;
            var inv = M(Call(it, "inv", m));
            if (inv.Re.Any(v => double.IsNaN(v) || double.IsInfinity(v))) return 0;
            double n2 = ((Mat)Call(it, "norm", inv, Mat.Scalar(1))).Re[0];
            return 1 / (n1 * n2);
        }
        catch (MatException) { return 0; }
    }

    static MValue[] FactorWithCounts(MValue primes)
    {
        var p = M(primes);
        var distinct = p.Re.Distinct().ToArray();
        var counts = distinct.Select(v => (double)p.Re.Count(x => x == v)).ToArray();
        return new MValue[] { Mat.Row(distinct), Mat.Row(counts) };
    }

    static MValue[] Log2Parts(MValue x)
    {
        var m = M(x, "log2");
        var f = new double[m.Numel]; var e = new double[m.Numel];
        for (int k = 0; k < f.Length; k++)
        {
            double v = m.Re[k];
            if (v == 0 || double.IsNaN(v) || double.IsInfinity(v)) { f[k] = v; e[k] = 0; continue; }
            int exp = (int)Math.Floor(Math.Log2(Math.Abs(v))) + 1;
            double fr = v / Math.Pow(2, exp);
            if (Math.Abs(fr) >= 1) { fr /= 2; exp++; }
            if (Math.Abs(fr) < 0.5) { fr *= 2; exp--; }
            f[k] = fr; e[k] = exp;
        }
        var rc = m.Class == MClass.Single ? MClass.Single : MClass.Double;
        return new MValue[] { new Mat(rc, m.Dims, f), new Mat(rc, m.Dims, e) };
    }

    static MValue[] ExtendedGcd(MValue x, MValue y, int nargout)
    {
        var p = M(x, "gcd"); var q = M(y, "gcd");
        int n = Math.Max(p.Numel, q.Numel);
        if (p.Numel != 1 && q.Numel != 1 && !Dm.Eq(p.Dims, q.Dims)) throw new MatException("Octave:nonconformant-args", "gcd: all arguments must be the same size or scalar");
        var dims = p.Numel >= q.Numel ? p.Dims : q.Dims;
        var g = new double[n]; var c1 = new double[n]; var c2 = new double[n];
        for (int k = 0; k < n; k++)
        {
            double aa = p.Numel == 1 ? p.Re[0] : p.Re[k], bb = q.Numel == 1 ? q.Re[0] : q.Re[k];
            double s0 = 1, s1 = 0, t0 = 0, t1 = 1, r0 = aa, r1 = bb;
            while (r1 != 0)
            {
                double qt = Math.Truncate(r0 / r1);
                (r0, r1) = (r1, r0 - qt * r1); (s0, s1) = (s1, s0 - qt * s1); (t0, t1) = (t1, t0 - qt * t1);
            }
            if (r0 < 0) { r0 = -r0; s0 = -s0; t0 = -t0; }
            g[k] = r0; c1[k] = s0; c2[k] = t0;
        }
        var rc = p.IsInteger ? p.Class : q.IsInteger ? q.Class : MClass.Double;
        var all = new MValue[] { new Mat(rc, dims, g), new Mat(rc, dims, c1), new Mat(rc, dims, c2) };
        return all[..Math.Min(3, nargout)];
    }

    static double ErfInv(Interp it, double y)
    {
        if (double.IsNaN(y) || y < -1 || y > 1) return double.NaN;
        if (y == 1) return double.PositiveInfinity;
        if (y == -1) return double.NegativeInfinity;
        if (y == 0) return 0;
        double w = -Math.Log((1 - y) * (1 + y)), x;
        // Giles' single-precision approximation as the starting point, then Newton steps on erf(x) - y
        if (w < 5) { w -= 2.5; x = 2.81022636e-08; foreach (var c in new[] { 3.43273939e-07, -3.5233877e-06, -4.39150654e-06, 0.00021858087, -0.00125372503, -0.00417768164, 0.246640727, 1.50140941 }) x = c + x * w; }
        else { w = Math.Sqrt(w) - 3; x = -0.000200214257; foreach (var c in new[] { 0.000100950558, 0.00134934322, -0.00367342844, 0.00573950773, -0.0076224613, 0.00943887047, 1.00167406, 2.83297682 }) x = c + x * w; }
        x *= y;
        for (int k = 0; k < 3; k++)
        {
            double err = ((Mat)Call(it, "erf", Mat.Scalar(x))).Re[0] - y;
            x -= err / (2 / Math.Sqrt(Math.PI) * Math.Exp(-x * x));
        }
        return x;
    }

    // ---------------------------------------------------------------- fail (code [, pattern])
    static MValue Fail(Interp it, MValue[] a)
    {
        string code = S(a[0], "fail");
        string? pattern = a.Length > 1 && a[1] is Mat { IsChar: true } p && p.AsString() != "warning" ? p.AsString() : null;
        try { it.Builtins["eval"](it, new MValue[] { Mat.Str(code) }, 0); }
        catch (MatException ex)
        {
            if (pattern != null && !Regex.IsMatch(ex.Message, pattern)) throw new MatException("Octave:fail", $"fail: expected error <{pattern}> but got <{ex.Message}>");
            return Mat.Empty();
        }
        throw new MatException("Octave:fail", $"fail: expected error but got none: {code}");
    }
}
