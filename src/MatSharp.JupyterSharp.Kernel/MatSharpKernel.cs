using JupyterSharp.Kernels.Abstractions;
using MatSharpLib;
using MatSharpLib.Builtins;
using MatSharpLib.Lexing;
using MatSharpLib.NDSharpBridge;
using MatSharpLib.Plot;
using MatSharpLib.Runtime;

namespace MatSharp.JupyterSharp.Kernel;

/// <summary>
/// Runs MATLAB/Octave cells on MatSharp's own interpreter (<see cref="MatEngine"/>). One engine per notebook session, so the workspace
/// (variables, functions) persists across cells. What a statement without a semicolon prints goes to the cell's text output;
/// every figure left open at the end of the cell is rendered to PNG and sent as an inline image (the "inline backend");
/// a schematic is sent as SVG where it is drawn.
/// </summary>
public sealed class MatSharpKernel : IKernel
{
    public string Id => "matsharp";

    private readonly MatEngine _engine;
    private readonly StringWriter _out = new();
    private readonly PlotSession _plots;
    private IKernelOutputSink? _sink;

    public MatSharpKernel()
    {
        _engine = new MatEngine(_out, _out);
        NDSharpFunctions.Register(_engine);
        _plots = PlotFunctions.Register(_engine);
        _plots.Sink = (_, png) => _sink?.WriteImage("image/png", png);
        _plots.SchematicSink = svg =>
        {
            if (_sink is null) return;
            Flush(_sink);               // what was printed before the drawing stays before it
            _sink.WriteHtml(svg);
        };
    }

    public Task ExecuteAsync(string code, IKernelOutputSink sink, CancellationToken cancellationToken)
    {
        _sink = sink;
        _out.GetStringBuilder().Clear();
        try
        {
            _engine.Run(code, "<cell>");
        }
        catch (ExitException) { /* exit/quit ends the cell, not the session */ }
        catch (Exception ex) when (ex is MatException or MatSyntaxError)
        {
            Flush(sink);
            sink.WriteError(ex.Message);
            throw;
        }
        Flush(sink);
        _plots.FlushFigures(close: true);
        return Task.CompletedTask;
    }

    private void Flush(IKernelOutputSink sink)
    {
        var text = _out.ToString();
        if (text.Length > 0) sink.WriteText(text);
        _out.GetStringBuilder().Clear();
    }
}
