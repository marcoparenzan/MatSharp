// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MathemaSharp.Kernels;
using MatSharpLib.Runtime;
using MatSharpLib.Interpretation;
using static MatSharpLib.Interpretation.A;
namespace MatSharpLib.Kernels;

/// <summary>Routes the plain real-double calls of MATLAB's reductions and scans to the shared lane kernels of
/// <c>MathemaSharp.Kernels</c>. Anything else (integer, single, logical, char, complex, empty arrays, 'all', 'omitnan', 'native',
/// weight vectors, several dimensions) is handed to the builtin that was registered before, unchanged. This package is optional:
/// MatSharpLib does not reference the kernels, so an engine without <see cref="Register(Interp)"/> keeps its own builtins and gives the
/// same results. Call it after every other registration (it wraps the builtins that are there); the <c>matsharp</c> tool does.
/// MATLAB defaults chosen here: sum/prod/mean/median propagate NaN; min/max omit it; var/std divide by N-1 (w = 0) or N (w = 1), a lane
/// of one element gives 0; indices are 1-based.</summary>
public static class ReductionFunctions
{
    delegate MValue[]? Fast(MValue[] args, int nargout);

    sealed class Counter { public long Calls; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Interp, Counter> counters = new();

    /// <summary>Number of calls the kernels answered in <paramref name="it"/> (the others went to the original builtin). For tests and diagnostics.</summary>
    public static long KernelCalls(Interp it) => counters.TryGetValue(it, out var c) ? Interlocked.Read(ref c.Calls) : 0;

    public static void Register(MatEngine engine) => Register(engine.Interp);

    public static void Register(Interp it)
    {
        StatisticsFunctions.Register(it);
        var counter = counters.GetValue(it, _ => new Counter());
        Wrap(it, counter, "sum", (a, _) => Unary(a, (x, l, d) => Reductions.Sum<double>(x, l, d)));
        Wrap(it, counter, "prod", (a, _) => Unary(a, (x, l, d) => Reductions.Product<double>(x, l, d)));
        Wrap(it, counter, "mean", (a, _) => Unary(a, (x, l, d) => Reductions.Mean<double>(x, l, d)));
        Wrap(it, counter, "median", (a, _) => Unary(a, (x, l, d) => Reductions.Median<double>(x, l, d)));
        Wrap(it, counter, "range", (a, _) => Unary(a, (x, l, d) => Reductions.Range<double>(x, l, d, NanPolicy.Propagate)));
        Wrap(it, counter, "var", (a, _) => Spread(a, sqrt: false));
        Wrap(it, counter, "std", (a, _) => Spread(a, sqrt: true));
        Wrap(it, counter, "max", (a, n) => Extremum(a, n, max: true));
        Wrap(it, counter, "min", (a, n) => Extremum(a, n, max: false));
        Wrap(it, counter, "cumsum", (a, _) => Cumulative(a, ScanOp.Sum, NanPolicy.Propagate));
        Wrap(it, counter, "cumprod", (a, _) => Cumulative(a, ScanOp.Product, NanPolicy.Propagate));
        Wrap(it, counter, "cummax", (a, _) => Cumulative(a, ScanOp.Max, NanPolicy.Omit));
        Wrap(it, counter, "cummin", (a, _) => Cumulative(a, ScanOp.Min, NanPolicy.Omit));
        Wrap(it, counter, "diff", (a, _) => Difference(a));
    }

    static void Wrap(Interp it, Counter counter, string name, Fast fast)
    {
        var old = it.Builtins[name];
        it.Builtins[name] = (i, a, n) =>
        {
            // Only min and max answer more than one output here; var, std, cummax, cummin, ... return the mean, the indices, ... through the original builtin.
            var r = n > 1 && name is not ("max" or "min") ? null : fast(a, n);
            if (r is null) return old(i, a, n);
            Interlocked.Increment(ref counter.Calls);
            return r;
        };
    }

    /// <summary>A non-empty real double array: the only input these kernels take.</summary>
    static bool Plain(MValue v, out Mat x)
    {
        x = (v as Mat)!;
        return x is { Class: MClass.Double, Im: null } && x.Numel > 0;
    }

    /// <summary>A real scalar dimension argument, converted to a 0-based dimension; false for anything else.</summary>
    static bool DimArgument(MValue v, out int dim)
    {
        dim = 0;
        if (v is not Mat { Class: MClass.Double, Im: null } d || d.Numel != 1) return false;
        double q = d.Re[0];
        if (q < 1 || q != Math.Floor(q) || q > 1000) return false;
        dim = (int)q - 1;
        return true;
    }

    static int DefaultDim(Mat x)
    {
        for (int i = 0; i < x.Dims.Length; i++) if (x.Dims[i] != 1) return i;
        return 0;
    }

    static int[] ReducedDims(Mat x, int dim)
    {
        var od = new int[Math.Max(x.Dims.Length, dim + 1)];
        for (int i = 0; i < od.Length; i++) od[i] = i < x.Dims.Length ? x.Dims[i] : 1;
        od[dim] = 1;
        return od;
    }

    delegate void Kernel(double[] source, Lane lane, double[] result);

    static MValue[]? Unary(MValue[] a, Kernel kernel)
    {
        if (a.Length is < 1 or > 2 || !Plain(a[0], out var x)) return null;
        int dim = DefaultDim(x);
        if (a.Length == 2 && !DimArgument(a[1], out dim)) return null;
        var lane = Lane.ForColumnMajorDim(x.Dims, dim);
        var res = new double[lane.Count];
        kernel(x.Re, lane, res);
        return One(new Mat(MClass.Double, ReducedDims(x, dim), res));
    }

    static MValue[]? Spread(MValue[] a, bool sqrt)
    {
        if (a.Length is < 1 or > 3 || !Plain(a[0], out var x)) return null;
        int ddof = 1;
        if (a.Length >= 2 && a[1].Numel > 0)
        {
            if (a[1] is not Mat { Class: MClass.Double, Im: null, Numel: 1 } w || (w.Re[0] != 0 && w.Re[0] != 1)) return null;
            ddof = 1 - (int)w.Re[0];
        }
        int dim = DefaultDim(x);
        if (a.Length == 3 && !DimArgument(a[2], out dim)) return null;
        var lane = Lane.ForColumnMajorDim(x.Dims, dim);
        var res = new double[lane.Count];
        if (lane.Length > 1)
        {
            if (sqrt) Reductions.StandardDeviation<double>(x.Re, lane, res, ddof);
            else Reductions.Variance<double>(x.Re, lane, res, ddof);
        }   // a lane of one element gives 0, MATLAB's rule for both w = 0 and w = 1
        return One(new Mat(MClass.Double, ReducedDims(x, dim), res));
    }

    static MValue[]? Extremum(MValue[] a, int nargout, bool max)
    {
        if (nargout > 2 || a.Length is not (1 or 3) || !Plain(a[0], out var x)) return null;
        int dim = DefaultDim(x);
        if (a.Length == 3 && (a[1].Numel != 0 || !DimArgument(a[2], out dim))) return null;
        var lane = Lane.ForColumnMajorDim(x.Dims, dim);
        var values = new double[lane.Count];
        var indices = new int[lane.Count];
        if (max) Reductions.Max<double>(x.Re, lane, values, indices, NanPolicy.Omit);
        else Reductions.Min<double>(x.Re, lane, values, indices, NanPolicy.Omit);
        var od = ReducedDims(x, dim);
        var result = new Mat(MClass.Double, od, values);
        if (nargout < 2) return One(result);
        var positions = new double[indices.Length];
        for (int i = 0; i < positions.Length; i++) positions[i] = indices[i] + 1;
        return new MValue[] { result, new Mat(od, positions) };
    }

    static MValue[]? Cumulative(MValue[] a, ScanOp op, NanPolicy nan)
    {
        if (a.Length is < 1 or > 2 || !Plain(a[0], out var x)) return null;
        int dim = DefaultDim(x);
        if (a.Length == 2 && !DimArgument(a[1], out dim)) return null;
        var lane = Lane.ForColumnMajorDim(x.Dims, dim);
        var res = new double[x.Re.Length];
        Scans.Scan<double>(x.Re, lane, res, op, ScanDirection.Forward, nan);
        return One(new Mat(MClass.Double, x.Dims, res));
    }

    static MValue[]? Difference(MValue[] a)
    {
        if (a.Length is < 1 or > 3 || !Plain(a[0], out var x)) return null;
        int order = 1;
        if (a.Length >= 2 && a[1].Numel > 0)
        {
            if (a[1] is not Mat { Class: MClass.Double, Im: null, Numel: 1 } o || o.Re[0] < 1 || o.Re[0] != Math.Floor(o.Re[0]) || o.Re[0] > 1000) return null;
            order = (int)o.Re[0];
        }
        int dim = DefaultDim(x);
        if (a.Length == 3 && !DimArgument(a[2], out dim)) return null;
        var lane = Lane.ForColumnMajorDim(x.Dims, dim);
        if (order >= lane.Length) return null;   // MATLAB continues along the next dimension: left to the original builtin
        var outLane = new Lane(lane.Length - order, lane.Inner, lane.Outer);
        var res = new double[outLane.Total];
        Scans.Difference<double>(x.Re, lane, res, order);
        var od = ReducedDims(x, dim);
        od[dim] = outLane.Length;
        return One(new Mat(MClass.Double, od, res));
    }
}
