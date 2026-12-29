using MatSharpLib.Runtime;
using NDSharp.Plot;
using SkiaSharp;
using PlotAxes = NDSharp.Plot.Axes;
using PlotFigure = NDSharp.Plot.Figure;

namespace MatSharpLib.Plot;

/// <summary>
/// The graphics state of one engine: open figures, the current figure and axes, the <c>hold</c> flags, the default colormap and
/// the handle table (MATLAB hands out numbers for figures, axes and lines). Nothing is drawn until a figure is rendered:
/// <see cref="RenderFigure"/> / <see cref="FlushFigures"/> / <c>saveas</c>.
/// </summary>
public sealed class PlotSession
{
    public List<PlotFigure> Figures { get; } = new();
    public PlotFigure? Current { get; private set; }
    readonly Dictionary<PlotFigure, PlotAxes> currentAxes = new();
    readonly HashSet<PlotAxes> hold = new();
    int nextNumber = 1;

    /// <summary>MATLAB's default colour order (R2014b+).</summary>
    public static readonly string[] ColorOrder = { "#0072BD", "#D95319", "#EDB120", "#7E2F8E", "#77AC30", "#4DBEEE", "#A2142F" };

    /// <summary>Called by <see cref="FlushFigures"/> with the figure number and its PNG.</summary>
    public Action<int, byte[]>? Sink { get; set; }

    /// <summary>Called with the SVG of a schematic as soon as it is drawn. Without it, the drawings wait in <see cref="Schematics"/>.</summary>
    public Action<string>? SchematicSink { get; set; }

    /// <summary>The schematics drawn while no <see cref="SchematicSink"/> was set.</summary>
    public List<string> Schematics { get; } = new();

    internal void Show(string svg) { if (SchematicSink is { } show) show(svg); else Schematics.Add(svg); }

    /// <summary>Default colormap name (MATLAB's parula has no counterpart in NDSharp; viridis is the closest).</summary>
    public string Colormap { get; set; } = "viridis";

    // ---- handles
    readonly Dictionary<double, object> handles = new();
    double nextHandle = 1000;

    public double HandleFor(object o)
    {
        foreach (var kv in handles) if (ReferenceEquals(kv.Value, o)) return kv.Key;
        if (o is PlotFigure f) { handles[f.Number] = f; return f.Number; }
        double h = ++nextHandle + 0.5;                   // non-integer so it can never be confused with a figure number
        handles[h] = o;
        return h;
    }

    public object? Resolve(double h)
    {
        if (handles.TryGetValue(h, out var o)) return o;
        return Figures.FirstOrDefault(f => f.Number == (int)h && h == Math.Floor(h));
    }

    // ---- figures
    public PlotFigure NewFigure(int? number = null)
    {
        int n = number ?? nextNumber;
        while (number == null && Figures.Any(f => f.Number == n)) n++;
        if (n >= nextNumber) nextNumber = n + 1;
        var fig = new PlotFigure { Number = n, WidthIn = 5.6, HeightIn = 4.2, Dpi = 100 };   // MATLAB's default 560 x 420 px
        Figures.Add(fig);
        Current = fig;
        handles[n] = fig;
        return fig;
    }

    public PlotFigure SelectFigure(int number)
        => Figures.FirstOrDefault(f => f.Number == number) is { } f ? (Current = f) : NewFigure(number);

    public PlotFigure Gcf() => Current is { } c && Figures.Contains(c) ? c : NewFigure();

    public PlotAxes Gca()
    {
        var fig = Gcf();
        if (currentAxes.TryGetValue(fig, out var ax) && fig.Axes.Contains(ax)) return ax;
        return SetCurrent(fig.AddAxes(GridCell.Single(1, 1, 0)));
    }

    public PlotAxes SetCurrent(PlotAxes ax)
    {
        currentAxes[ax.Figure] = ax;
        return ax;
    }

    public void Close(PlotFigure fig)
    {
        Figures.Remove(fig);
        currentAxes.Remove(fig);
        handles.Remove(fig.Number);
        if (Current == fig) Current = Figures.LastOrDefault();
    }

    public void CloseAll()
    {
        Figures.Clear(); currentAxes.Clear(); Current = null;
        foreach (var k in handles.Where(kv => kv.Value is PlotFigure).Select(kv => kv.Key).ToList()) handles.Remove(k);
    }

    // ---- hold
    public bool IsHeld(PlotAxes ax) => hold.Contains(ax);
    public void SetHold(PlotAxes ax, bool on) { if (on) hold.Add(ax); else hold.Remove(ax); }

    /// <summary>
    /// Prepares an axes for a new high-level plot: with hold off, existing content (and its labels/limits) is replaced,
    /// which is what MATLAB's default <c>NextPlot = 'replace'</c> does.
    /// </summary>
    public PlotAxes AxesForPlot()
    {
        var ax = Gca();
        if (!IsHeld(ax) && ax.Artists.Count > 0) Clear(ax);
        return ax;
    }

    public static void Clear(PlotAxes ax)
    {
        ax.Artists.Clear();
        ax.ColorCycleIndex = 0;
        ax.Title = null; ax.XLabel = null; ax.YLabel = null;
        ax.Legend = null; ax.Colorbar = null;
        ax.XLimSet = null; ax.YLimSet = null;
        ax.XInverted = false; ax.YInverted = false;
        ax.XScale = "linear"; ax.YScale = "linear";
        ax.AspectMode = null; ax.AspectIsAuto = false; ax.BoxAspect = null;
        ax.AxisOff = false;
    }

    public SKColor NextColor(PlotAxes ax) => SKColor.Parse(ColorOrder[ax.ColorCycleIndex++ % ColorOrder.Length]);

    // ---- rendering
    public byte[] RenderFigure(PlotFigure fig)
    {
        fig.Layout();
        // MATLAB keeps tick labels and axis labels inside the figure and apart from the neighbouring subplot: when one
        // would be cut off, or would run into another axes, fit the layout to them.
        bool cut = !fig.Tight && fig.Axes.Any(ax => !ax.Is3D && !ax.AxisOff && ax.TightBox() is var box
            && (box.Left < 0 || box.Top < 0 || box.Right > fig.WidthPx || box.Bottom > fig.HeightPx));
        if (!cut && (fig.Tight || !Collide(fig))) return fig.RenderPng();
        fig.Tight = true;
        try { return fig.RenderPng(); }
        finally { fig.Tight = false; }
    }

    // two 2-D axes that are apart, while their titles or labels are not
    static bool Collide(PlotFigure fig)
    {
        var axes = fig.Axes.Where(ax => !ax.Is3D && !ax.AxisOff).Select(ax => (ax.Box, Tight: ax.TightBox())).ToList();
        for (int i = 0; i < axes.Count; i++)
            for (int j = i + 1; j < axes.Count; j++)
                if (!Overlap(axes[i].Box, axes[j].Box) && Overlap(axes[i].Tight, axes[j].Tight)) return true;
        return false;

        static bool Overlap(SKRect a, SKRect b) =>
            Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > 1 && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > 1;
    }

    /// <summary>Renders every open figure to <see cref="Sink"/> (the "inline backend") and optionally closes them.</summary>
    public int FlushFigures(bool close = true)
    {
        var open = Figures.ToList();
        foreach (var fig in open)
        {
            if (fig.Axes.Count == 0) continue;
            Sink?.Invoke(fig.Number, RenderFigure(fig));
        }
        int n = open.Count(f => f.Axes.Count > 0);
        if (close) CloseAll();
        return n;
    }
}
