// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using System.Globalization;
using MatSharpLib;
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

/// <summary>Reductions and scans against what GNU Octave 11.3.0 gives (Fixtures/octave-reductions.txt, written by ops/octave-reductions.m):
/// class, size and values to 1e-12 relative, NaN, Inf, complex and integer cases included.</summary>
public class ReductionTests
{
    /// <summary>Cases where MatSharp deliberately differs, each with the reason.</summary>
    static readonly Dictionary<string, string> Differences = new()
    {
        ["diff(V)"] = "order not below the length, no dimension given: Octave gives 0x0, MatSharp an empty array along the dimension",
        ["diff(A, 2)"] = "the same case: Octave picks another dimension, MATLAB's documentation a third rule (open)",
        ["diff(C, 8)"] = "the same case",
        ["diff(E)"] = "the same case on an empty matrix",
        ["var(E)"] = "Octave gives one NaN; MatSharp, as for mean, one for each column",
        ["median([-realmax realmax])"] = "Octave overflows to Inf; the median is 0",
    };

    static readonly string[][] Reference = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "octave-reductions.txt"))
        .Select(l => l.Split('\t')).ToArray();

    public static IEnumerable<object[]> Cases() => Reference.Where(l => l[0] != "setup").Select(l => new object[] { l[0] });

    [Theory, MemberData(nameof(Cases))]
    public void AgreesWithOctave(string expression)
    {
        if (Differences.ContainsKey(expression)) return;
        var expected = Reference.First(l => l[0] == expression);
        var engine = new MatEngine(new StringWriter(), new StringWriter());
        engine.Run(Reference[0][1]);
        bool two = (expression.StartsWith("max") || expression.StartsWith("min")) && (expression.Contains('[') || !expression.Contains(','));
        if (expected[1] == "error") { Assert.Throws<MatException>(() => engine.Run("r1 = " + expression + ";")); return; }
        engine.Run(two ? $"[r1, r2] = {expression};" : $"r1 = {expression};");
        int at = 1;
        foreach (var name in two ? new[] { "r1", "r2" } : new[] { "r1" })
        {
            var actual = (Mat)engine.GetVariable(name)!;
            string cls = expected[at++];
            var dims = expected[at++].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            var real = Numbers(expected[at++]);
            var imaginary = Numbers(expected[at++]);
            Assert.Equal(cls, actual.ClassName);
            Assert.Equal(dims, actual.Dims);
            for (int i = 0; i < real.Length; i++) Close(real[i], actual.Re[i], $"{expression} {name} element {i}");
            for (int i = 0; i < real.Length; i++) Close(imaginary.Length > 0 ? imaginary[i] : 0, actual.Im?[i] ?? 0, $"{expression} {name} imaginary part {i}");
        }
    }

    static double[] Numbers(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(t => t switch { "Inf" => double.PositiveInfinity, "-Inf" => double.NegativeInfinity, "NaN" or "NA" => double.NaN, _ => double.Parse(t, CultureInfo.InvariantCulture) })
        .ToArray();

    static void Close(double expected, double actual, string what)
    {
        if (double.IsNaN(expected)) { Assert.True(double.IsNaN(actual), what + $": expected NaN, got {actual}"); return; }
        if (double.IsInfinity(expected)) { Assert.True(expected == actual, what + $": expected {expected}, got {actual}"); return; }
        Assert.True(Math.Abs(expected - actual) <= 1e-12 * Math.Max(1, Math.Abs(expected)), what + $": expected {expected}, got {actual}");
    }

    [Fact]
    public void MedianOfTwoHugeValuesDoesNotOverflow()
        => Assert.Equal(double.MaxValue, ((Mat)new MatEngine(new StringWriter(), new StringWriter()).Eval("median([realmax realmax])")).Re[0]);
}
