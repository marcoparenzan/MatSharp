using MatSharpLib;
using MatSharpLib.Runtime;
using MatSharpLib.Kernels;
using MatSharpLib.NDSharpBridge;

namespace MatSharpLib.Tests;

/// <summary>The kernel-backed reductions must give what the original builtins give. Each expression runs in a plain engine and in an
/// engine with the optional kernels package (MatSharpLib.Kernels); class, size and values (to 1e-12 relative) must agree, including NaN, Inf and empty results.</summary>
public class ReductionBridgeTests
{
    const string Setup =
        "A = reshape([3 -1 4 1 -5 9 2 -6 5 3 5 -8 9 7 -9 3 2 3 8 4 6 2 6 4], [2 3 4]); " +
        "B = [1 NaN 3; 4 5 NaN; Inf 2 -Inf]; C = [2 4 4 4 5 5 7 9]; E = zeros(0, 3); S = single([1 2 3 4]); I = int8([100 100 100]); " +
        "Z = [1+2i 3-1i]; L = [true false true]; V = 7; R = [5 5 1 1; 2 8 8 3]; N = [NaN NaN; NaN NaN];";

    public static IEnumerable<object[]> Cases() => new[]
    {
        "sum(A)", "sum(A, 1)", "sum(A, 2)", "sum(A, 3)", "sum(A, 4)", "sum(B)", "sum(B, 2)", "sum(C)", "sum(V)", "sum(E)", "sum(S)", "sum(I)", "sum(Z)", "sum(L)", "sum(A(:))",
        "sum(B, 'omitnan')", "sum(A, 'all')", "sum([])",
        "prod(A)", "prod(A, 3)", "prod(B, 2)", "prod(C)", "prod(I)",
        "mean(A)", "mean(A, 2)", "mean(A, 3)", "mean(B)", "mean(C)", "mean(S)", "mean(I)", "mean(E)", "mean(B, 'omitnan')",
        "median([-realmax realmax])", "median([-Inf Inf])", "median(A)", "median(A, 3)", "median(B)", "median(C)", "median([4 1 2 3])", "median(R, 2)",
        "range(A)", "range(B)", "range(C, 2)",
        "var(A)", "var(A, 0, 3)", "var(A, 1)", "var(A, 1, 2)", "var(B)", "var(C)", "var(V)", "var(V, 1)", "var(E)", "var(C, [1 2 3 4 5 6 7 8])",
        "std(A)", "std(A, 1, 3)", "std(C)", "std(C, 1)", "std(B)", "std(V)",
        "max(A)", "max(A, [], 2)", "max(A, [], 3)", "max(B)", "max(B, [], 2)", "max(C)", "max(R)", "max(R, [], 2)", "max(N)", "max(E)", "max(S)", "max(Z)", "max(A, 3)",
        "min(A)", "min(A, [], 2)", "min(A, [], 3)", "min(B)", "min(B, [], 2)", "min(C)", "min(R)", "min(R, [], 2)", "min(N)", "min(I)",
        "cumsum(A)", "cumsum(A, 2)", "cumsum(A, 3)", "cumsum(B)", "cumsum(B, 2)", "cumsum(C)", "cumsum(S)", "cumsum(I)", "cumsum(E)",
        "cumprod(A)", "cumprod(A, 3)", "cumprod(B)", "cumprod(C)",
        "cummax(A)", "cummax(A, 2)", "cummax(B)", "cummax(B, 2)", "cummax(C)", "cummax(N)",
        "cummin(A)", "cummin(A, 3)", "cummin(B)", "cummin(C)",
        "diff(A)", "diff(A, 1, 2)", "diff(A, 1, 3)", "diff(A, 2)", "diff(A, 2, 3)", "diff(B)", "diff(C)", "diff(C, 3)", "diff(C, 8)", "diff(V)", "diff(S)", "diff(I)", "diff(E)", "diff(A, 3, 1)",
    }.Select(e => new object[] { e });

    static MatEngine Make(bool kernels)
    {
        var e = new MatEngine(new StringWriter(), new StringWriter());
        if (kernels) ReductionFunctions.Register(e);
        e.Run(Setup);
        return e;
    }

    static string Outcome(MatEngine e, string expr, out Mat[] values)
    {
        values = [];
        try
        {
            e.Run("[r1, r2] = deal([], []);");   // keep the case independent of any previous output
            e.Run(expr.StartsWith("max") || expr.StartsWith("min")
                ? $"[r1, r2] = {expr};"
                : $"r1 = {expr};");
            var v = new List<Mat>();
            if (e.GetVariable("r1") is Mat a) v.Add(a);
            if ((expr.StartsWith("max") || expr.StartsWith("min")) && e.GetVariable("r2") is Mat b) v.Add(b);
            values = v.ToArray();
            return "ok";
        }
        catch (MatException ex) { return "error:" + ex.Message; }
    }

    [Theory, MemberData(nameof(Cases))]
    public void BridgeAgreesWithTheOriginalBuiltin(string expr)
    {
        var plain = Outcome(Make(false), expr, out var expected);
        var bridged = Outcome(Make(true), expr, out var actual);
        Assert.Equal(plain, bridged);
        Assert.Equal(expected.Length, actual.Length);
        for (int k = 0; k < expected.Length; k++)
        {
            Assert.Equal(expected[k].Class, actual[k].Class);
            Assert.Equal(expected[k].Dims, actual[k].Dims);
            Assert.Equal(expected[k].Re.Length, actual[k].Re.Length);
            for (int i = 0; i < expected[k].Re.Length; i++) Close(expected[k].Re[i], actual[k].Re[i], $"{expr} output {k} element {i}");
            Assert.Equal(expected[k].Im is null, actual[k].Im is null);
        }
    }

    static void Close(double e, double a, string what)
    {
        if (double.IsNaN(e)) { Assert.True(double.IsNaN(a), what + $": expected NaN, got {a}"); return; }
        if (double.IsInfinity(e)) { Assert.Equal(e, a); return; }
        Assert.True(Math.Abs(e - a) <= 1e-12 * Math.Max(1, Math.Abs(e)), what + $": expected {e}, got {a}");
    }

    [Theory]
    [InlineData("[v, m] = var(A);")]
    [InlineData("[v, m] = var(C, 1);")]
    [InlineData("[v, i] = cummax(B);")]
    [InlineData("[v, i] = cummin(C);")]
    public void FunctionsWithMoreOutputsStayWithTheOriginalBuiltin(string statement)
    {
        var bridged = Make(true); bridged.Run(statement);
        // (the original var may itself call mean through the registry, so the kernel counter is not zero here; the results are what must agree)
        var plain = Make(false); plain.Run(statement);
        foreach (var name in new[] { "v", "m", "i" })
        {
            var e = plain.GetVariable(name) as Mat; var a = bridged.GetVariable(name) as Mat;
            Assert.Equal(e is null, a is null);
            if (e is null || a is null) continue;
            Assert.Equal(e.Dims, a.Dims);
            for (int k = 0; k < e.Re.Length; k++) Close(e.Re[k], a.Re[k], statement + " " + name);
        }
    }

    [Fact]
    public void MedianOfTwoHugeEqualValuesDoesNotOverflowAsTheOriginalDid()
    {
        Assert.True(double.IsPositiveInfinity(((Mat)Make(false).Eval("median([realmax realmax])")).Re[0]));   // (a + b) / 2 overflows
        Assert.Equal(double.MaxValue, ((Mat)Make(true).Eval("median([realmax realmax])")).Re[0]);
    }

    [Fact]
    public void PlainRealDoubleCallsGoToTheKernels()
    {
        var e = Make(true);
        foreach (var expr in new[] { "sum(A)", "prod(A,2)", "mean(A,3)", "median(B)", "range(C)", "var(C)", "std(C,1)", "max(A)", "min(R,[],2)", "cumsum(A)", "cumprod(C)", "cummax(B)", "cummin(C)", "diff(A)" })
        {
            long before = ReductionFunctions.KernelCalls(e.Interp);
            e.Run("r = " + expr + ";");
            Assert.Equal(before + 1, ReductionFunctions.KernelCalls(e.Interp));
        }
    }

    [Fact]
    public void EverythingElseStaysWithTheOriginalBuiltin()
    {
        var e = Make(true);
        foreach (var expr in new[] { "sum(I)", "sum(S)", "sum(L)", "sum(Z)", "sum(E)", "sum(A,'all')", "sum(B,'omitnan')", "mean(B,'omitnan')", "var(C,[1 2 3 4 5 6 7 8])", "max(A,3)", "max(Z)", "diff(C,8)", "cumsum(I)", "sum(A,[1 2])" })
        {
            long before = ReductionFunctions.KernelCalls(e.Interp);
            e.Run("r = " + expr + ";");
            Assert.Equal(before, ReductionFunctions.KernelCalls(e.Interp));
        }
    }

    [Fact]
    public void TheNDSharpBridgeAloneDoesNotUseTheKernels()
    {
        var e = new MatEngine(new StringWriter(), new StringWriter());
        NDSharpFunctions.Register(e);
        e.Run(Setup + " r = sum(A); s = cumsum(C);");
        Assert.Equal(0, ReductionFunctions.KernelCalls(e.Interp));
        Assert.Equal(((Mat)Make(false).Eval("sum(A)")).Re, ((Mat)e.Eval("r")).Re);
    }

    [Fact]
    public void KernelsRegisteredAfterTheBridgeStillAnswer()
    {
        var e = new MatEngine(new StringWriter(), new StringWriter());
        NDSharpFunctions.Register(e);
        ReductionFunctions.Register(e);
        e.Run(Setup);
        long before = ReductionFunctions.KernelCalls(e.Interp);
        e.Run("r = sum(A); f = abs(fft([1 0 0 0]));");
        Assert.Equal(before + 1, ReductionFunctions.KernelCalls(e.Interp));
        Assert.Equal(new double[] { 1, 1, 1, 1 }, ((Mat)e.Eval("f")).Re);
    }
}
