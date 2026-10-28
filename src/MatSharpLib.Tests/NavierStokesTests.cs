using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

/// <summary>
/// The Navier-Stokes cavity solver (samples/navierstokes/cavity.m) is the first real program MatSharp must run:
/// a port of NavierStokes.Core/CavitySolver.cs, validated against Ghia, Ghia and Shin (1982).
/// </summary>
public class NavierStokesTests
{
    static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "samples", "navierstokes", name);

    static MatEngine EngineInSampleDir()
    {
        var e = new MatEngine();
        e.Interp.SearchPaths.Add(Path.GetDirectoryName(Sample("cavity.m"))!);
        return e;
    }

    [Fact]
    public void SmallCavityDevelopsTheLidDrivenVortex()
    {
        var e = EngineInSampleDir();
        e.Run("[u, v, p, info] = cavity(21, 100, 600);");
        // the lid drags fluid right at the top; the return flow near the bottom runs left (u < 0)
        Assert.Equal(1.0, ((Mat)e.Eval("max(u(:))")).Re[0], 12);
        Assert.True(((Mat)e.Eval("min(u(:))")).Re[0] < -0.05);
        // walls are no-slip
        Assert.Equal(0.0, ((Mat)e.Eval("max(abs(u(1,:))) + max(abs(v(:,1))) + max(abs(v(:,end)))")).Re[0]);
        // the vortex is clockwise: at mid-height the fluid goes down on the right (v < 0) and up on the left (v > 0)
        Assert.True(((Mat)e.Eval("v(11, 17)")).Re[0] < 0);
        Assert.True(((Mat)e.Eval("v(11, 5)")).Re[0] > 0);
        Assert.Equal(600.0, ((Mat)e.Eval("info.steps")).Re[0]);
        Assert.Equal(1.0, ((Mat)e.Eval("all(isfinite(p(:)))")).Re[0]);
    }

    [Fact]
    public void CavityMatchesGhiaBenchmark()
    {
        // full self-test (41x41, Re = 100, to steady state); the script prints OK/FAILED per check
        var e = EngineInSampleDir();
        var output = e.CaptureOutput(File.ReadAllText(Sample("ns_selftest.m")));
        Assert.Contains("RMSE vs Ghia", output);
        Assert.DoesNotContain("FAILED", output);
    }

    [Fact]
    public void PlotScriptDrawsThreeFigures()
    {
        // ns_plots.m on a small grid: speed map + arrows + colorbar, streamlines, centreline vs Ghia
        var e = EngineInSampleDir();
        MatSharpLib.NDSharpBridge.NDSharpFunctions.Register(e);
        var shown = new Dictionary<int, byte[]>();
        var plots = MatSharpLib.Plot.PlotFunctions.Register(e, (n, png) => shown[n] = png);
        e.SetVariable("n", 21);
        e.SetVariable("maxSteps", 300);
        e.Run(File.ReadAllText(Sample("ns_plots.m")));
        Assert.Equal(3, plots.FlushFigures(close: false));
        Assert.Equal(new[] { 1, 2, 3 }, shown.Keys.OrderBy(k => k).ToArray());
        Assert.All(shown.Values, png => Assert.Equal(0x89, png[0]));
        Assert.Equal(2, plots.Figures.Single(f => f.Number == 1).Axes.Count);          // contourf axes + colorbar
        var legend = plots.Figures.Single(f => f.Number == 3).Axes[0].Legend!;
        Assert.Equal(new[] { "MatSharp (21x21)", "Ghia et al. 1982" }, legend.Entries.Select(x => x.Label).ToArray());
    }
}
