namespace MatSharpLib.Tests;

/// <summary>Reciprocal, inverse and degree trigonometric functions, besselj and merge (open point M-19). Expected values are from GNU Octave 11.3.</summary>
public class ElementaryFunctionsTests
{
    private static string Run(string code) => T.Out(code).Replace("\r", "").Trim();

    [Theory]
    [InlineData("fprintf('%g ', cotd([0 90 180 270 45]))", "Inf 0 Inf 0 1")]
    [InlineData("fprintf('%g ', secd([90 0 60]))", "Inf 1 2")]
    [InlineData("fprintf('%g ', cscd([0 180 30]))", "Inf Inf 2")]
    [InlineData("fprintf('%.12f ', acosd(0.5), atand(1), atan2d(1,-1), asecd(2), acotd(0))", "60.000000000000 45.000000000000 135.000000000000 60.000000000000 90.000000000000")]
    [InlineData("z = asind(2); fprintf('%.10f %.10f', real(z), imag(z))", "90.0000000000 -75.4561292902")]
    [InlineData("fprintf('%.15f ', sech(1), csch(1), coth(1), asech(0.5), acsch(2), acoth(2))", "0.648054273663885 0.850918128239322 1.313035285499331 1.316957896924817 0.481211825059603 0.549306144334055")]
    [InlineData("z = acoth(0.5); fprintf('%.12f %.12f', real(z), imag(z))", "0.549306144334 1.570796326795")]
    [InlineData("z = asec(0.5); fprintf('%.12f %.12f', real(z), abs(imag(z)))", "0.000000000000 1.316957896925")]
    [InlineData("fprintf('%.14f ', besselj(1.5, [1 2]))", "0.24029783912343 0.49129377868716")]
    [InlineData("fprintf('%.14f ', besselj(0:2, 2.5))", "-0.04838377646820 0.49709410246427 0.44605905843962")]
    [InlineData("disp(mat2str(merge([true false true], [1 2 3], 0)))", "[1 0 3]")]
    [InlineData("disp(ifelse(1 > 2, 'yes', 'no'))", "no")]
    [InlineData("disp(mat2str(merge([1 0; 0 1], 7, [1 2; 3 4])))", "[7 2;3 7]")]
    [InlineData("z = 2 * complex(1, -Inf); w = complex(Inf, 4) / 2; fprintf('%g %g %g %g', real(z), imag(z), real(w), imag(w))", "2 -Inf Inf 2")]
    [InlineData("z = acos([2 2-1e-20i 2+1e-20i]); fprintf('%.6f ', imag(z))", "1.316958 1.316958 -1.316958")]
    public void Results(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("besselj(1)", "not enough input")]
    [InlineData("merge([1 0 1], [1 2], 0)", "same size")]
    [InlineData("acos(1, 2)", "Invalid call")]
    public void Errors(string code, string message) =>
        Assert.Contains(message, Assert.ThrowsAny<Exception>(() => Run(code)).Message);

    // The program and its output in GNU Octave 11.3 (octave-cli): real arguments on and off the branch cuts.
    private const string CutsProgram = "fs={'acsc','asec','acoth','asin','acos','asind','acosd','acoth','asec','acsc','asecd','acscd','asech','acosh','atanh'}; xs=[2 -2 0.5 -0.5 0]; for k=1:numel(fs), for x=xs, z=feval(fs{k},x); fprintf('%s(%g) = %.6f %+.6fi\\n', fs{k}, x, real(z), imag(z)); end, end";

    private const string CutsOctave = """
acsc(2) = 0.523599 +0.000000i
acsc(-2) = -0.523599 +0.000000i
acsc(0.5) = 1.570796 -1.316958i
acsc(-0.5) = -1.570796 +1.316958i
acsc(0) = 1.570796 -Infi
asec(2) = 1.047198 +0.000000i
asec(-2) = 2.094395 +0.000000i
asec(0.5) = 0.000000 +1.316958i
asec(-0.5) = 3.141593 -1.316958i
asec(0) = 0.000000 +Infi
acoth(2) = 0.549306 +0.000000i
acoth(-2) = -0.549306 +0.000000i
acoth(0.5) = 0.549306 +1.570796i
acoth(-0.5) = -0.549306 +1.570796i
acoth(0) = 0.000000 +1.570796i
asin(2) = 1.570796 -1.316958i
asin(-2) = -1.570796 +1.316958i
asin(0.5) = 0.523599 +0.000000i
asin(-0.5) = -0.523599 +0.000000i
asin(0) = 0.000000 +0.000000i
acos(2) = 0.000000 +1.316958i
acos(-2) = 3.141593 -1.316958i
acos(0.5) = 1.047198 +0.000000i
acos(-0.5) = 2.094395 +0.000000i
acos(0) = 1.570796 +0.000000i
asind(2) = 90.000000 -75.456129i
asind(-2) = -90.000000 +75.456129i
asind(0.5) = 30.000000 +0.000000i
asind(-0.5) = -30.000000 +0.000000i
asind(0) = 0.000000 +0.000000i
acosd(2) = 0.000000 +75.456129i
acosd(-2) = 180.000000 -75.456129i
acosd(0.5) = 60.000000 +0.000000i
acosd(-0.5) = 120.000000 +0.000000i
acosd(0) = 90.000000 +0.000000i
acoth(2) = 0.549306 +0.000000i
acoth(-2) = -0.549306 +0.000000i
acoth(0.5) = 0.549306 +1.570796i
acoth(-0.5) = -0.549306 +1.570796i
acoth(0) = 0.000000 +1.570796i
asec(2) = 1.047198 +0.000000i
asec(-2) = 2.094395 +0.000000i
asec(0.5) = 0.000000 +1.316958i
asec(-0.5) = 3.141593 -1.316958i
asec(0) = 0.000000 +Infi
acsc(2) = 0.523599 +0.000000i
acsc(-2) = -0.523599 +0.000000i
acsc(0.5) = 1.570796 -1.316958i
acsc(-0.5) = -1.570796 +1.316958i
acsc(0) = 1.570796 -Infi
asecd(2) = 60.000000 +0.000000i
asecd(-2) = 120.000000 +0.000000i
asecd(0.5) = 0.000000 +75.456129i
asecd(-0.5) = 180.000000 -75.456129i
asecd(0) = 0.000000 +Infi
acscd(2) = 30.000000 +0.000000i
acscd(-2) = -30.000000 +0.000000i
acscd(0.5) = 90.000000 -75.456129i
acscd(-0.5) = -90.000000 +75.456129i
acscd(0) = 90.000000 -Infi
asech(2) = 0.000000 -1.047198i
asech(-2) = 0.000000 -2.094395i
asech(0.5) = 1.316958 +0.000000i
asech(-0.5) = 1.316958 +3.141593i
asech(0) = Inf +0.000000i
acosh(2) = 1.316958 +0.000000i
acosh(-2) = 1.316958 +3.141593i
acosh(0.5) = 0.000000 -1.047198i
acosh(-0.5) = 0.000000 -2.094395i
acosh(0) = 0.000000 +1.570796i
atanh(2) = 0.549306 +1.570796i
atanh(-2) = -0.549306 +1.570796i
atanh(0.5) = 0.549306 +0.000000i
atanh(-0.5) = -0.549306 +0.000000i
atanh(0) = 0.000000 +0.000000i
""";

    [Fact]
    public void BranchCutsMatchOctave() => Assert.Equal(CutsOctave.Replace("\r", ""), Run(CutsProgram));
}
