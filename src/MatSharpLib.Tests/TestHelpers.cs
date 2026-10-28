using MatSharpLib;
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

static class T
{
    /// <summary>Runs code in a fresh engine and returns what it printed.</summary>
    public static string Out(string code)
    {
        var e = new MatEngine();
        return e.CaptureOutput(code);
    }

    /// <summary>Evaluates an expression in a fresh engine and renders it with mat2str.</summary>
    public static string M(string expr, string setup = "")
    {
        var e = new MatEngine();
        if (setup != "") e.Run(setup);
        return ((Mat)e.Eval("mat2str(" + expr + ")")).AsString();
    }

    public static double N(string expr, string setup = "")
    {
        var e = new MatEngine();
        if (setup != "") e.Run(setup);
        return ((Mat)e.Eval(expr)).Re[0];
    }

    public static MatException Fails(string code)
    {
        var e = new MatEngine();
        return Assert.Throws<MatException>(() => e.CaptureOutput(code));
    }
}
