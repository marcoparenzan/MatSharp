using MathemaSharp.Arrays;
// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib.NDSharpBridge;
using MatSharpLib.Runtime;
using NDSharp;

namespace MatSharpLib.Tests;

public class MatArrayViewTests
{
    [Fact]
    public void RoundTripPreservesColumnMajorBitsAndSharesWrites()
    {
        double[] data = [-0d, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon, 5];
        var mat = Mat.Matrix(2, 3, data);
        var view = MatArrayViews.ToView(mat);
        Assert.Equal(new[] { 1, 2 }, view.Strides.ToArray());
        var result = MatArrayViews.FromView(view);
        Assert.Same(data, result.Re);
        Assert.Equal(mat.Dims, result.Dims);
        for (int i = 0; i < data.Length; i++)
            Assert.Equal(BitConverter.DoubleToInt64Bits(mat.Re[i]), BitConverter.DoubleToInt64Bits(result.Re[i]));
        view[1, 2] = 17;
        Assert.Equal(17d, mat.Re[5]);
    }

    [Fact]
    public void MetadataIsIsolatedAndNdArrayRoundTripUsesSameBuffer()
    {
        var mat = Mat.Matrix(2, 3, [0, 1, 2, 3, 4, 5]);
        var view = MatArrayViews.ToView(mat);
        mat.Dims[0] = 99;
        var nd = NDArray.FromTyped(view, DType.Float64);
        var restored = MatArrayViews.FromView(nd.AsTyped<double>());
        Assert.Equal(new[] { 2, 3 }, restored.Dims);
        Assert.Same(mat.Re, restored.Re);
        restored.Dims[0] = 77;
        Assert.Equal(2, view.Shape[0]);
    }

    [Fact]
    public void ScalarsVectorsEmptyAndNdMatricesHaveDefinedShapes()
    {
        Assert.Equal(new[] { 1, 1 }, MatArrayViews.FromView(new NDArray<double>([3], [], [])).Dims);
        Assert.Equal(new[] { 1, 3 }, MatArrayViews.FromView(new NDArray<double>([1, 2, 3], [3], [1])).Dims);
        Assert.Empty(MatArrayViews.FromView(MatArrayViews.ToView(Mat.Empty())).Re);
        var mat = new Mat([2, 1, 3], [0, 1, 2, 3, 4, 5]);
        Assert.Equal(mat.Dims, MatArrayViews.FromView(MatArrayViews.ToView(mat)).Dims);
    }

    [Fact]
    public void UnsupportedMatSemanticsAreExplicitlyRejected()
    {
        Assert.Throws<ArgumentException>(() => MatArrayViews.ToView(Mat.Cplx(1, 2)));
        Assert.Throws<ArgumentException>(() => MatArrayViews.ToView(Mat.Bool(true)));
        Assert.Throws<ArgumentException>(() => MatArrayViews.ToView(Mat.Of(MClass.Single, 1)));
        var sparse = Mat.Scalar(1); sparse.Sparse = true;
        Assert.Throws<ArgumentException>(() => MatArrayViews.ToView(sparse));
    }

    [Fact]
    public void UnsupportedLayoutsNeverSilentlyCopy()
    {
        Assert.Throws<ArgumentException>(() => MatArrayViews.FromView(new NDArray<double>([0, 1, 2, 3], [2, 2], [2, 1])));
        Assert.Throws<ArgumentException>(() => MatArrayViews.FromView(new NDArray<double>([0, 1, 2], [2], [1], 1)));
        Assert.Throws<ArgumentException>(() => MatArrayViews.FromView(new NDArray<double>([0, 1], [2], [-1], 1)));
        Assert.Throws<ArgumentException>(() => MatArrayViews.FromView(new NDArray<double>([0, 1], [2], [0])));
    }
}
