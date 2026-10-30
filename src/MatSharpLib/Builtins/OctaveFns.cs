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
        Wrap(it, "inv", (old, i, a, n) => n < 2 ? old(i, a, n) : new[] { old(i, a, 1)[0], Num(RCond(i, a[0])) });
        Wrap(it, "det", (old, i, a, n) => n < 2 ? old(i, a, n) : new[] { old(i, a, 1)[0], Num(RCond(i, a[0])) });
        Wrap(it, "factor", (old, i, a, n) => n < 2 ? old(i, a, n) : FactorWithCounts(old(i, a, 1)[0]));
        Wrap(it, "log2", (old, i, a, n) => n < 2 ? old(i, a, n) : Log2Parts(a[0]));
        Wrap(it, "gcd", (old, i, a, n) => n < 2 || a.Length != 2 ? old(i, a, n) : ExtendedGcd(a[0], a[1], n));

        // ---- modern reduction options: "omitnan", "all", vector dimensions ----
        foreach (var name in new[] { "sum", "prod", "mean", "median", "var", "std", "mode" })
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

    // ---------------------------------------------------------------- reduction options
    static MValue[] Reduction(BuiltinFn old, Interp it, MValue[] args, int nargout, string name)
    {
        bool omit = false, all = false;
        var rest = new List<MValue>();
        foreach (var v in args)
        {
            if (v is Mat { IsChar: true } s)
            {
                switch (s.AsString().ToLowerInvariant())
                {
                    case "omitnan": omit = true; continue;
                    case "includenan": continue;
                    case "all": all = true; continue;
                    case "double": case "default": case "native": continue;
                }
            }
            rest.Add(v);
        }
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
            var merged = new List<double> { vec.Aggregate(1, (acc, k) => acc * size[k]) };
            merged.AddRange(others.Select(k => (double)size[k]));
            if (merged.Count == 1) merged.Add(1);
            rest[0] = Call(it, "reshape", permuted, Mat.Row(merged.ToArray()));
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
        var m = M(a[0], max ? "cummax" : "cummin");
        int dim = ReduceFns.DimArg(a, 1);
        if (dim < 0) dim = ReduceFns.DefaultDim(m);
        var ln = ReduceFns.LaneOf(m.Dims, dim);
        var res = new double[m.Re.Length]; var idx = new double[m.Re.Length];
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Len * ln.Inner + i;
                double s = double.NaN; int si = 0;
                for (int q = 0; q < ln.Len; q++)
                {
                    double v = m.Re[b + q * ln.Inner];
                    if (double.IsNaN(s) ? !double.IsNaN(v) : (max ? v > s : v < s)) { s = v; si = q; }
                    res[b + q * ln.Inner] = s; idx[b + q * ln.Inner] = si + 1;
                }
            }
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
                int b = o * ln.Len * ln.Inner + i;
                var lane = new List<double>();
                for (int q = 0; q < ln.Len; q++) { double v = m.Re[b + q * ln.Inner]; if (!double.IsNaN(v)) lane.Add(v); }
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
