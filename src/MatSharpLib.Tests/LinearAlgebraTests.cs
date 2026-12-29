// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib;
using MatSharpLib.Runtime;
using Xunit;

namespace MatSharpLib.Tests;

public class LinearAlgebraTests
{
    static double[] Values(string expression, string setup = "")
    {
        var engine = new MatEngine(new StringWriter(), new StringWriter());
        if (setup.Length > 0) engine.Run(setup);
        return ((Mat)engine.Eval(expression)).Re;
    }

    [Fact]
    public void EconomyQrKeepsOneColumnPerUnknown()
    {
        const string A = "A = [1 1; 1 2; 1 3; 1 4]; ";
        Assert.Equal([4.0, 2, 2, 2], Values("[size(q) size(r)]", A + "[q,r] = qr(A, 0);"));
        Assert.Equal([4.0, 4, 4, 2], Values("[size(q) size(r)]", A + "[q,r] = qr(A);"));
        Assert.All(Values("q*r - A", A + "[q,r] = qr(A, 'econ');"), e => Assert.Equal(0, e, 12));
    }

    [Fact]
    public void CholReturnsTheFactorOfTheSideAsked()
    {
        const string A = "A = [4 2; 2 3]; ";
        Assert.All(Values("L*L' - A", A + "L = chol(A, 'lower');"), e => Assert.Equal(0, e, 12));
        Assert.Equal(0, Values("L(1,2)", A + "L = chol(A, 'lower');")[0]);
        Assert.All(Values("R'*R - A", A + "R = chol(A, 'upper');"), e => Assert.Equal(0, e, 12));
        Assert.All(Values("L*L' - A", "A = [4 1-1i; 1+1i 3]; L = chol(A, 'lower');"), e => Assert.Equal(0, e, 12));
    }

    [Fact]
    public void AZeroTimesInfinityInAProductIsNaN() =>
        Assert.True(double.IsNaN(Values("[0 1] * [Inf; 2]")[0]));

    [Fact]
    public void SingleSystemsAreSolvedInSingle() =>
        Assert.Equal((double)(1f / 3f), Values("single(3) \\ 1")[0]);

    [Theory]
    [InlineData("eps", 2.220446049250313e-16)]
    [InlineData("eps(\"single\")", 1.1920928955078125e-7)]
    [InlineData("eps(single(1))", 1.1920928955078125e-7)]
    [InlineData("eps(1000)", 1.1368683772161603e-13)]
    public void EpsIsTheSpacingInTheClassAsked(string expression, double expected) => Assert.Equal(expected, Values(expression)[0]);
}
