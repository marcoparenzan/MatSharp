using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Reductions and scans along a dimension, extrema, sorting, searching and set operations.</summary>
public static class ReduceFns
{
    internal readonly record struct Lane(int Len, int Inner, int Outer);

    internal static Lane LaneOf(int[] dims, int dim)
    {
        int len = dim < dims.Length ? dims[dim] : 1;
        int inner = 1;
        for (int i = 0; i < Math.Min(dim, dims.Length); i++) inner *= dims[i];
        int outer = 1;
        for (int i = dim + 1; i < dims.Length; i++) outer *= dims[i];
        return new Lane(len, inner, outer);
    }

    internal static int DefaultDim(MValue m) => CoreFns.FirstNonSingleton(m);

    /// <summary>Parses (x, dim) / (x, 'all') style arguments: returns the dim (0-based) or -1 for default, -2 for 'all'.</summary>
    internal static int DimArg(MValue[] a, int pos)
    {
        if (a.Length <= pos) return -1;
        if (a[pos] is Mat { IsChar: true } s) return s.AsString() == "all" ? -2 : -1;
        if (a[pos].Numel == 0) return -1;
        return I(a[pos]) - 1;
    }

    static Mat Flat(Mat m) => new(m.Class, new[] { m.Numel, 1 }, m.Re, m.Im);

    /// <summary>When set (by the "omitnan" option), Reduce drops NaN values from every lane before applying the function.</summary>
    [ThreadStatic] internal static bool OmitNan;

    internal static Mat Reduce(Mat m, int dim, Func<double[], double> f, MClass rc)
    {
        if (dim == -2) { m = Flat(m); dim = 0; }
        if (dim < 0)
        {
            if (m.Dims.Length == 2 && m.Dims[0] == 0 && m.Dims[1] == 0) return new Mat(rc, Mat.D11, new[] { f(Array.Empty<double>()) });
            dim = DefaultDim(m);
        }
        var ln = LaneOf(m.Dims, dim);
        int k = Math.Max(m.Dims.Length, dim + 1);
        var od = new int[k];
        for (int i = 0; i < k; i++) od[i] = i < m.Dims.Length ? m.Dims[i] : 1;
        od[dim] = 1;
        var res = new double[ln.Inner * ln.Outer];
        var buf = new double[ln.Len];
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Len * ln.Inner + i;
                for (int q = 0; q < ln.Len; q++) buf[q] = m.Re[b + q * ln.Inner];
                res[o * ln.Inner + i] = OmitNan ? f(buf.Where(x => !double.IsNaN(x)).ToArray()) : f(buf);
            }
        if (rc != MClass.Double && rc != MClass.Logical) for (int i = 0; i < res.Length; i++) res[i] = Mat.Sat(rc, res[i]);
        return new Mat(rc, od, res);
    }

    static Mat Scan(Mat m, int dim, Func<double[], double[]> f)
    {
        if (dim < 0) dim = DefaultDim(m);
        var ln = LaneOf(m.Dims, dim);
        var res = new double[m.Re.Length];
        var buf = new double[ln.Len];
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Len * ln.Inner + i;
                for (int q = 0; q < ln.Len; q++) buf[q] = m.Re[b + q * ln.Inner];
                var outp = f(buf);
                for (int q = 0; q < ln.Len; q++) res[b + q * ln.Inner] = outp[q];
            }
        var rc = m.IsInteger || m.Class == MClass.Single ? m.Class : MClass.Double;
        if (rc != MClass.Double) for (int i = 0; i < res.Length; i++) res[i] = Mat.Sat(rc, res[i]);
        return new Mat(rc, m.Dims, res);
    }

    static MClass SumClass(Mat m) => m.IsInteger || m.Class == MClass.Single ? m.Class : MClass.Double;
    static MClass FloatClass(Mat m) => m.Class == MClass.Single ? MClass.Single : MClass.Double;

    static double Sum(double[] v) { double s = 0; foreach (var x in v) s += x; return s; }

    static double Mean(double[] v) => v.Length == 0 ? double.NaN : Sum(v) / v.Length;

    static double Variance(double[] v, int w)
    {
        int n = v.Length;
        if (n == 0) return double.NaN;
        if (n == 1) return 0;
        double mu = Mean(v), s = 0;
        foreach (var x in v) s += (x - mu) * (x - mu);
        return s / (w == 1 ? n : n - 1);
    }

    static double Median(double[] v)
    {
        if (v.Length == 0 || v.Any(double.IsNaN)) return double.NaN;
        var s = (double[])v.Clone();
        Array.Sort(s);
        int n = s.Length;
        return n % 2 == 1 ? s[n / 2] : (s[n / 2 - 1] + s[n / 2]) / 2;
    }

    public static void Register(Reg r)
    {
        r.F("sum", a =>
        {
            var m = M(a[0], "sum");
            int dim = DimArg(a, 1);
            var re = Reduce(m, dim, Sum, SumClass(m));
            if (m.Im != null) { var im = Reduce(new Mat(m.Class, m.Dims, m.Im), dim, Sum, SumClass(m)); return Ops.Normalize(new Mat(re.Class, re.Dims, re.Re, im.Re)); }
            return re;
        });
        r.F("prod", a =>
        {
            var m = M(a[0], "prod");
            return Reduce(m, DimArg(a, 1), v => { double p = 1; foreach (var x in v) p *= x; return p; }, SumClass(m));
        });
        r.F("mean", a =>
        {
            var m = M(a[0], "mean");
            int dim = DimArg(a, 1);
            var re = Reduce(m, dim, Mean, FloatClass(m));
            if (m.Im != null) { var im = Reduce(new Mat(m.Class, m.Dims, m.Im), dim, Mean, FloatClass(m)); return Ops.Normalize(new Mat(re.Class, re.Dims, re.Re, im.Re)); }
            return re;
        });
        r.F("median", a => { var m = M(a[0], "median"); return Reduce(m, DimArg(a, 1), Median, FloatClass(m)); });
        r.F("mode", a =>
        {
            var m = M(a[0], "mode");
            return Reduce(m, DimArg(a, 1), v =>
            {
                if (v.Length == 0) return double.NaN;
                return v.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            }, FloatClass(m));
        });
        r.F("var", a =>
        {
            var m = M(a[0], "var");
            int w = a.Length > 1 && a[1].Numel > 0 ? I(a[1]) : 0;
            return Reduce(m, DimArg(a, 2), v => Variance(v, w), FloatClass(m));
        });
        r.F("std", a =>
        {
            var m = M(a[0], "std");
            int w = a.Length > 1 && a[1].Numel > 0 ? I(a[1]) : 0;
            return Reduce(m, DimArg(a, 2), v => Math.Sqrt(Variance(v, w)), FloatClass(m));
        });
        r.F("range", a => { var m = M(a[0]); return Reduce(m, DimArg(a, 1), v => v.Length == 0 ? double.NaN : v.Max() - v.Min(), FloatClass(m)); });
        r.F("any", a =>
        {
            var m = M(a[0], "any");
            return Reduce(m, DimArg(a, 1), v => v.Any(x => x != 0 && !double.IsNaN(x)) ? 1 : 0, MClass.Logical);
        });
        r.F("all", a =>
        {
            var m = M(a[0], "all");
            return Reduce(m, DimArg(a, 1), v => v.All(x => x != 0) ? 1 : 0, MClass.Logical);
        });
        r.F("cumsum", a => { var m = M(a[0]); return Scan(m, DimArg(a, 1), v => { var o = new double[v.Length]; double s = 0; for (int i = 0; i < v.Length; i++) o[i] = s += v[i]; return o; }); });
        r.F("cumprod", a => { var m = M(a[0]); return Scan(m, DimArg(a, 1), v => { var o = new double[v.Length]; double s = 1; for (int i = 0; i < v.Length; i++) o[i] = s *= v[i]; return o; }); });
        r.F("cummax", a => { var m = M(a[0]); return Scan(m, DimArg(a, 1), v => { var o = new double[v.Length]; double s = double.NaN; for (int i = 0; i < v.Length; i++) { if (double.IsNaN(s) || v[i] > s) s = v[i]; o[i] = s; } return o; }); });
        r.F("cummin", a => { var m = M(a[0]); return Scan(m, DimArg(a, 1), v => { var o = new double[v.Length]; double s = double.NaN; for (int i = 0; i < v.Length; i++) { if (double.IsNaN(s) || v[i] < s) s = v[i]; o[i] = s; } return o; }); });

        r.N("max", (it, a, n) => Extremum(a, n, true));
        r.N("min", (it, a, n) => Extremum(a, n, false));

        r.F("diff", a =>
        {
            var m = M(a[0], "diff");
            int order = a.Length > 1 && a[1].Numel > 0 ? I(a[1]) : 1;
            int dim = a.Length > 2 ? I(a[2]) - 1 : DefaultDim(m);
            Mat cur = m;
            for (int q = 0; q < order; q++) cur = DiffOnce(cur, dim);
            return cur;
        });
        r.F("dot", a =>
        {
            var x = M(a[0]); var y = M(a[1]);
            if (x.Numel != y.Numel && !(x.Dims.Length == 2 && Dm.Eq(x.Dims, y.Dims))) throw new MatException("MATLAB:dot:InputSizeMismatch", "A and B must be same size.");
            if (x.IsVector || x.Numel == 1) return Num(x.Re.Zip(y.Re, (p, q) => p * q).Sum());
            var prod = Ops.Zip(x, y, (p, q) => p * q, MClass.Double);
            return Reduce(prod, -1, Sum, MClass.Double);
        });
        r.F("cross", a =>
        {
            var x = M(a[0]); var y = M(a[1]);
            if (x.Numel != 3 || y.Numel != 3) throw new MatException("MATLAB:cross:InvalidDimAorB", "A and B must have 3 elements.");
            var res = new[] { x.Re[1] * y.Re[2] - x.Re[2] * y.Re[1], x.Re[2] * y.Re[0] - x.Re[0] * y.Re[2], x.Re[0] * y.Re[1] - x.Re[1] * y.Re[0] };
            return new Mat(x.Dims, res);
        });
        r.F("trapz", a =>
        {
            if (a.Length == 1)
            {
                var y = M(a[0]);
                double s = 0;
                for (int i = 1; i < y.Numel; i++) s += (y.Re[i] + y.Re[i - 1]) / 2;
                return Num(s);
            }
            var x = M(a[0]); var yy = M(a[1]);
            double t = 0;
            for (int i = 1; i < yy.Numel; i++) t += (x.Re[i] - x.Re[i - 1]) * (yy.Re[i] + yy.Re[i - 1]) / 2;
            return Num(t);
        });
        r.F("cumtrapz", a =>
        {
            var x = a.Length > 1 ? M(a[0]) : null; var y = M(a[^1]);
            var o = new double[y.Numel];
            for (int i = 1; i < o.Length; i++) o[i] = o[i - 1] + (x != null ? x.Re[i] - x.Re[i - 1] : 1) * (y.Re[i] + y.Re[i - 1]) / 2;
            return new Mat(y.Dims, o);
        });

        // ---- sorting / searching / sets
        r.N("sort", (it, a, n) => SortFn(a, n));
        r.N("find", (it, a, n) => FindFn(a, n));
        r.N("unique", (it, a, n) => UniqueFn(a, n));
        r.N("ismember", (it, a, n) => IsMemberFn(a));
        r.N("setdiff", (it, a, n) => SetOp(a, "setdiff"));
        r.N("union", (it, a, n) => SetOp(a, "union"));
        r.N("intersect", (it, a, n) => SetOp(a, "intersect"));
        r.F("histc", a =>
        {
            var x = M(a[0]); var edges = M(a[1]);
            var cnt = new double[edges.Numel];
            foreach (var v in x.Re)
            {
                for (int k = edges.Numel - 1; k >= 0; k--)
                {
                    if (k == edges.Numel - 1 ? v == edges.Re[k] : v >= edges.Re[k] && v < edges.Re[k + 1]) { cnt[k]++; break; }
                    if (k < edges.Numel - 1 && v >= edges.Re[k] && v < edges.Re[k + 1]) { cnt[k]++; break; }
                }
            }
            return new Mat(edges.Dims, cnt);
        });
        r.F("accumarray", a =>
        {
            var subs = M(a[0]); var vals = M(a[1]);
            int n = (int)subs.Re.Max();
            var res = new double[n];
            for (int i = 0; i < subs.Re.Length; i++) res[(int)subs.Re[i] - 1] += vals.Numel == 1 ? vals.Re[0] : vals.Re[i];
            return Mat.Col(res);
        });
        r.F("polyval", a =>
        {
            var p = M(a[0]); var x = M(a[1]);
            var res = new double[x.Numel];
            for (int i = 0; i < res.Length; i++)
            {
                double s = 0;
                foreach (var c in p.Re) s = s * x.Re[i] + c;
                res[i] = s;
            }
            return new Mat(x.Dims, res);
        });
        r.F("polyfit", a =>
        {
            var x = M(a[0]); var y = M(a[1]); int n = I(a[2]);
            int m = x.Numel;
            var V = new double[m * (n + 1)];
            for (int i = 0; i < m; i++) for (int j = 0; j <= n; j++) V[j * m + i] = Math.Pow(x.Re[i], n - j);
            var sol = LinAlg.LDivide(new Mat(new[] { m, n + 1 }, V), Mat.Col(y.Re));
            return Mat.Row(sol.Re);
        });
        r.F("conv", a =>
        {
            var x = M(a[0]); var y = M(a[1]);
            var res = new double[x.Numel + y.Numel - 1];
            for (int i = 0; i < x.Numel; i++) for (int j = 0; j < y.Numel; j++) res[i + j] += x.Re[i] * y.Re[j];
            bool col = x.Dims[1] == 1 && x.Numel > 1;
            return col ? Mat.Col(res) : Mat.Row(res);
        });
        r.F("interp1", a =>
        {
            var x = M(a[0]); var y = M(a[1]); var xi = M(a[2]);
            string method = a.Length > 3 && IsStr(a[3]) ? S(a[3]) : "linear";
            double extrap = double.NaN;
            var idx = Enumerable.Range(0, x.Numel).OrderBy(i => x.Re[i]).ToArray();
            var xs = idx.Select(i => x.Re[i]).ToArray(); var ys = idx.Select(i => y.Re[i]).ToArray();
            var res = new double[xi.Numel];
            for (int k = 0; k < res.Length; k++)
            {
                double q = xi.Re[k];
                if (double.IsNaN(q) || q < xs[0] || q > xs[^1]) { res[k] = extrap; continue; }
                int lo = Array.BinarySearch(xs, q);
                if (lo >= 0) { res[k] = ys[lo]; continue; }
                int ins = ~lo; // first element greater than q
                double x0 = xs[ins - 1], x1 = xs[ins], y0 = ys[ins - 1], y1 = ys[ins];
                res[k] = method switch
                {
                    "nearest" => q - x0 < x1 - q ? y0 : y1,
                    "previous" => y0,
                    "next" => y1,
                    _ => y0 + (y1 - y0) * (q - x0) / (x1 - x0),
                };
            }
            return new Mat(xi.Dims, res);
        });
    }

    static Mat DiffOnce(Mat m, int dim)
    {
        var ln = LaneOf(m.Dims, dim);
        if (ln.Len <= 1) return new Mat(m.Class, ZeroAlong(m.Dims, dim), Array.Empty<double>());
        var nd = (int[])m.Dims.Clone();
        nd[dim] = ln.Len - 1;
        var res = new double[Dm.Numel(nd)];
        int nl = ln.Len - 1;
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
                for (int q = 0; q < nl; q++)
                    res[o * nl * ln.Inner + q * ln.Inner + i] = m.Re[o * ln.Len * ln.Inner + (q + 1) * ln.Inner + i] - m.Re[o * ln.Len * ln.Inner + q * ln.Inner + i];
        return new Mat(m.IsInteger ? m.Class : MClass.Double, nd, res);
    }

    static int[] ZeroAlong(int[] d, int dim) { var r = (int[])d.Clone(); r[dim] = 0; return r; }

    // ---------------------------------------------------------------- min / max
    static MValue[] Extremum(MValue[] a, int nout, bool isMax)
    {
        string fn = isMax ? "max" : "min";
        var x = M(a[0], fn);
        Func<double, double, bool> better = isMax ? (p, q) => p > q : (p, q) => p < q;

        if (a.Length >= 2 && a[1].Numel > 0)
        {
            var y = M(a[1], fn);
            var rc = Ops.ResultClass(x, y, fn);
            return One(Ops.Zip(x, y, (p, q) => double.IsNaN(p) ? q : double.IsNaN(q) ? p : (better(q, p) ? q : p), rc));
        }

        int dim = DimArg(a, 2);
        if (dim == -2) { x = Flat(x); dim = 0; }
        if (dim < 0)
        {
            if (x.Dims.Length == 2 && x.Dims[0] == 0 && x.Dims[1] == 0) return new MValue[] { Mat.Empty(), Mat.Empty() };
            dim = DefaultDim(x);
        }
        var ln = LaneOf(x.Dims, dim);
        int k = Math.Max(x.Dims.Length, dim + 1);
        var od = new int[k];
        for (int i = 0; i < k; i++) od[i] = i < x.Dims.Length ? x.Dims[i] : 1;
        if (ln.Len == 0) { od[dim] = 0; return new MValue[] { new Mat(x.Class, od, Array.Empty<double>()), new Mat(od, Array.Empty<double>()) }; }
        od[dim] = 1;
        var vals = new double[ln.Inner * ln.Outer];
        var idxs = new double[vals.Length];
        double[]? ims = x.Im != null ? new double[vals.Length] : null;
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Len * ln.Inner + i;
                int best = -1;
                for (int q = 0; q < ln.Len; q++)
                {
                    double v = x.Re[b + q * ln.Inner];
                    if (x.Im != null)
                    {
                        double mag = Math.Sqrt(v * v + x.Im[b + q * ln.Inner] * x.Im[b + q * ln.Inner]);
                        if (best < 0 || better(mag, Math.Sqrt(x.Re[b + best * ln.Inner] * x.Re[b + best * ln.Inner] + x.Im[b + best * ln.Inner] * x.Im[b + best * ln.Inner]))) best = q;
                        continue;
                    }
                    if (double.IsNaN(v)) continue;
                    if (best < 0 || better(v, x.Re[b + best * ln.Inner])) best = q;
                }
                if (best < 0) { vals[o * ln.Inner + i] = double.NaN; idxs[o * ln.Inner + i] = 1; }
                else
                {
                    vals[o * ln.Inner + i] = x.Re[b + best * ln.Inner];
                    if (ims != null) ims[o * ln.Inner + i] = x.Im![b + best * ln.Inner];
                    idxs[o * ln.Inner + i] = best + 1;
                }
            }
        var cls = x.IsLogical || x.IsChar ? MClass.Double : x.Class;
        var res = new Mat(cls, od, vals, ims);
        return nout > 1 ? new MValue[] { res, new Mat(od, idxs) } : One(res);
    }

    // ---------------------------------------------------------------- sort
    static MValue[] SortFn(MValue[] a, int nout)
    {
        bool desc = false;
        int dim = -1;
        for (int i = 1; i < a.Length; i++)
        {
            if (IsStr(a[i])) desc = S(a[i]).Equals("descend", StringComparison.OrdinalIgnoreCase);
            else dim = I(a[i]) - 1;
        }

        if (a[0] is MCell cell)
        {
            var strs = cell.Data.Select(e => S(e, "sort")).ToArray();
            var order = Enumerable.Range(0, strs.Length).ToArray();
            Array.Sort(order, (p, q) => { int c = string.CompareOrdinal(strs[p], strs[q]); if (desc) c = -c; return c != 0 ? c : p.CompareTo(q); });
            var sorted = new MCell(cell.Dims, order.Select(i => cell.Data[i]).ToArray());
            foreach (var e in sorted.Data) MValue.Bind(e);
            return new MValue[] { sorted, new Mat(cell.Dims, order.Select(i => i + 1.0).ToArray()) };
        }

        var m = M(a[0], "sort");
        if (m.Numel == 0) return new MValue[] { m, Mat.Empty() };
        if (dim < 0) dim = DefaultDim(m);
        var ln = LaneOf(m.Dims, dim);
        var vals = new double[m.Re.Length];
        var idxs = new double[m.Re.Length];
        double[]? ims = m.Im != null ? new double[m.Re.Length] : null;
        var ord = new int[ln.Len];
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Len * ln.Inner + i;
                for (int q = 0; q < ln.Len; q++) ord[q] = q;
                Array.Sort(ord, (p, q) =>
                {
                    double vp = m.Re[b + p * ln.Inner], vq = m.Re[b + q * ln.Inner];
                    if (m.Im != null)
                    {
                        double mp = Math.Sqrt(vp * vp + Math.Pow(m.Im[b + p * ln.Inner], 2)), mq = Math.Sqrt(vq * vq + Math.Pow(m.Im[b + q * ln.Inner], 2));
                        vp = mp; vq = mq;
                    }
                    int c;
                    if (double.IsNaN(vp)) c = double.IsNaN(vq) ? 0 : 1;
                    else if (double.IsNaN(vq)) c = -1;
                    else c = vp.CompareTo(vq);
                    if (desc) c = -c;   // NaN first when descending
                    return c != 0 ? c : p.CompareTo(q);
                });
                for (int q = 0; q < ln.Len; q++)
                {
                    vals[b + q * ln.Inner] = m.Re[b + ord[q] * ln.Inner];
                    if (ims != null) ims[b + q * ln.Inner] = m.Im![b + ord[q] * ln.Inner];
                    idxs[b + q * ln.Inner] = ord[q] + 1;
                }
            }
        return new MValue[] { new Mat(m.Class, m.Dims, vals, ims), new Mat(m.Dims, idxs) };
    }

    // ---------------------------------------------------------------- find
    static MValue[] FindFn(MValue[] a, int nout)
    {
        var m = M(a[0], "find");
        int limit = a.Length > 1 ? I(a[1]) : int.MaxValue;
        bool last = a.Length > 2 && S(a[2]) == "last";
        var hits = new List<int>();
        for (int i = 0; i < m.Re.Length; i++) if (m.Re[i] != 0 || (m.Im != null && m.Im[i] != 0)) hits.Add(i);
        if (hits.Count > limit) hits = last ? hits.Skip(hits.Count - limit).ToList() : hits.Take(limit).ToList();
        bool row = m.Dims.Length == 2 && m.Dims[0] == 1 && m.Dims[1] != 1;
        int[] od = row ? new[] { 1, hits.Count } : new[] { hits.Count, 1 };
        if (m.Numel == 0 && m.Dims[0] == 0 && m.Dims[1] == 0) od = new[] { 0, 0 };
        if (nout <= 1) return One(new Mat(od, hits.Select(h => h + 1.0).ToArray()));
        int rows = m.Dims[0];
        var rr = hits.Select(h => (double)(h % rows + 1)).ToArray();
        var cc = hits.Select(h => (double)(h / rows + 1)).ToArray();
        var vv = hits.Select(h => m.Re[h]).ToArray();
        return new MValue[] { new Mat(od, rr), new Mat(od, cc), new Mat(m.Class, od, vv) };
    }

    // ---------------------------------------------------------------- unique / set operations
    static MValue[] UniqueFn(MValue[] a, int nout)
    {
        bool stable = a.Skip(1).Any(x => IsStr(x) && S(x) == "stable");
        bool first = a.Skip(1).Any(x => IsStr(x) && S(x) == "first");
        if (a[0] is MCell cell)
        {
            var strs = cell.Data.Select(e => S(e, "unique")).ToArray();
            var keys = stable ? strs.Distinct().ToArray() : strs.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToArray();
            var pos = keys.ToDictionary(k => k, k => keys.ToList().IndexOf(k));
            var iIdx = keys.Select(k => (double)(first || stable ? Array.IndexOf(strs, k) + 1 : Array.LastIndexOf(strs, k) + 1)).ToArray();
            var jIdx = strs.Select(s => (double)(pos[s] + 1)).ToArray();
            bool row = cell.Dims[0] == 1 && cell.Numel > 1;
            var items = keys.Select(k => (MValue)Mat.Str(k)).ToArray();
            foreach (var it in items) MValue.Bind(it);
            return new MValue[]
            {
                new MCell(row ? new[] { 1, items.Length } : new[] { items.Length, 1 }, items),
                Mat.Col(iIdx), Mat.Col(jIdx),
            };
        }
        var m = M(a[0], "unique");
        var vals = m.Re;
        var distinct = stable ? vals.Distinct().ToArray() : vals.Distinct().OrderBy(v => double.IsNaN(v) ? double.PositiveInfinity : v).ToArray();
        var dpos = new Dictionary<double, int>();
        for (int i = 0; i < distinct.Length; i++) dpos[distinct[i]] = i;
        var ii = distinct.Select(v => (double)((first || stable ? Array.IndexOf(vals, v) : Array.LastIndexOf(vals, v)) + 1)).ToArray();
        var jj = vals.Select(v => (double)(dpos[v] + 1)).ToArray();
        bool isRow = m.Dims.Length == 2 && m.Dims[0] == 1 && m.Numel > 0;
        int[] od = isRow ? new[] { 1, distinct.Length } : new[] { distinct.Length, 1 };
        if (m.Numel == 0) od = new[] { 0, 1 };
        var u = new Mat(m.Class, od, distinct);
        return new MValue[] { u, isRow ? Mat.Row(ii) : Mat.Col(ii), isRow ? Mat.Row(jj) : Mat.Col(jj) };
    }

    static MValue[] IsMemberFn(MValue[] a)
    {
        if (a[1] is MCell set)
        {
            var strs = set.Data.Select(e => e is Mat { IsChar: true } mm ? mm.AsString() : null).ToList();
            if (a[0] is MCell q)
            {
                var tf = new double[q.Numel]; var loc = new double[q.Numel];
                for (int i = 0; i < q.Numel; i++) { int p = strs.IndexOf(S(q.Data[i])); tf[i] = p >= 0 ? 1 : 0; loc[i] = p + 1; }
                return new MValue[] { new Mat(MClass.Logical, q.Dims, tf), new Mat(q.Dims, loc) };
            }
            int pos = strs.IndexOf(S(a[0]));
            return new MValue[] { Bool(pos >= 0), Num(pos + 1) };
        }
        var x = M(a[0]); var s = M(a[1]);
        var tf2 = new double[x.Numel]; var loc2 = new double[x.Numel];
        var lookup = new Dictionary<double, int>();
        for (int i = s.Numel - 1; i >= 0; i--) lookup[s.Re[i]] = i;
        for (int i = 0; i < x.Numel; i++) if (lookup.TryGetValue(x.Re[i], out int p)) { tf2[i] = 1; loc2[i] = p + 1; }
        return new MValue[] { new Mat(MClass.Logical, x.Dims, tf2), new Mat(x.Dims, loc2) };
    }

    static MValue[] SetOp(MValue[] a, string op)
    {
        if (a[0] is MCell || a[1] is MCell)
        {
            var x = A.CellStrings(a[0], op).ToList(); var y = A.CellStrings(a[1], op).ToList();
            IEnumerable<string> res = op switch
            {
                "setdiff" => x.Except(y),
                "union" => x.Union(y),
                _ => x.Intersect(y),
            };
            var items = res.Distinct().OrderBy(s => s, StringComparer.Ordinal).Select(s => (MValue)Mat.Str(s)).ToArray();
            foreach (var it in items) MValue.Bind(it);
            return One(new MCell(new[] { 1, items.Length }, items));
        }
        var p = M(a[0]); var q = M(a[1]);
        IEnumerable<double> r = op switch
        {
            "setdiff" => p.Re.Except(q.Re),
            "union" => p.Re.Union(q.Re),
            _ => p.Re.Intersect(q.Re),
        };
        var arr = r.Distinct().OrderBy(v => v).ToArray();
        bool col = p.Dims[1] == 1 && p.Numel > 1 && (op == "setdiff" || q.Dims[1] == 1);
        return One(col ? Mat.Col(arr) : Mat.Row(arr));
    }
}

