// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib;
using MatSharpLib.Kernels;
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

/// <summary>quantile and prctile exist only with the optional kernels package. Expected values are worked out by hand from the Hyndman-Fan definitions and,
/// where noted, were confirmed against GNU Octave 11.3.0 by ops/OctaveDiff.cs (see docs/octave-diff.md).</summary>
public class StatisticsFunctionsTests
{
    static MatEngine Make(bool kernels = true)
    {
        var e = new MatEngine(new StringWriter(), new StringWriter());
        if (kernels) ReductionFunctions.Register(e);
        return e;
    }

    static double[] Values(MatEngine e, string expr) => ((Mat)e.Eval(expr)).Re;
    static int[] Dims(MatEngine e, string expr) => ((Mat)e.Eval(expr)).Dims;

    [Fact]
    public void WithoutThePackageTheFunctionsAreUndefined()
    {
        var e = Make(kernels: false);
        Assert.Throws<MatException>(() => e.Eval("quantile([1 2 3 4], 0.5)"));
        Assert.Throws<MatException>(() => e.Eval("prctile([1 2 3 4], 50)"));
        Assert.Equal(2.5, Values(Make(), "median([1 2 3 4])")[0]);   // everything else is as before
    }

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(2, 1.5)]
    [InlineData(4, 1.0)]
    [InlineData(5, 1.5)]      // Octave default
    [InlineData(6, 1.25)]
    [InlineData(7, 1.75)]
    [InlineData(8, 1.4166666666666667)]
    [InlineData(9, 1.4375)]
    public void MethodsAtAQuarter(int method, double expected)
        => Assert.Equal(expected, Values(Make(), $"quantile([4 1 3 2], 0.25, 2, {method})")[0], 12);

    [Fact]
    public void DefaultsAreOctaveSFiveProbabilitiesAndMethodFive()
    {
        var e = Make();
        Assert.Equal(new[] { 1.0, 3.0, 5.5, 8.0, 10.0 }, Values(e, "quantile(1:10)"));
        Assert.Equal(new[] { 5.5 }, Values(e, "prctile(1:10, 50)"));
        Assert.Equal(new[] { 1.0, 3.0, 5.5, 8.0, 10.0 }, Values(e, "prctile(1:10)"));
    }

    [Fact]
    public void ShapesFollowOctave()
    {
        var e = Make();
        Assert.Equal(new[] { 1, 2 }, Dims(e, "quantile([4 1 3 2]', [0.1 0.9])"));      // a vector: oriented like P
        Assert.Equal(new[] { 2, 1 }, Dims(e, "quantile([4 1 3 2], [0.1; 0.9])"));
        Assert.Equal(new[] { 2, 4 }, Dims(e, "quantile(magic(4), [0.25 0.75])"));      // an array: P along dim 1 by default
        Assert.Equal(new[] { 4, 2 }, Dims(e, "quantile(magic(4), [0.25 0.75], 2)"));
        Assert.Equal(new[] { 2, 3 }, Dims(e, "quantile(reshape(1:24, 2, 3, 4), 0.5, 3)"));
        Assert.Equal(new[] { 1, 1 }, Dims(e, "quantile([], 0.5)"));
    }

    [Fact]
    public void ColumnsOfAMatrix()
    {
        // magic(4) = [16 2 3 13; 5 11 10 8; 9 7 6 12; 4 14 15 1]: the medians of the columns (method 5), as Octave 11.3.0 gives them
        Assert.Equal(new[] { 7.0, 9.0, 8.0, 10.0 }, Values(Make(), "quantile(magic(4), 0.5)"));
    }

    [Fact]
    public void NanIsIgnored()
    {
        var e = Make();
        Assert.Equal(new[] { 3.0 }, Values(e, "quantile([1 NaN 3 NaN 5], 0.5)"));
        Assert.True(double.IsNaN(Values(e, "quantile([NaN NaN], 0.5)")[0]));
    }

    [Fact]
    public void ClassesFollowOctave()
    {
        var e = Make();
        Assert.Equal(MClass.Double, ((Mat)e.Eval("quantile(int8([1 2 3 4]), 0.5)")).Class);
        Assert.Equal(MClass.Single, ((Mat)e.Eval("quantile(single([1 2 3 4]), 0.5)")).Class);
        Assert.Throws<MatException>(() => e.Eval("quantile(logical([1 0 1]), 0.5)"));
        Assert.Throws<MatException>(() => e.Eval("quantile([1+2i 3], 0.5)"));
    }

    [Fact]
    public void ArgumentErrors()
    {
        var e = Make();
        Assert.Throws<MatException>(() => e.Eval("quantile([1 2 3], 1.5)"));
        Assert.Throws<MatException>(() => e.Eval("quantile([1 2 3], -0.1)"));
        Assert.Throws<MatException>(() => e.Eval("prctile([1 2 3], 150)"));
        Assert.Equal(new[] { 1.0 }, Values(e, "quantile([1 2 3], 0.1, 2, 3)"));   // method 3 (closest observation)
        Assert.Throws<MatException>(() => e.Eval("quantile([1 2 3], 0.5, 1, 10)"));
        Assert.Throws<MatException>(() => e.Eval("quantile([1 2 3], 0.5, 0)"));
    }

    [Fact]
    public void RegisteringTwiceDoesNotChangeResults()
    {
        var e = Make();
        ReductionFunctions.Register(e);
        Assert.Equal(new[] { 2.0 }, Values(e, "quantile([1 2 3], 0.5)"));
        Assert.Equal(new[] { 6.0 }, Values(e, "sum([1 2 3])"));
    }

    // gradient: values and shapes as GNU Octave 11.3.0 gives them (ops/OctaveDiff.cs)
    [Fact]
    public void GradientOfVectors()
    {
        var e = Make();
        Assert.Equal(new[] { 3.0, 4.0, 6.0, 7.0 }, Values(e, "gradient([1 4 9 16])"));
        Assert.Equal(new[] { 4, 1 }, Dims(e, "gradient([1 4 9 16]')"));
        Assert.Equal(new[] { 1.5, 2.0, 3.0, 3.5 }, Values(e, "gradient([1 4 9 16], 2)"));
        Assert.Equal(0.0, Values(e, "gradient(5)")[0]);
    }

    [Fact]
    public void GradientWithCoordinatesUsesCentralDifferences()
    {
        var v = Values(Make(), "gradient([1 4 9 16], [0 1 3 6])");   // Octave: 3 2.66667 2.4 2.33333 (not NumPy's second-order formula)
        Assert.Equal(3.0, v[0], 12);
        Assert.Equal(8.0 / 3.0, v[1], 12);
        Assert.Equal(2.4, v[2], 12);
        Assert.Equal(7.0 / 3.0, v[3], 12);
    }

    [Fact]
    public void GradientOfMatricesGivesDxAndDy()
    {
        var e = Make();
        e.Run("[dx, dy] = gradient([1 2 4; 3 7 12; 6 13 20]);");
        Assert.Equal(new[] { 1.0, 4.0, 7.0, 1.5, 4.5, 7.0, 2.0, 5.0, 7.0 }, ((Mat)e.GetVariable("dx")!).Re);   // column-major
        Assert.Equal(new[] { 2.0, 2.5, 3.0, 5.0, 5.5, 6.0, 8.0, 8.0, 8.0 }, ((Mat)e.GetVariable("dy")!).Re);
        Assert.Equal(new[] { 4, 4 }, Dims(e, "gradient(magic(4), 1, 2)"));
        Assert.Equal(new[] { 2, 3, 4 }, Dims(e, "gradient(reshape(1:24, 2, 3, 4))"));
    }

    [Fact]
    public void GradientNanSingleAndErrors()
    {
        var e = Make();
        var nan = Values(e, "gradient([1 NaN 9 16])");
        Assert.Equal(new[] { true, false, true, false }, nan.Select(double.IsNaN).ToArray());   // the NaN at 2 only reaches its two neighbours; the central value at 2 uses 9 - 1 (as Octave)
        Assert.Equal(MClass.Single, ((Mat)e.Eval("gradient(single([1 4 9 16]))")).Class);
        Assert.Throws<MatException>(() => e.Eval("gradient(int8([1 4 9 16]))"));
        Assert.Throws<MatException>(() => e.Eval("gradient([1 2 3], [0 1])"));
        Assert.Throws<MatException>(() => e.Eval("gradient()"));
        var undefined = Make(kernels: false);
        Assert.Throws<MatException>(() => undefined.Eval("gradient([1 2 3])"));
    }
}
