using System.Numerics;
using MatSharpLib.Runtime;
using NDSharp;

namespace MatSharpLib.NDSharpBridge;

/// <summary>Conversion between MatSharp's column-major <see cref="Mat"/> and NDSharp's <see cref="NDArray"/>.</summary>
public static class Bridge
{
    /// <summary>Column-major element strides for the given dims.</summary>
    static int[] ColumnMajorStrides(int[] dims)
    {
        var s = new int[dims.Length];
        int acc = 1;
        for (int i = 0; i < dims.Length; i++) { s[i] = acc; acc *= dims[i]; }
        return s;
    }

    /// <summary>
    /// Wraps a Mat as an NDArray. A real Mat shares its buffer (no copy: the NDArray is a column-major strided view),
    /// so the result must be treated as read-only. Complex Mats are copied into a Complex[] buffer.
    /// </summary>
    public static NDArray ToNd(Mat m)
    {
        var dims = (int[])m.Dims.Clone();
        var strides = ColumnMajorStrides(dims);
        if (m.Im == null) return new NDArray(DType.Float64, m.Re, dims, strides, 0, null);
        var z = new Complex[m.Re.Length];
        for (int i = 0; i < z.Length; i++) z[i] = new Complex(m.Re[i], m.Im[i]);
        return new NDArray(DType.Complex128, z, dims, strides, 0, null);
    }

    /// <summary>Copies an NDArray of any numeric dtype into a new (column-major) Mat of class double.</summary>
    public static Mat FromNd(NDArray a)
    {
        var dims = Dm.Norm(a.Shape.Length == 0 ? new[] { 1, 1 } : (int[])a.Shape.Clone());
        bool complex = a.DType.IsComplex();
        var c = a.Copy();                                            // C-contiguous, same dtype
        int n = c.Size;
        var re = new double[n];
        double[]? im = complex ? new double[n] : null;

        // iterate the C-order data and scatter into column-major positions
        int k = a.Shape.Length == 0 ? 1 : a.Shape.Length;
        var shape = a.Shape.Length == 0 ? new[] { 1 } : a.Shape;
        var cm = ColumnMajorStrides(shape);
        var ctr = new int[k];
        Complex[]? zs = complex ? c.Data<Complex>() : null;
        double[]? ds = complex ? null : (c.DType == DType.Float64 ? c.Data<double>() : c.AsType(DType.Float64).Data<double>());
        for (int i = 0; i < n; i++)
        {
            int dst = 0;
            for (int q = 0; q < k; q++) dst += ctr[q] * cm[q];
            if (complex) { re[dst] = zs![i].Real; im![dst] = zs[i].Imaginary; }
            else re[dst] = ds![i];
            for (int q = k - 1; q >= 0; q--) { if (++ctr[q] < shape[q]) break; ctr[q] = 0; }
        }
        return new Mat(MClass.Double, dims, re, im);
    }
}

