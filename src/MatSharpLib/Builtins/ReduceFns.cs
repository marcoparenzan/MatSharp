using System.Numerics;
using MathemaSharp.Kernels;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Reductions and scans along a dimension, extrema, sorting, searching and set operations.</summary>
public static class ReduceFns
{
    internal static Lane LaneOf(int[] dims, int dim) => Lane.ForColumnMajorDim(dims, dim);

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

    /// <summary>When set (by the "omitnan" option), the reductions leave NaN values out.</summary>
    [ThreadStatic] internal static bool OmitNan;

    /// <summary>Set by the "includenan" option; only <c>range</c>, which leaves NaN out by default, needs to know.</summary>
    [ThreadStatic] internal static bool IncludeNan;

    /// <summary>The output type option of the call being reduced: "double", "native", "default" or none.</summary>
    [ThreadStatic] internal static string? OutputType;

    static NanPolicy Nan => OmitNan ? NanPolicy.Omit : NanPolicy.Propagate;

    /// <summary>The class of a result: "double" and "native" say it, otherwise it is <paramref name="byDefault"/>.</summary>
    static MClass Output(Mat m, MClass byDefault) => OutputType switch
    {
        "double" => MClass.Double,
        "native" when !m.IsLogical && !m.IsChar => m.Class,
        _ => byDefault,
    };

    /// <summary>With "double" single data is accumulated in double.</summary>
    static Mat Widen(Mat m) => OutputType == "double" && m.Class == MClass.Single ? new Mat(MClass.Double, m.Dims, m.Re, m.Im) : m;

    static int[] Reduced(int[] dims, int dim)
    {
        var od = new int[Math.Max(dims.Length, dim + 1)];
        for (int i = 0; i < od.Length; i++) od[i] = i < dims.Length ? dims[i] : 1;
        od[dim] = 1;
        return od;
    }

    static void Saturate(double[] values, MClass rc)
    {
        if (rc != MClass.Double && rc != MClass.Logical) for (int i = 0; i < values.Length; i++) values[i] = Mat.Sat(rc, values[i]);
    }

    /// <summary>The array and the 0-based dimension a reduction works on: 'all' flattens, and by default the first dimension that is not 1.</summary>
    static (Mat, int) Along(Mat m, int dim)
    {
        if (dim == -2) return (Flat(m), 0);
        return (m, dim >= 0 ? dim : DefaultDim(m));
    }

    /// <summary>[] reduced without a dimension gives a scalar.</summary>
    static bool IsBareEmpty(Mat m, int dim) => dim == -1 && m.Dims is [0, 0];

    /// <summary>Reduces the real part of <paramref name="m"/> along a dimension, in the precision of its class.</summary>
    static Mat Reduce<TFunction>(Mat m, int dim, TFunction function, MClass rc) where TFunction : struct, ILaneFunction
    {
        int[] od; Lane lane;
        if (IsBareEmpty(m, dim)) { od = Mat.D11; lane = Lane.Flat(0); }
        else
        {
            (m, dim) = Along(m, dim);
            od = Reduced(m.Dims, dim);
            lane = LaneOf(m.Dims, dim);
        }
        var res = Numeric.Apply(m.Re, lane, lane.Count, m.Class == MClass.Single, function);
        Saturate(res, rc);
        return new Mat(rc, od, res);
    }

    /// <summary>A reduction defined on complex values (sum and mean part by part).</summary>
    static Mat ByParts<TFunction>(Mat m, int dim, TFunction function, MClass rc) where TFunction : struct, ILaneFunction
    {
        var re = Reduce(m, dim, function, rc);
        if (m.Im == null) return re;
        var im = Reduce(new Mat(m.Class, m.Dims, m.Im), dim, function, rc);
        return Ops.Normalize(new Mat(re.Class, re.Dims, re.Re, im.Re));
    }

    static Mat ComplexProduct(Mat m, int dim, MClass rc)
    {
        int[] od; Lane lane;
        if (IsBareEmpty(m, dim)) { od = Mat.D11; lane = Lane.Flat(0); }
        else { (m, dim) = Along(m, dim); od = Reduced(m.Dims, dim); lane = LaneOf(m.Dims, dim); }
        var re = new double[lane.Count]; var im = new double[lane.Count];
        if (m.Class == MClass.Single) Product<float>(m, lane, re, im); else Product<double>(m, lane, re, im);
        return Ops.Normalize(new Mat(rc, od, re, im));
    }

    static Complex<T>[] Values<T>(Mat m) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        var z = new Complex<T>[m.Re.Length];
        for (int i = 0; i < z.Length; i++) z[i] = new(T.CreateTruncating(m.Re[i]), T.CreateTruncating(m.Im![i]));
        return z;
    }

    static void Product<T>(Mat m, Lane lane, double[] re, double[] im) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        var result = new Complex<T>[lane.Count];
        Reductions.Product<Complex<T>>(Values<T>(m), lane, result, OmitNan ? NanPolicy.Omit : NanPolicy.Propagate);
        for (int i = 0; i < result.Length; i++) { re[i] = double.CreateTruncating(result[i].Real); im[i] = double.CreateTruncating(result[i].Imaginary); }
    }

    /// <summary>The second argument of var and std: 0 (divide by n − 1), 1 (divide by n) or a weight for each element.</summary>
    static Mat Spread(MValue[] a, bool squareRoot)
    {
        var m = M(a[0], squareRoot ? "std" : "var");
        int dim = DimArg(a, 2);
        if (a.Length <= 1 || a[1].Numel <= 1) return Spread(m, dim, a.Length > 1 && a[1].Numel > 0 ? I(a[1]) : 0, squareRoot);
        var weights = M(a[1]).Re;
        var (x, along) = Along(m, dim);
        if (x.Im != null || (weights.Length != LaneOf(x.Dims, along).Length && weights.Length != x.Re.Length) || weights.Any(w => !(w >= 0)))
            throw new MatException("MATLAB:var:invalidWgts", "The weights must be non-negative, one for each element or one for each element along the dimension, and the data real.");
        return Reduce(x, along, new WeightedSpreadOf(weights, squareRoot, Nan), FloatClass(x));
    }

    /// <summary>var and std; the variance of complex data is that of the real part plus that of the imaginary part.</summary>
    static Mat Spread(Mat m, int dim, int w, bool squareRoot)
    {
        var rc = FloatClass(m);
        int ddof = w == 1 ? 0 : 1;
        if (m.Im == null) return Reduce(m, dim, new SpreadOf(ddof, squareRoot, Nan), rc);
        var re = Reduce(m, dim, new SpreadOf(ddof, false, Nan), rc);
        var im = Reduce(new Mat(m.Class, m.Dims, m.Im), dim, new SpreadOf(ddof, false, Nan), rc);
        for (int i = 0; i < re.Re.Length; i++) re.Re[i] += im.Re[i];
        if (squareRoot) for (int i = 0; i < re.Re.Length; i++) re.Re[i] = Math.Sqrt(re.Re[i]);
        Saturate(re.Re, rc);
        return re;
    }

    /// <summary><c>any</c> and <c>all</c>. A NaN is not counted by any and does not spoil all.</summary>
    static Mat Truth(Mat m, int dim, bool all)
    {
        int[] od; Lane lane;
        if (IsBareEmpty(m, dim)) { od = Mat.D11; lane = Lane.Flat(0); }
        else { (m, dim) = Along(m, dim); od = Reduced(m.Dims, dim); lane = LaneOf(m.Dims, dim); }
        var values = m.Re;
        if (m.Im != null) values = m.Re.Select((x, i) => x != 0 || m.Im[i] != 0 ? 1.0 : 0.0).ToArray();
        var result = new bool[lane.Count];
        if (all) Reductions.All<double>(values, lane, result, nanIsNonZero: true);
        else Reductions.Any<double>(values, lane, result, nanIsNonZero: false);
        return new Mat(MClass.Logical, od, result.Select(b => b ? 1.0 : 0.0).ToArray());
    }

    /// <summary>cumsum and cumprod. Integers saturate, single is computed in single, complex values stay complex.</summary>
    static Mat Cumulative(Mat m, int dim, ScanOp op)
    {
        if (dim < 0) dim = DefaultDim(m);
        var lane = LaneOf(m.Dims, dim);
        var rc = m.IsInteger || m.Class == MClass.Single ? m.Class : MClass.Double;
        bool single = m.Class == MClass.Single;
        if (m.Im != null && op == ScanOp.Product)
        {
            var re = new double[m.Re.Length]; var im = new double[m.Re.Length];
            if (single) Scan<float>(m, lane, re, im); else Scan<double>(m, lane, re, im);
            return Ops.Normalize(new Mat(rc, m.Dims, re, im));
        }
        var res = Numeric.Apply(m.Re, lane, m.Re.Length, single, new ScanOf(op));
        Saturate(res, rc);
        if (m.Im == null) return new Mat(rc, m.Dims, res);
        return Ops.Normalize(new Mat(rc, m.Dims, res, Numeric.Apply(m.Im, lane, m.Im.Length, single, new ScanOf(op))));
    }

    static void Scan<T>(Mat m, Lane lane, double[] re, double[] im) where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        var result = new Complex<T>[m.Re.Length];
        Scans.CumulativeProduct<Complex<T>>(Values<T>(m), lane, result);
        for (int i = 0; i < result.Length; i++) { re[i] = double.CreateTruncating(result[i].Real); im[i] = double.CreateTruncating(result[i].Imaginary); }
    }

    static MClass FloatClass(Mat m) => m.Class == MClass.Single ? MClass.Single : MClass.Double;

    public static void Register(Reg r)
    {
        r.F("sum", a =>
        {
            var m = M(a[0], "sum");
            // sum and prod of integers give double unless "native" is asked for, as Octave
            return ByParts(Widen(m), DimArg(a, 1), new SumOf(Nan), Output(m, FloatClass(m)));
        });
        r.F("prod", a =>
        {
            var m = M(a[0], "prod");
            var rc = Output(m, FloatClass(m));
            return m.Im == null ? Reduce(Widen(m), DimArg(a, 1), new ProductOf(Nan), rc) : ComplexProduct(Widen(m), DimArg(a, 1), rc);
        });
        r.F("mean", a =>
        {
            var m = M(a[0], "mean");
            var rc = Output(m, FloatClass(m));
            // Octave accumulates the mean of single data in double (its sum of single data stays in single)
            if (m.Class == MClass.Single) m = new Mat(MClass.Double, m.Dims, m.Re, m.Im);
            return ByParts(m, DimArg(a, 1), new MeanOf(Nan), rc);
        });
        r.F("median", a =>
        {
            var m = M(a[0], "median");
            if (m.Im != null) throw new MatException("MATLAB:UndefinedFunction", "The median of complex values is not supported.");
            // Octave: an integer median stays in its class unless "double" or "default" is given
            if (m.IsInteger && OutputType is "double" or "default")
            {
                var rounded = Reduce(m, DimArg(a, 1), new MedianOf(Nan), m.Class);
                return new Mat(MClass.Double, rounded.Dims, rounded.Re);
            }
            return Reduce(Widen(m), DimArg(a, 1), new MedianOf(Nan), Output(m, m.IsInteger ? m.Class : FloatClass(m)));
        });
        r.F("var", a => Spread(a, squareRoot: false));
        r.F("std", a => Spread(a, squareRoot: true));
        r.F("range", a => { var m = M(a[0]); return Reduce(m, DimArg(a, 1), new RangeOf(IncludeNan ? NanPolicy.Propagate : NanPolicy.Omit), m.IsInteger ? m.Class : FloatClass(m)); });
        r.F("any", a => Truth(M(a[0], "any"), DimArg(a, 1), all: false));
        r.F("all", a => Truth(M(a[0], "all"), DimArg(a, 1), all: true));
        r.F("cumsum", a => Cumulative(M(a[0]), DimArg(a, 1), ScanOp.Sum));
        r.F("cumprod", a => Cumulative(M(a[0]), DimArg(a, 1), ScanOp.Product));
        // mode, cummax and cummin, with all their outputs, are in OctaveFns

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
            return Reduce(prod, -1, new SumOf(Nan), MClass.Double);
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
            var y = M(a[^1]);
            var x = a.Length > 1 ? M(a[0]) : null;
            bool single = y.Class == MClass.Single || x?.Class == MClass.Single;
            var value = Numeric.Apply(y.Re, Lane.Flat(y.Numel), 1, single, new TrapezoidOf(x?.Re));
            return new Mat(single ? MClass.Single : MClass.Double, Mat.D11, value);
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
            var counts = new long[Statistics.HistogramBins(edges.Numel, HistogramLastBin.ExactLastEdge)];
            Statistics.Histogram<double>(x.Re, Lane.Flat(x.Numel), edges.Re, counts, HistogramLastBin.ExactLastEdge);
            return new Mat(edges.Dims, counts.Select(c => (double)c).ToArray());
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
            var longer = x.Numel > y.Numel ? x : y;   // the longer factor gives the orientation, the second one when they are equal
            bool col = longer.Dims[1] == 1 && longer.Numel > 1;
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
        var lane = LaneOf(m.Dims, dim);
        if (lane.Length <= 1) return new Mat(m.Class, ZeroAlong(m.Dims, dim), Array.Empty<double>());
        var nd = (int[])m.Dims.Clone();
        nd[dim] = lane.Length - 1;
        var rc = m.IsInteger || m.Class == MClass.Single ? m.Class : MClass.Double;
        double[] Apply(double[] part)
        {
            var res = Numeric.Apply(part, lane, Dm.Numel(nd), m.Class == MClass.Single, new DifferenceOf(1));
            Saturate(res, rc);
            return res;
        }
        return m.Im == null ? new Mat(rc, nd, Apply(m.Re)) : Ops.Normalize(new Mat(rc, nd, Apply(m.Re), Apply(m.Im)));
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
        if (ln.Length == 0) { od[dim] = 0; return new MValue[] { new Mat(x.Class, od, Array.Empty<double>()), new Mat(od, Array.Empty<double>()) }; }
        od[dim] = 1;
        var vals = new double[ln.Inner * ln.Outer];
        var idxs = new double[vals.Length];
        double[]? ims = x.Im != null ? new double[vals.Length] : null;
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Length * ln.Inner + i;
                int best = -1;
                for (int q = 0; q < ln.Length; q++)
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
        var ord = new int[ln.Length];
        for (int o = 0; o < ln.Outer; o++)
            for (int i = 0; i < ln.Inner; i++)
            {
                int b = o * ln.Length * ln.Inner + i;
                for (int q = 0; q < ln.Length; q++) ord[q] = q;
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
                for (int q = 0; q < ln.Length; q++)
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

