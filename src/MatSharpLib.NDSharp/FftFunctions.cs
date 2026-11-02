using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using NDSharp;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.NDSharpBridge;

/// <summary>Registers the NDSharp-backed functions into an interpreter: <c>fft ifft fft2 ifft2 fftn ifftn fftshift ifftshift</c>, and the general <c>eig</c> / <c>roots</c> / <c>poly</c>.</summary>
public static class NDSharpFunctions
{
    public static void Register(MatEngine engine) => Register(engine.Interp);

    public static void Register(Interp it)
    {
        var r = new Reg(it);

        // fft(x), fft(x, n), fft(x, n, dim): along the first non-singleton dimension by default
        r.F("fft", a => Transform(a, inverse: false));
        r.F("ifft", a => Transform(a, inverse: true));

        r.F("fft2", a => Transform2(a, inverse: false));
        r.F("ifft2", a => Transform2(a, inverse: true));
        r.F("fftn", a => Bridge.FromNd(Fft.FFTN(Bridge.ToNd(M(a[0], "fftn")))));
        r.F("ifftn", a => Tidy(Bridge.FromNd(Fft.IFFTN(Bridge.ToNd(M(a[0], "ifftn"))))));

        r.F("fftshift", a => Shift(a, inverse: false));
        r.F("ifftshift", a => Shift(a, inverse: true));

        EigFunctions.Register(it);
        MathemaFunctions.Register(it);
        ReductionFunctions.Register(it);
    }

    static int FirstNonSingleton(Mat m)
    {
        for (int i = 0; i < m.Dims.Length; i++) if (m.Dims[i] != 1) return i;
        return 0;
    }

    static MValue Transform(MValue[] a, bool inverse)
    {
        string fn = inverse ? "ifft" : "fft";
        var m = M(a[0], fn);
        int? n = a.Length > 1 && a[1].Numel > 0 ? I(a[1], fn) : null;
        int dim = a.Length > 2 ? I(a[2], fn) - 1 : FirstNonSingleton(m);
        if (dim < 0) throw new MatException($"MATLAB:{fn}:invalidDim", "Dimension argument must be a positive integer scalar.");
        // dimensions beyond ndims are singleton: NDArray needs them to exist
        if (dim >= m.Dims.Length)
            m = (Mat)m.Reshape(Enumerable.Range(0, dim + 1).Select(i => i < m.Dims.Length ? m.Dims[i] : 1).ToArray());
        var nd = Bridge.ToNd(m);
        var res = inverse ? Fft.IFFT(nd, n, dim) : Fft.FFT(nd, n, dim);
        var o = Bridge.FromNd(res);
        return inverse ? Tidy(o) : Ops.Normalize(o);
    }

    static MValue Transform2(MValue[] a, bool inverse)
    {
        var m = M(a[0], inverse ? "ifft2" : "fft2");
        if (m.Dims.Length != 2) throw new MatException("MATLAB:fft2:ndims", "Input must be a 2-D array.");
        var nd = Bridge.ToNd(m);
        int[]? s = a.Length >= 3 ? new[] { I(a[1]), I(a[2]) } : null;
        var res = inverse ? Fft.IFFT2(nd, s) : Fft.FFT2(nd, s);
        var o = Bridge.FromNd(res);
        return inverse ? Tidy(o) : Ops.Normalize(o);
    }

    static MValue Shift(MValue[] a, bool inverse)
    {
        var m = M(a[0], "fftshift");
        int[]? axes = a.Length > 1 ? new[] { I(a[1]) - 1 } : null;
        var nd = Bridge.ToNd(m);
        var res = inverse ? Fft.IFFTShift(nd, axes) : Fft.FFTShift(nd, axes);
        var o = Bridge.FromNd(res);
        return new Mat(m.Class, o.Dims, o.Re, o.Im);
    }

    /// <summary>Inverse transforms of conjugate-symmetric spectra are real: drop rounding-level imaginary parts.</summary>
    static Mat Tidy(Mat m)
    {
        if (m.Im == null) return m;
        double scale = 0;
        foreach (var x in m.Re) scale = Math.Max(scale, Math.Abs(x));
        foreach (var x in m.Im) scale = Math.Max(scale, Math.Abs(x));
        double tol = 64 * 2.220446049250313e-16 * Math.Max(scale, 1e-300);
        foreach (var x in m.Im) if (Math.Abs(x) > tol) return m;
        m.Im = null;
        return m;
    }
}


