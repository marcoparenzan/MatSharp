namespace MatSharpLib.Tests;

/// <summary>Syntax and behaviour that GNU Octave accepts and its own tests use (see docs/octave-suite.md).</summary>
public class OctaveSyntaxTests
{
    [Fact]
    public void ChainedAssignmentAssignsEveryTarget()
        => Assert.Equal("[1 1]", T.M("[a b]", "a = b = 1;"));

    [Fact]
    public void ChainedAssignmentWithThreeTargetsAndIndexing()
        => Assert.Equal("[5 5 5]", T.M("[a c(2) d]", "c = [0 0]; a = c(2) = d = 5;"));

    [Fact]
    public void DigitSeparatorsInNumbers()
    {
        Assert.Equal(100000, T.N("100_000"));
        Assert.Equal(1234.5, T.N("1_234.5"));
    }

    [Fact]
    public void AssertTreatsNaNAsEqualAndChecksClassWithoutTolerance()
    {
        Assert.Equal("", T.Out("assert (NaN, NaN); assert ([1 NaN], [1 NaN]);"));
        T.Fails("assert (single (1), 1)");
        Assert.Equal("", T.Out("assert (single (1), 1, 0.1)"));
        T.Fails("assert ([1 2], [1 2 3])");
    }
}

/// <summary>Extra outputs and helpers added after running Octave's own tests (see docs/octave-suite.md).</summary>
public class OctaveFunctionTests
{
    [Fact]
    public void CummaxReturnsTheIndexOfTheRunningMaximum()
    {
        Assert.Equal("[1 3 3 5]", T.M("w", "[w, iw] = cummax([1 3 2 5]);"));
        Assert.Equal("[1 2 2 4]", T.M("iw", "[w, iw] = cummax([1 3 2 5]);"));
        Assert.Equal("[5 5 2 2]", T.M("w", "[w, iw] = cummin([5 6 2 3]);"));
        Assert.Equal("[1 1 3 3]", T.M("iw", "[w, iw] = cummin([5 6 2 3]);"));
    }

    [Fact]
    public void ModeReturnsFrequencyAndAllModes()
    {
        Assert.Equal("2", T.M("m", "[m, f, c] = mode([1 2 2 3 3 3 2 3 2]);"));
        Assert.Equal("3", T.M("m", "[m, f, c] = mode([1 2 3 3]);"));
        Assert.Equal("2", T.M("f", "[m, f, c] = mode([1 2 3 3]);"));
        Assert.Equal("[1;2]", T.M("c{1}", "[m, f, c] = mode([1 1 2 2 3]);"));
    }

    [Fact]
    public void VarReturnsTheMeanAsSecondOutput()
        => Assert.Equal("2", T.M("mu", "[v, mu] = var([1 2 3]);"));

    [Fact]
    public void SetOperationsReturnIndices()
    {
        Assert.Equal("[2;3]", T.M("ia", "[c, ia, ib] = intersect([5 1 2], [2 1 9]);"));
        Assert.Equal("[1 2]", T.M("c", "[c, ia] = setdiff([1 2 5], [5 9]);"));
    }

    [Fact]
    public void RcondAndSecondOutputOfInvAndDet()
    {
        Assert.Equal(1, T.N("rcond(eye(3))"), 12);
        Assert.Equal(0, T.N("rcond([1 2; 2 4])"), 12);
        Assert.Equal(1, T.N("rc", "[x, rc] = inv(eye(2));"), 12);
    }

    [Fact]
    public void Log2AndGcdExtraOutputs()
    {
        Assert.Equal("0.75", T.M("f", "[f, e] = log2(6);"));
        Assert.Equal("3", T.M("e", "[f, e] = log2(6);"));
        Assert.Equal(6, T.N("g*0+ (c1*12 + c2*18)", "[g, c1, c2] = gcd(12, 18);"), 12);
    }

    [Fact]
    public void FailChecksThatCodeRaisesAnError()
    {
        Assert.Equal("", T.Out("fail ('error (\"boom\")', 'boom');"));
        T.Fails("fail ('1+1')");
    }

    [Fact]
    public void SparseEmulationIsFlaggedButEqualToTheDenseValues()
    {
        Assert.Equal(1, T.N("issparse(sparse([1 0; 0 2]))"));
        Assert.Equal(0, T.N("issparse(full(sparse([1 0; 0 2])))"));
        Assert.Equal("[1 0;0 1]", T.M("full(speye(2))"));
        Assert.Equal("[2 0;0 3]", T.M("full(sparse([1 2], [1 2], [2 3]))"));
        Assert.Equal("[5 0;0 0]", T.M("full(sparse([1 1], [1 1], [2 3], 2, 2))"));
        Assert.Equal(2, T.N("nnz(sparse([1 0; 0 2]))"));
    }

    [Fact]
    public void SmallHelpers()
    {
        Assert.Equal("[1 2 3;2 1 2;3 2 1]", T.M("toeplitz([1 2 3])"));
        Assert.Equal(14, T.N("sumsq([1 2 3])"), 12);
        Assert.Equal(1, T.N("size_equal([1 2], [3 4])"));
        Assert.Equal(1, T.N("isdiag([1 0; 0 2])"));
        Assert.Equal(0.5, T.N("erf(erfinv(0.5))"), 12);
    }
}

public class ReductionOptionTests
{
    [Fact]
    public void OmitNanIgnoresMissingValues()
    {
        Assert.Equal(4, T.N("sum([1 NaN 3], 'omitnan')"), 12);
        Assert.Equal(2, T.N("mean([1 NaN 3], 'omitnan')"), 12);
        Assert.Equal(2, T.N("median([1 NaN 3 2], 'omitnan')"), 12);
        Assert.Equal(1, T.N("var([1 NaN 3], 'omitnan')*0.5"), 12);
        Assert.Equal(3, T.N("prod([3 NaN 1], 'omitnan')"), 12);
    }

    [Fact]
    public void AllReducesEveryElement()
    {
        Assert.Equal(10, T.N("sum([1 2; 3 4], 'all')"), 12);
        Assert.Equal(2.5, T.N("mean([1 2; 3 4], 'all')"), 12);
        Assert.Equal(2.5, T.N("median([1 2; 3 4], 'all')"), 12);
    }

    [Fact]
    public void VectorOfDimensionsReducesOverAllOfThem()
    {
        Assert.Equal("10", T.M("sum([1 2; 3 4], [1 2])"));
        Assert.Equal("[1 1 2]", T.M("size(sum(ones(2, 3, 2), [1 2]))"));
    }
}

public class PolynomialTests
{
    [Fact]
    public void DeconvDividesPolynomials()
    {
        Assert.Equal("[1 3]", T.M("b", "[b, r] = deconv([1 5 6], [1 2]);"));
        Assert.Equal("[0 0 0]", T.M("r", "[b, r] = deconv([1 5 6], [1 2]);"));
        Assert.Equal("[2 3]", T.M("b", "[b, r] = deconv([2 5 3], [1 1]);"));
    }
}

public class OctaveDiffRegressionTests
{
    [Fact]
    public void IdivideRoundingOptions()
    {
        Assert.Equal("4", T.M("idivide(int32(7), int32(2), 'ceil')"));
        Assert.Equal("4", T.M("idivide(int32(7), int32(2), 'round')"));
        Assert.Equal("3", T.M("idivide(int32(7), int32(2), 'floor')"));
        Assert.Equal("-3", T.M("idivide(int32(-7), int32(2), 'fix')"));
        Assert.Equal("3", T.M("idivide(int32(7), int32(2))"));
    }

    [Fact]
    public void AsinOutsideTheUnitIntervalIsComplexWithTheMatlabSign()
    {
        Assert.Equal(1.5707963267949, T.N("real(asin(2))"), 12);
        Assert.Equal(-1.31695789692482, T.N("imag(asin(2))"), 12);
        Assert.Equal(1.31695789692482, T.N("imag(asin(-2))"), 12);
        Assert.Equal(0.5235987755983, T.N("asin(0.5)"), 12);
    }

    [Fact]
    public void DispWithAnOutputReturnsTheText()
        => Assert.Equal("5\n", ((MatSharpLib.Runtime.Mat)new MatEngine().Eval("disp(5)")).AsString());

    [Fact]
    public void SortrowsAndUniqueRows()
    {
        Assert.Equal("[1 2;2 0;3 1]", T.M("sortrows([3 1;1 2;2 0])"));
        Assert.Equal("[3 1;2 0;1 2]", T.M("sortrows([3 1;1 2;2 0], -1)"));
        Assert.Equal("[2;3;1]", T.M("i", "[s, i] = sortrows([3 1;1 2;2 0]);"));
        Assert.Equal("[1 2;3 4]", T.M("unique([1 2;1 2;3 4], 'rows')"));
    }

    [Fact]
    public void PolynomialDerivativeAndIntegral()
    {
        Assert.Equal("[2 2]", T.M("polyder([1 2 3])"));
        Assert.Equal("[1 1 1 0]", T.M("polyint([3 2 1])"));
    }

    [Fact]
    public void ScalarToTheMatrixPower()
        => Assert.Equal(10.4827393896286, T.N("a(1,1)", "a = 2^[1 2;3 4];"), 9);

    [Fact]
    public void LuWithOneOutputAndQrSign()
    {
        Assert.Equal("[6 3;0.666666666666667 1]", T.M("lu([4 3;6 3])"));
        Assert.Equal(-0.632455532033675, T.N("r(2,2)", "r = qr([1 2;3 4]);"), 12);
    }

    [Fact]
    public void Interp1MethodsAndExtrapolation()
    {
        Assert.Equal(5.875, T.N("interp1([1 2 3],[4 5 7],2.5,'spline')"), 12);
        Assert.Equal("[0 40]", T.M("interp1([1 2 3],[10 20 30],[0 4],'linear','extrap')"));
        Assert.Equal(7, T.N("interp1([1 2 3],[4 5 7],3)"), 12);
        Assert.True(double.IsNaN(T.N("interp1([1 2 3],[4 5 7],5)")));
        Assert.Equal(-1, T.N("interp1([1 2 3],[4 5 7],5,'linear',-1)"), 12);
    }
}

public class CumulativeExtremumOptionTests
{
    [Fact]
    public void ReverseScansFromTheEnd()
    {
        Assert.Equal("[5 5 5 5]", T.M("w", "[w, iw] = cummax([1 3 2 5], 'reverse');"));
        Assert.Equal("[4 4 4 4]", T.M("iw", "[w, iw] = cummax([1 3 2 5], 'reverse');"));
        Assert.Equal("[3 3 3 4]", T.M("iw", "[w, iw] = cummin([5 6 2 3], 'reverse');"));   // from the end: 3 (pos 4), then 2 (pos 3) stays the minimum
    }

    [Fact]
    public void IncludeNanPropagatesFromTheFirstNan()
        => Assert.Equal("[1 3 NaN NaN]", T.M("cummax([1 3 NaN 5], 'includenan')"));

    [Fact]
    public void LinearIndicesAcrossRows()
    {
        Assert.Equal("[1 2 3;1 1 1]", T.M("iw", "[w, iw] = cummax([1 2 3;0 0 0], 2);"));   // ties keep the first index
        Assert.Equal("[1 3;2 2]", T.M("iw", "[w, iw] = cummax([1 3;0 0], 2, 'linear');"));   // linear indices into the 2x2 array
    }
}
