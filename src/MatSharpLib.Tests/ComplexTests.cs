// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib.Runtime;
using Xunit;

namespace MatSharpLib.Tests;

/// <summary>Complex matrices and complex arguments. The expected values are GNU Octave's (ops/octave-diff-cases.txt compares many more).</summary>
public class ComplexTests
{
    [Theory]
    [InlineData("det([1i 2;3 4])", "-6+4i")]
    [InlineData("trace([1i 2;3 4])", "4+1i")]
    [InlineData("rank([1i 1;1 -1i])", "1")]
    [InlineData("rank([1i 2;3 4])", "2")]
    [InlineData("conv([1 1i],[1 -1i])", "[1 0 1]")]
    [InlineData("dot([1i 2],[3 4i])", "0+5i")]
    [InlineData("cross([1i 2 3],[4 5i 6])", "[12-15i 12-6i -13+0i]")]
    [InlineData("deconv([1 0 1],[1 1i])", "[1+0i 0-1i]")]
    [InlineData("polyval([1 1i 2],[1i 2])", "[0+0i 6+2i]")]
    [InlineData("polyder([1i 2 3])", "[0+2i 2+0i]")]
    [InlineData("interp1([1 2 3],[1i 2 3],1.5)", "1+0.5i")]
    [InlineData("trapz([1i 2 3])", "3.5+0.5i")]
    [InlineData("diag([1i 2;3 4i])", "[0+1i;0+4i]")]
    [InlineData("triu([1i 2;3 4i])", "[0+1i 2+0i;0+0i 0+4i]")]
    [InlineData("toeplitz([1 1i])", "[1+0i 0+1i;0-1i 1+0i]")]
    [InlineData("linspace(0,1i,3)", "[0+0i 0+0.5i 0+1i]")]
    [InlineData("unique([2 1i 1i])", "[0+1i 2+0i]")]
    [InlineData("accumarray([1;2;1],[1i;2;3])", "[3+1i;2+0i]")]
    [InlineData("max([3i 1],2)", "[0+3i 2+0i]")]
    [InlineData("max(1i,[1 -1])", "[0+1i -1+0i]")]
    [InlineData("nnz([0 1i])", "1")]
    [InlineData("hypot(3i,4)", "5")]
    [InlineData("[1i 2].^2", "[-1 4]")]
    [InlineData("round(1.4+2.6i)", "1+3i")]
    [InlineData("[1i 0] & [1 1]", "[true false]")]
    [InlineData("logical([1i 0])", "[true false]")]
    [InlineData("ishermitian([4 1+1i;1-1i 3])", "true")]
    public void ComplexArgumentsKeepTheirImaginaryPart(string expression, string expected) => Assert.Equal(expected, T.M(expression));

    [Theory]
    [InlineData("A*(A\\b) - b")]
    [InlineData("A*inv(A) - eye(3)")]
    [InlineData("(b.'/A)*A - b.'")]
    [InlineData("p*A - l*u", "[l,u,p] = lu(A);")]
    [InlineData("l*u - A", "[l,u] = lu(A);")]
    [InlineData("q*r - A", "[q,r] = qr(A);")]
    [InlineData("q'*q - eye(3)", "[q,r] = qr(A);")]
    [InlineData("u*s*v' - A", "[u,s,v] = svd(A);")]
    [InlineData("A*pinv(A)*A - A")]
    [InlineData("T'*(T*x - y)", "T = A(:,1:2); y = b; x = T\\y;")]
    public void ComplexFactorisationsGiveTheMatrixBack(string residual, string setup = "") =>
        Assert.True(T.N($"max(abs(({residual})(:)))", "A = [1+2i 3-1i 0;2 1i 4;-1 5-2i 2+2i]; b = [1;2i;3-1i]; " + setup) < 1e-13);

    [Theory]
    [InlineData("mod(3i,2)")]
    [InlineData("int8(1i)")]
    [InlineData("union([1i 2],3)")]
    [InlineData("atan2(1i,1)")]
    [InlineData("gcd(2i,4)")]
    [InlineData("trapz([1i 2],[1 2],1i)")]
    public void AFunctionThatCannotTakeComplexValuesSaysSo(string expression) => T.Fails("x = " + expression + ";");

    [Theory]
    [InlineData("filter(1,[1 -0.5],[1 2 3])", "[1 2.5 4.25]")]
    [InlineData("filter([1 1]/2,1,[1 2 3 4])", "[0.5 1.5 2.5 3.5]")]
    [InlineData("filter(2,[2 -1],[4;0;0])", "[4;2;1]")]
    [InlineData("filter(1,[1 -0.5],[1 2;3 4],[],2)", "[1 2.5;3 5.5]")]
    [InlineData("filter(1,[1 -0.5],[1 2 3],0.25)", "[1.25 2.625 4.3125]")]
    [InlineData("filter(1,[1 -0.5],[1i 2 3])", "[0+1i 2+0.5i 4+0.25i]")]
    public void FilterRunsTheDifferenceEquation(string expression, string expected) => Assert.Equal(expected, T.M(expression));

    [Fact]
    public void FilterInTwoPartsIsFilterInOne() =>
        Assert.Equal("true", T.M("max(abs([y1 y2] - y)) < 1e-15", "b = [1 2]; a = [2 1 0.5]; x = [1 -2 3 0.5 7]; y = filter(b,a,x); [y1,z] = filter(b,a,x(1:2)); y2 = filter(b,a,x(3:5),z);"));

    [Theory]
    [InlineData("conv([1;2],[1 2])", "[1 3]")]
    [InlineData("conv([1 2],[1;2;3])", "[4 1]")]
    public void TheLongerFactorOrientsAConvolution(string expression, string size) => Assert.Equal(size, T.M($"size({expression})"));
}
