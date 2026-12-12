// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MathemaSharp.Arrays;
using MatSharpLib.Runtime;

namespace MatSharpLib.NDSharpBridge;

/// <summary>Explicit zero-copy interop for real, dense class-double Mat storage.
/// Shared writes bypass interpreter copy-on-write and require external synchronization.
/// No numeric conversion is performed; all floating-point bit patterns are preserved.</summary>
public static class MatArrayViews
{
    /// <summary>Exports a real dense double Mat as a column-major view with snapshot metadata.
    /// Complex, sparse-flagged and non-double matrices are rejected to avoid losing semantics.</summary>
    public static NDArray<double> ToView(Mat matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Class != MClass.Double || matrix.Im != null || matrix.Sparse)
            throw new ArgumentException("Only real dense class-double Mat storage is supported.", nameof(matrix));
        var strides = ColumnStrides(matrix.Dims);
        return new NDArray<double>(matrix.Re, matrix.Dims, strides);
    }

    /// <summary>Imports a whole-buffer column-major view as a real dense double Mat without copying.
    /// Offset must be zero, logical size must equal buffer length, and nonsingleton strides must
    /// be column-major. Arbitrary slices, broadcasts and reversals require the existing copying bridge.
    /// Rank zero becomes 1x1; rank one is explicitly imported as a row vector.</summary>
    public static Mat FromView(NDArray<double> view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.Offset != 0 || view.Size != view.Buffer.Length)
            throw new ArgumentException("Mat requires whole-buffer storage with zero offset.", nameof(view));
        var strides = ColumnStrides(view.Shape);
        if (view.Size != 0)
            for (int axis = 0; axis < view.Rank; axis++)
                if (view.Shape[axis] > 1 && view.Strides[axis] != strides[axis])
                    throw new ArgumentException("Mat requires column-major storage.", nameof(view));
        int[] dims = view.Rank switch
        {
            0 => [1, 1],
            1 => [1, view.Shape[0]],
            _ => view.Shape.ToArray()
        };
        return new Mat(MClass.Double, dims, view.Buffer);
    }

    private static int[] ColumnStrides(ReadOnlySpan<int> dims)
    {
        var strides = new int[dims.Length];
        int next = 1;
        for (int axis = 0; axis < dims.Length; axis++)
        {
            strides[axis] = next;
            next = checked(next * dims[axis]);
        }
        return strides;
    }
}
