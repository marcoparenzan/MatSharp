using MatSharpLib.Interpretation;
using MatSharpLib.Lexing;
using MatSharpLib.Parsing;
using MatSharpLib.Runtime;

namespace MatSharpLib;

/// <summary>
/// Public embedding facade: one engine owns one workspace. <see cref="Run(string, string)"/> executes MATLAB source in that
/// workspace (so variables persist from call to call, as in a REPL or a notebook kernel).
/// </summary>
public sealed class MatEngine
{
    public Interp Interp { get; }

    public MatEngine(TextWriter? output = null, TextWriter? error = null)
    {
        Interp = new Interp
        {
            Out = output ?? Console.Out,
            Err = error ?? output ?? Console.Error,
        };
    }

    /// <summary>Runs source text in the engine's workspace. Throws <see cref="MatException"/> or <see cref="MatSyntaxError"/>.</summary>
    public void Run(string source, string name = "<input>")
    {
        OnBigStack(() => Interp.Run(Parser.Parse(source, name)));
    }

    public void RunFile(string path)
    {
        OnBigStack(() => Interp.RunFile(path));
    }

    /// <summary>Runs source and returns everything it printed.</summary>
    public string CaptureOutput(string source)
    {
        var oldOut = Interp.Out; var oldErr = Interp.Err;
        var sw = new StringWriter();
        Interp.Out = sw; Interp.Err = sw;
        try { Run(source); }
        finally { Interp.Out = oldOut; Interp.Err = oldErr; }
        return sw.ToString();
    }

    /// <summary>Evaluates one expression and returns its value.</summary>
    public MValue Eval(string expression)
    {
        MValue? result = null;
        OnBigStack(() =>
        {
            var prog = Parser.Parse("__eval_result__ = " + expression + ";", "<eval>");
            Interp.Run(prog);
            result = Interp.GetVar("__eval_result__");
            Interp.ClearVar("__eval_result__");
        });
        return result ?? Mat.Empty();
    }

    public MValue? GetVariable(string name) => Interp.GetVar(name);

    public void SetVariable(string name, MValue value) => Interp.SetVar(name, value);

    public void SetVariable(string name, double value) => Interp.SetVar(name, Mat.Scalar(value));

    public void SetVariable(string name, string value) => Interp.SetVar(name, Mat.Str(value));

    public void SetVariable(string name, double[] value) => Interp.SetVar(name, Mat.Row(value));

    public void SetVariable(string name, double[,] value)
    {
        int r = value.GetLength(0), c = value.GetLength(1);
        var d = new double[r * c];
        for (int i = 0; i < r; i++) for (int j = 0; j < c; j++) d[j * r + i] = value[i, j];
        Interp.SetVar(name, Mat.Matrix(r, c, d));
    }

    // The tree-walking evaluator recurses deeply (256 nested MATLAB calls); give it a generous stack.
    static void OnBigStack(Action body)
    {
        Exception? failure = null;
        var t = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        }, 256 * 1024 * 1024);
        t.Start();
        t.Join();
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

