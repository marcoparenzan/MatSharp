// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using System.Numerics;
using MathemaSharp.Kernels;
using MatSharpLib.Runtime;

namespace MatSharpLib.Builtins;

/// <summary>A computation over the lanes of an array, written once for every floating type.</summary>
internal interface ILaneFunction
{
    void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T>;
}

/// <summary>Runs the shared kernels on the storage of a <see cref="Mat"/>, which holds every class as <c>double</c>: a single-precision array
/// is computed in <c>float</c> arithmetic, as MATLAB does, and everything else in <c>double</c>.</summary>
internal static class Numeric
{
    public static double[] Apply<TFunction>(double[] source, Lane lane, int length, bool single, TFunction function) where TFunction : struct, ILaneFunction
    {
        var result = new double[length];
        if (!single) { function.Run<double>(source, lane, result); return result; }
        var narrow = new float[length];
        function.Run<float>(Narrow(source), lane, narrow);
        for (int i = 0; i < length; i++) result[i] = narrow[i];
        return result;
    }

    public static float[] Narrow(double[] values)
    {
        var result = new float[values.Length];
        for (int i = 0; i < result.Length; i++) result[i] = (float)values[i];
        return result;
    }
}

internal readonly struct SumOf(NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T> => Reductions.Sum(source, lane, result, nan);
}

internal readonly struct ProductOf(NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T> => Reductions.Product(source, lane, result, nan);
}

internal readonly struct MeanOf(NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T> => Reductions.Mean(source, lane, result, nan);
}

/// <summary>MATLAB's median: the mean of two middle values is formed so that it cannot overflow.</summary>
internal readonly struct MedianOf(NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T> => Reductions.Median(source, lane, result, nan);
}

/// <summary><c>var</c> and <c>std</c>: the mean, then the squared deviations, both summed in order. One observation has variance 0.</summary>
internal readonly struct SpreadOf(int ddof, bool squareRoot, NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T>
    {
        if (lane.Length == 1)
        {
            for (int l = 0; l < lane.Count; l++) result[l] = T.IsNaN(source[lane.Start(l)]) ? T.NaN : T.Zero;
            return;
        }
        Reductions.Variance(source, lane, result, ddof, nan, VarianceMethod.TwoPass, SumMethod.Sequential);
        // with NaN values left out a lane may hold a single observation
        if (nan == NanPolicy.Omit)
            for (int l = 0; l < lane.Count; l++)
            {
                int count = 0;
                for (int k = 0, p = lane.Start(l); k < lane.Length; k++, p += lane.Inner) if (!T.IsNaN(source[p])) count++;
                if (count == 1) result[l] = T.Zero;
            }
        if (squareRoot) for (int l = 0; l < lane.Count; l++) result[l] = T.Sqrt(result[l]);
    }
}

/// <summary><c>var(x, w)</c> and <c>std(x, w)</c> with a vector of weights.</summary>
internal readonly struct WeightedSpreadOf(double[] weights, bool squareRoot, NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T>
    {
        var w = new T[weights.Length];
        for (int i = 0; i < w.Length; i++) w[i] = T.CreateTruncating(weights[i]);
        Statistics.WeightedVariance<T>(source, lane, w, result, nan);
        if (squareRoot) for (int l = 0; l < lane.Count; l++) result[l] = T.Sqrt(result[l]);
    }
}

/// <summary><c>trapz</c> over all the elements, with unit spacing or the sample positions.</summary>
internal readonly struct TrapezoidOf(double[]? positions) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T>
    {
        if (positions is null) { Statistics.Trapezoid(source, lane, T.One, result); return; }
        var x = new T[positions.Length];
        for (int i = 0; i < x.Length; i++) x[i] = T.CreateTruncating(positions[i]);
        Statistics.Trapezoid(source, lane, x, result);
    }
}

/// <summary><c>range</c>: maximum minus minimum; by default NaN values are left out, as <c>max</c> and <c>min</c> leave them out.</summary>
internal readonly struct RangeOf(NanPolicy nan) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T>
    {
        if (lane.Length == 0) result.Fill(T.NaN);
        else Reductions.Range(source, lane, result, nan);
    }
}

internal readonly struct ScanOf(ScanOp op) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T> => Scans.Scan(source, lane, result, op);
}

internal readonly struct DifferenceOf(int order) : ILaneFunction
{
    public void Run<T>(ReadOnlySpan<T> source, Lane lane, Span<T> result) where T : IFloatingPointIeee754<T> => Scans.Difference(source, lane, result, order);
}
