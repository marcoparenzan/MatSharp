// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MathemaSharp.Kernels;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Kernels;

/// <summary>MATLAB/Octave functions that exist only with the kernels package: <c>quantile</c> and <c>prctile</c> (on <see cref="Statistics.Quantile{T}"/>) and
/// <c>gradient</c> (on <see cref="Statistics.Gradient{T}(ReadOnlySpan{T}, Lane, T, Span{T})"/>, vectors and matrices, scalar or coordinate spacing, central differences as Octave).
/// MatSharp itself does not have them, so an engine that never calls <see cref="Register(Interp)"/> works as before and reports them as undefined.
/// Defaults as Octave: probabilities <c>[0 .25 .5 .75 1]</c>, the first non-singleton dimension, method 5 (Hazen); NaN values are ignored.
/// Real double, single and integer input is handled (single gives single, integers give double, as Octave); logical, char and complex input are errors.
/// Methods 1 to 9 of Hyndman and Fan are available. A scalar integer P of 2 or more asks for that many equidistant quantiles, (1:P)/(P+1), as Octave. For a vector the result has the orientation of P, as in Octave;
/// for an array the probabilities lie along the chosen dimension.</summary>
public static class StatisticsFunctions
{
    public static void Register(Interp it)
    {
        var r = new Reg(it);
        r.F("quantile", a => Quantile(a, 1.0, "quantile"));
        r.F("prctile", a => Quantile(a, 100.0, "prctile"));
        r.N("gradient", (_, a, nargout) => Gradient(a, nargout));
    }

    // ------------------------------------------------------------------ gradient

    static MValue[] Gradient(MValue[] a, int nargout)
    {
        const string fn = "gradient";
        if (a.Length < 1) throw Err(fn, "invalid number of arguments");
        var m = M(a[0], fn);
        if (m.Class is not (MClass.Double or MClass.Single) || m.Im is not null) throw Err(fn, "M must be a floating point vector or array");
        bool single = m.Class == MClass.Single;
        if (m.Numel == 1) return One(new Mat(m.Class, [1, 1], [0.0]));
        bool vector = m.Dims[0] == 1 || m.Dims[1] == 1;
        // Octave: for a vector, one output along the vector; for a matrix [dx, dy], dx along the columns (dim 2), dy along the rows (dim 1).
        // For an array of N dimensions: [dx, dy, dz, ...] along dimensions 2, 1, 3, 4, ...
        int[] dims = vector ? [m.Dims[0] == 1 ? 1 : 0] : Enumerable.Range(0, m.Dims.Length).Select(i => i == 0 ? 1 : i == 1 ? 0 : i).ToArray();
        int outputs = nargout <= 1 ? 1 : nargout;
        if (outputs > dims.Length) throw Err(fn, "too many output arguments");
        var spacing = new MValue?[dims.Length];
        if (vector)
        {
            if (a.Length > 3) throw Err(fn, "invalid number of arguments");
            if (a.Length >= 2) spacing[0] = a[1];   // Octave takes the first spacing argument for a vector and ignores the others
        }
        else if (a.Length == 2)
        {
            if (a[1].Numel != 1) throw Err(fn, "a single spacing argument for an array must be a scalar");
            for (int i = 0; i < spacing.Length; i++) spacing[i] = a[1];
        }
        else if (a.Length > 2)
        {
            if (a.Length - 1 != dims.Length) throw Err(fn, "give one spacing argument per dimension");
            for (int i = 0; i < spacing.Length; i++) spacing[i] = a[1 + i];
        }

        var results = new MValue[outputs];
        for (int o = 0; o < outputs; o++)
        {
            int dim = dims[o];
            int n = m.Dims[dim];
            var lane = Lane.ForColumnMajorDim(m.Dims, dim);
            var dst = new double[m.Numel];
            if (n >= 2)
            {
                var sp = spacing[o];
                if (single) RunSingle(m, lane, sp, dst, fn, n); else RunDouble(m, lane, sp, dst, fn, n);
            }
            results[o] = new Mat(m.Class, (int[])m.Dims.Clone(), dst);
        }
        return results;
    }

    static void RunDouble(Mat m, Lane lane, MValue? spacing, double[] dst, string fn, int n)
    {
        if (spacing is null) { Statistics.Gradient<double>(m.Re, lane, 1.0, dst); return; }
        var sp = M(spacing, fn);
        if (sp.Numel == 1) { Statistics.Gradient<double>(m.Re, lane, sp.Re[0], dst); return; }
        if (sp.Numel != n) throw Err(fn, "spacing vectors must have as many elements as M has along that dimension");
        Statistics.Gradient<double>(m.Re, lane, sp.Re, dst, GradientScheme.Central);
    }

    static void RunSingle(Mat m, Lane lane, MValue? spacing, double[] dst, string fn, int n)
    {
        var src = m.Re.Select(v => (float)v).ToArray();
        var res = new float[dst.Length];
        if (spacing is null) Statistics.Gradient<float>(src, lane, 1f, res);
        else
        {
            var sp = M(spacing, fn);
            if (sp.Numel == 1) Statistics.Gradient<float>(src, lane, (float)sp.Re[0], res);
            else if (sp.Numel != n) throw Err(fn, "spacing vectors must have as many elements as M has along that dimension");
            else Statistics.Gradient<float>(src, lane, sp.Re.Select(v => (float)v).ToArray(), res, GradientScheme.Central);
        }
        for (int i = 0; i < res.Length; i++) dst[i] = res[i];
    }

    static QuantileMethod MethodOf(int number, string fn) => number switch
    {
        1 => QuantileMethod.InvertedCdf,
        2 => QuantileMethod.AveragedInvertedCdf,
        4 => QuantileMethod.InterpolatedInvertedCdf,
        5 => QuantileMethod.Hazen,
        6 => QuantileMethod.Weibull,
        7 => QuantileMethod.Linear,
        8 => QuantileMethod.MedianUnbiased,
        9 => QuantileMethod.NormalUnbiased,
        3 => QuantileMethod.ClosestObservation,
        _ => throw Err(fn, "METHOD must be an integer between 1 and 9"),
    };

    static MValue Quantile(MValue[] a, double scale, string fn)
    {
        if (a.Length is < 1 or > 4) throw Err(fn, "invalid number of arguments");
        var x = M(a[0], fn);
        if (x.Class is MClass.Logical or MClass.Char || x.Im is not null) throw Err(fn, "X must be a real numeric array");

        double[] p = [0, 0.25, 0.5, 0.75, 1];
        bool pIsColumn = false;
        if (a.Length >= 2 && a[1].Numel > 0)
        {
            var pm = M(a[1], fn);
            if (pm.Class is MClass.Logical or MClass.Char || pm.Im is not null || pm.Dims.Length > 2 || (pm.Dims[0] > 1 && pm.Dims[1] > 1)) throw Err(fn, "P must be a real numeric vector");
            p = pm.Re.Select(v => v / scale).ToArray();
            if (scale == 1.0 && pm.Numel == 1 && pm.Re[0] >= 2 && pm.Re[0] == Math.Floor(pm.Re[0]) && pm.Re[0] <= 1_000_000)
            {
                int count = (int)pm.Re[0];   // quantile (x, N): N equidistant quantiles
                p = Enumerable.Range(1, count).Select(k => k / (count + 1.0)).ToArray();
            }
            pIsColumn = pm.Dims.Length == 2 && pm.Dims[1] == 1 && pm.Dims[0] > 1;
        }
        if (p.Any(v => !(v >= 0 && v <= 1))) throw Err(fn, scale == 1.0 ? "P must be in the range [0, 1]" : "P must be in the range [0, 100]");

        int dim = 0;
        for (int i = 0; i < x.Dims.Length; i++) if (x.Dims[i] != 1) { dim = i; break; }
        if (a.Length >= 3 && a[2].Numel > 0)
        {
            double d = D(a[2], fn);
            if (d < 1 || d != Math.Floor(d) || d > 1000) throw Err(fn, "DIM must be a positive integer");
            dim = (int)d - 1;
        }
        int methodNumber = 5;
        if (a.Length == 4 && a[3].Numel > 0) methodNumber = (int)D(a[3], fn);
        var method = MethodOf(methodNumber, fn);

        bool isVector = x.Dims.Length == 2 && (x.Dims[0] == 1 || x.Dims[1] == 1) && x.Numel > 1 && dim < 2 && x.Dims[dim] > 1;   // quantiles taken along the vector itself
        var lane = Lane.ForColumnMajorDim(x.Dims, dim);
        var tmp = new double[p.Length * lane.Count];
        if (x.Numel > 0)
        {
            if (x.Class == MClass.Single)
            {
                var xs = x.Re.Select(v => (float)v).ToArray();
                var ts = new float[tmp.Length];
                Statistics.Quantile<float>(xs, lane, p, ts, method, NanPolicy.Omit);
                for (int i = 0; i < ts.Length; i++) tmp[i] = ts[i];
            }
            else Statistics.Quantile<double>(x.Re, lane, p, tmp, method, NanPolicy.Omit);
        }
        else for (int i = 0; i < tmp.Length; i++) tmp[i] = double.NaN;

        // The kernel writes probability-major (tmp[j * lanes + l]); MATLAB puts the probabilities along the chosen dimension.
        var od = new int[Math.Max(x.Dims.Length, dim + 1)];
        for (int i = 0; i < od.Length; i++) od[i] = i < x.Dims.Length ? x.Dims[i] : 1;
        od[dim] = p.Length;
        var res = new double[tmp.Length];
        for (int l = 0; l < lane.Count; l++)
        {
            int outer = l / lane.Inner, inner = l % lane.Inner;
            for (int j = 0; j < p.Length; j++) res[outer * p.Length * lane.Inner + j * lane.Inner + inner] = tmp[j * lane.Count + l];
        }
        if (x.Dims.Length == 2 && x.Dims[0] == 0 && x.Dims[1] == 0) return new Mat(MClass.Double, [1, 1], [double.NaN]);   // Octave: the quantile of [] is the scalar NaN
        if (isVector) od = pIsColumn ? [p.Length, 1] : [1, p.Length];                                                      // Octave: a vector gives a result oriented like P
        return new Mat(x.Class == MClass.Single ? MClass.Single : MClass.Double, od, res);
    }
}
