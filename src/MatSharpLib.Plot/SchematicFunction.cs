using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Plot;

/// <summary>
/// <c>schematic (parts)</c>, <c>schematic (parts, title)</c>: a circuit diagram drawn by PlotSharp. <c>parts</c> is a cell array of lines such as
/// <c>'resistor 0,3 3,3 R_1'</c>, or one text with line breaks. With an output argument the SVG is returned and not shown. MATLAB has no
/// counterpart.
/// </summary>
static class SchematicFunction
{
    public static void Register(Reg r, PlotSession session) => r.N("schematic", (_, a, nout) =>
    {
        if (a.Length is < 1 or > 2) throw new MatException("Octave:invalid-fun-call", "Invalid call to schematic");
        string text = string.Join('\n', a[0] is MCell ? CellStrings(a[0], "schematic") : [S(a[0], "schematic")]);
        string svg;
        try { svg = PlotSharp.Schematic.ToSvg(text, a.Length > 1 ? S(a[1], "schematic") : ""); }
        catch (Exception e) when (e is FormatException or ArgumentException) { throw Err("schematic", e.Message); }
        if (nout > 0) return One(Mat.Str(svg));
        session.Show(svg);
        return None;
    });
}
