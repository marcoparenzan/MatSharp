namespace MatSharpLib.Tests;

public class ScienceFunctionsTests
{
    private static string Run(string code) => T.Out(code).Replace("\r", "").Trim();

    [Theory]
    [InlineData("[t,y] = ode45(@(t,y) -y, [0 1], 1); fprintf('%.4f', y(end))", "0.3679")]
    [InlineData("o = odeset('RelTol',1e-10,'AbsTol',1e-12); [t,y] = ode45(@(t,y) [y(2); -y(1)], linspace(0,2*pi,5), [0;1], o); fprintf('%d %d %.6f %.6f', size(y), y(2,1), y(4,1))", "5 2 1.000000 -1.000000")]
    [InlineData("o = odeset('RelTol',1e-8,'AbsTol',1e-10); [t,y] = ode45(@(t,y) -5*y, [0 2], 1, o); disp(max(abs(y - exp(-5*t))) < 1e-6)", "1")]
    [InlineData("fprintf('%.10f', integral(@(x) sin(x), 0, pi))", "2.0000000000")]
    [InlineData("fprintf('%.8f', integral(@(x) sqrt(x), 0, 1, 'RelTol', 1e-10))", "0.66666667")]
    [InlineData("fprintf('%.10f', fzero(@cos, 1))", "1.5707963268")]
    [InlineData("fprintf('%.10f', fzero(@(x) x^3 - 2, [0 2]))", "1.2599210499")]
    [InlineData("r = circuit_dc({'V1 a 0 12','R1 a b 10k','R2 b 0 10k','R3 b 0 1k'}); fprintf('%.6f %s', r.v(strcmp('b',r.nodes)), r.names{2})", "1.000000 R1")]
    [InlineData("r = circuit_tran({'V1 a 0 step(0,1,0)','R1 a b 1k','C1 b 0 1u'}, 1e-6, 1e-3); fprintf('%.4f %d %d', r.v(2,end), size(r.v))", "0.6321 2 1001")]
    [InlineData("r = circuit_ac({'V1 a 0 1','R1 a b 1k','C1 b 0 1u'}, 1000/(2*pi)); v = r.v(strcmp('b',r.nodes)); fprintf('%.4f %.1f', abs(v), angle(v)*180/pi)", "0.7071 -45.0")]
    public void Results(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("fzero(@(x) x^2 + 1, 1)", "no change of sign")]
    [InlineData("circuit_dc({'V1 a 0 1','V2 a 0 2'})", "No unique solution")]
    [InlineData("odeset('Events', 1)", "not supported")]
    public void Errors(string code, string message) =>
        Assert.Contains(message, Assert.ThrowsAny<Exception>(() => Run(code)).Message);
}
