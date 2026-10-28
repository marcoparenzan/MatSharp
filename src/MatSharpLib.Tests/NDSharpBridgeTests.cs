using MatSharpLib.NDSharpBridge;
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

public class NDSharpBridgeTests
{
    static MatEngine Engine()
    {
        var e = new MatEngine();
        NDSharpFunctions.Register(e);
        return e;
    }

    static string M(string expr) => ((Mat)Engine().Eval("mat2str(" + expr + ", 10)")).AsString();

    [Fact]
    public void FftOfAShortVectorMatchesTheDefinition()
    {
        // X(k) = sum x(n) exp(-2*pi*i*(k-1)(n-1)/N)
        Assert.Equal("[10+0i -2+2i -2+0i -2-2i]", M("fft([1 2 3 4])"));
    }

    [Fact]
    public void FftRunsAlongTheFirstNonSingletonDimension()
    {
        Assert.Equal("[4 6;-2 -2]", M("fft([1 2;3 4])"));          // columns
        Assert.Equal("[3 -1;7 -1]", M("fft([1 2;3 4], [], 2)"));   // rows
        Assert.Equal("[10+0i -2+2i -2+0i -2-2i]", M("fft([1;2;3;4]).'"));  // column input stays a column
    }

    [Fact]
    public void FftPadsAndTruncatesWithN()
    {
        Assert.Equal("[3+0i 1-2i -1+0i 1+2i]", M("fft([1 2], 4)"));
        Assert.Equal("[1 1 1 1]", M("abs(fft([1 0 0 0]))"));
    }

    [Fact]
    public void IfftInvertsFftAndReturnsReal()
    {
        var e = Engine();
        e.Run("x = [3 -1 4 1 -5 9 2 6]; y = ifft(fft(x));");
        Assert.Equal(1.0, ((Mat)e.Eval("isreal(y)")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("norm(y - x) < 1e-12")).Re[0]);
    }

    [Fact]
    public void Fft2OfAnImpulseIsFlat()
    {
        Assert.Equal("[1 1 1;1 1 1]", M("abs(fft2([1 0 0;0 0 0]))"));
    }

    [Fact]
    public void ParsevalHoldsForRandomData()
    {
        var e = Engine();
        e.Run("x = rand(1, 64); X = fft(x);");
        Assert.Equal(1.0, ((Mat)e.Eval("abs(sum(x.^2) - sum(abs(X).^2)/64) < 1e-10")).Re[0]);
    }

    [Fact]
    public void FftshiftCentresTheSpectrum()
    {
        Assert.Equal("[4 5 1 2 3]", M("fftshift([1 2 3 4 5])"));
        Assert.Equal("[1 2 3 4 5]", M("ifftshift(fftshift([1 2 3 4 5]))"));
    }

    [Fact]
    public void BridgeRoundTripPreservesColumnMajorLayout()
    {
        var m = new Mat(MClass.Double, new[] { 2, 3 }, new double[] { 1, 2, 3, 4, 5, 6 });   // [1 3 5; 2 4 6]
        var nd = Bridge.ToNd(m);
        Assert.Equal(3.0, Convert.ToDouble(nd[0, 1]));
        Assert.Equal(6.0, Convert.ToDouble(nd[1, 2]));
        Assert.Equal(m.Re, Bridge.FromNd(nd).Re);
        var z = new Mat(MClass.Double, new[] { 1, 2 }, new double[] { 1, 2 }, new double[] { 3, 4 });
        var back = Bridge.FromNd(Bridge.ToNd(z));
        Assert.Equal(z.Im, back.Im);
    }

    static bool Near(string a, string b, double tol = 1e-10)
        => ((Mat)Engine().Eval($"norm(({a}) - ({b})) < {tol:R}")).Re[0] == 1;

    static MatEngine EngineWith(string code)
    {
        var e = Engine();
        e.Run(code);
        return e;
    }

    [Fact]
    public void EigOfANonSymmetricMatrixMatchesNumpy()
    {
        // numpy.linalg.eigvals([[1,2],[3,4]]) = [-0.37228132, 5.37228132]
        Assert.True(Near("eig([1 2; 3 4])", "[-0.3722813232690143; 5.372281323269014]"));
        Assert.Equal(1.0, ((Mat)Engine().Eval("isreal(eig([1 2; 3 4]))")).Re[0]);
    }

    [Fact]
    public void ComplexConjugatePairsAreListedPositiveImaginaryFirst()
    {
        Assert.Equal("[0+1i;0-1i]", M("eig([0 -1; 1 0])"));
        var e = EngineWith("w = eig([1 2 0; -2 1 0; 0 0 3]);");
        Assert.Equal(1.0, ((Mat)e.Eval("norm(w - [1+2i; 1-2i; 3]) < 1e-10")).Re[0]);
    }

    [Fact]
    public void EigWithTwoOutputsReturnsUnitVectorsAndADiagonalMatrix()
    {
        var e = EngineWith("A = [2 -1 0; 1 3 1; 0 -2 4]; [V, D] = eig(A);");
        Assert.Equal(1.0, ((Mat)e.Eval("norm(A*V - V*D) < 1e-12")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("all(abs(sqrt(sum(abs(V).^2)) - 1) < 1e-12)")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("norm(D - diag(diag(D))) == 0")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("~isreal(D)")).Re[0]);        // this A has a complex pair
    }

    [Fact]
    public void RealSpectrumGivesRealVectorsAndD()
    {
        var e = EngineWith("A = [4 1 2; 0 3 5; 0 0 -1]; [V, D] = eig(A);");
        Assert.Equal(1.0, ((Mat)e.Eval("isreal(V) && isreal(D)")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("norm(A*V - V*D) < 1e-12")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("norm(diag(D) - [-1; 3; 4]) < 1e-12")).Re[0]);
    }

    [Fact]
    public void SymmetricMatricesStillComeBackAscending()
    {
        Assert.True(Near("eig([2 1; 1 2])", "[1; 3]"));
        Assert.True(Near("eig([4 1 2; 1 3 0; 2 0 5])", "sort(eig([4 1 2; 1 3 0; 2 0 5]))"));
    }

    [Fact]
    public void ComplexMatrixEigenvalues()
    {
        var e = EngineWith("A = [1+1i 2; -1i 3+2i]; [V, D] = eig(A);");
        Assert.Equal(1.0, ((Mat)e.Eval("norm(A*V - V*D) < 1e-12")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("abs(trace(D) - trace(A)) < 1e-12")).Re[0]);
    }

    [Fact]
    public void EigRejectsBadInput()
    {
        var e = Engine();
        Assert.Contains("square", Assert.Throws<MatException>(() => e.Run("eig([1 2 3; 4 5 6])")).Message);
        Assert.Contains("NaN", Assert.Throws<MatException>(() => e.Run("eig([1 NaN; 0 1])")).Message);
        Assert.Contains("generalized", Assert.Throws<MatException>(() => e.Run("eig([1 2; 3 4], eye(2))")).Message);
    }

    [Fact]
    public void RootsMatchNumpyAndAreListedByDecreasingModulus()
    {
        // numpy.roots([1,-6,-72,-27]) = [12.12289378463239, -5.734509942225072, -0.3883838424073198]
        Assert.True(Near("roots([1 -6 -72 -27])", "[12.12289378463239; -5.734509942225072; -0.3883838424073198]", 1e-9));
        Assert.True(Near("roots([1 -6 11 -6])", "[3; 2; 1]"));
        Assert.True(Near("roots([1 0 1])", "[1i; -1i]"));
    }

    [Fact]
    public void RootsStripLeadingAndTrailingZeros()
    {
        Assert.True(Near("roots([0 0 1 -3 2])", "[2; 1]"));
        Assert.True(Near("roots([1 -3 2 0 0])", "[2; 1; 0; 0]"));
        Assert.Equal(0.0, ((Mat)Engine().Eval("numel(roots([0 0 5]))")).Re[0]);   // a constant has no roots
        Assert.Equal(0.0, ((Mat)Engine().Eval("numel(roots([]))")).Re[0]);
    }

    [Fact]
    public void PolyIsTheInverseOfRoots()
    {
        Assert.True(Near("poly([1 2 3])", "[1 -6 11 -6]"));
        Assert.True(Near("poly([1 2; 3 4])", "[1 -5 -2]"));                       // x^2 - trace*x + det
        Assert.True(Near("poly(roots([2 -3 1 7]) ) * 2", "[2 -3 1 7]", 1e-9));
        Assert.Equal(1.0, ((Mat)Engine().Eval("isreal(poly([1+2i 1-2i 3]))")).Re[0]);
        Assert.True(Near("poly([1+2i 1-2i])", "[1 -2 5]"));
    }
}


