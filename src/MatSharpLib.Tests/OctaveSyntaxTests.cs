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
