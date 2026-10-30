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
