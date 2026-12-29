using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using NDSharp.Plot;
using SkiaSharp;
using static MatSharpLib.Interpretation.A;
using PlotAxes = NDSharp.Plot.Axes;
using PlotFigure = NDSharp.Plot.Figure;

namespace MatSharpLib.Plot;

/// <summary>
/// MATLAB graphics on top of NDSharp.Plot: <c>figure subplot plot hold legend xlabel ylabel title grid axis xlim ylim
/// scatter bar histogram fill text imagesc imshow contour contourf quiver colorbar colormap caxis saveas print</c> and friends.
/// </summary>
public static class PlotFunctions
{
    public static PlotSession Register(MatEngine engine, Action<int, byte[]>? onFigure = null) => Register(engine.Interp, onFigure);

    public static PlotSession Register(Interp it, Action<int, byte[]>? onFigure = null)
    {
        var s = new PlotSession { Sink = onFigure };
        var r = new Reg(it);
        var before = new Dictionary<string, BuiltinFn>(it.Builtins);

        // ---- figures and axes
        r.N("figure", (_, a, nout) =>
        {
            PlotFigure fig;
            int start = 0;
            if (a.Length > 0 && a[0] is Mat { IsChar: false, Numel: 1 } n) { fig = s.SelectFigure((int)n.Re[0]); start = 1; }
            else fig = s.NewFigure();
            for (int i = start; i + 1 < a.Length; i += 2) SetFigureProp(fig, Specs.Text(a[i]), a[i + 1]);
            return nout > 0 ? One(Num(fig.Number)) : None;
        });
        r.N("gcf", (_, a, n) => One(Num(s.Gcf().Number)));
        r.N("gca", (_, a, n) => One(Num(s.HandleFor(s.Gca()))));
        r.V("clf", (_, a) => { var f = s.Gcf(); f.Axes.Clear(); f.SuptitleText = null; });
        r.V("cla", (_, a) => PlotSession.Clear(s.Gca()));
        r.V("close", (_, a) =>
        {
            if (a.Length == 0) { if (s.Current is { } c) s.Close(c); return; }
            if (a[0] is Mat { IsChar: true } t) { if (t.AsString() == "all") s.CloseAll(); return; }
            if (s.Resolve(D(a[0])) is PlotFigure f) s.Close(f);
        });
        r.V("drawnow", (_, a) => { });
        r.V("shading", (_, a) => { });
        r.F("ishandle", a => Bool(a[0] is Mat { Numel: 1 } m && s.Resolve(m.Re[0]) != null));
        r.V("subplot", (_, a) => Subplot(s, a));
        r.V("sgtitle", (_, a) => s.Gcf().SuptitleText = Specs.Text(a[0]));
        r.V("hold", (_, a) =>
        {
            var ax = s.Gca();
            string mode = a.Length > 0 && Specs.IsText(a[^1]) ? Specs.Text(a[^1]) : "toggle";
            s.SetHold(ax, mode switch { "on" => true, "off" => false, _ => !s.IsHeld(ax) });
        });
        r.F("ishold", a => Bool(s.IsHeld(s.Gca())));

        // ---- annotations and axes properties
        r.V("title", (_, a) => s.Gca().Title = Specs.Text(a[0]));
        r.V("xlabel", (_, a) => s.Gca().XLabel = Specs.Text(a[0]));
        r.V("ylabel", (_, a) => s.Gca().YLabel = Specs.Text(a[0]));
        r.V("grid", (_, a) =>
        {
            var ax = s.Gca();
            string mode = a.Length > 0 && Specs.IsText(a[0]) ? Specs.Text(a[0]) : "toggle";
            ax.Grid = mode switch { "on" => true, "off" => false, _ => !ax.Grid };
        });
        r.V("box", (_, a) =>
        {
            var ax = s.Gca();
            bool on = a.Length == 0 || Specs.Text(a[0]) != "off";
            foreach (var k in ax.Spines.Keys.ToList()) ax.Spines[k] = on;
        });
        r.V("axis", (_, a) => Axis(s.Gca(), a));
        r.N("xlim", (_, a, n) => Lim(s.Gca(), a, true));
        r.N("ylim", (_, a, n) => Lim(s.Gca(), a, false));
        r.V("text", (_, a) =>
        {
            // text(x, y, z, label) writes in 3-D
            if (a.Length >= 4 && !Specs.IsText(a[2]) && Specs.IsText(a[3]))
            {
                ThreeDForPlot(s).Add(new Text3D(Specs.Text(a[3]), D(a[0]), D(a[1]), D(a[2])));
                return;
            }
            var t = new TextArtist(Specs.Text(a[2]), D(a[0]), D(a[1]));
            for (int i = 3; i + 1 < a.Length; i += 2)
            {
                switch (Specs.Text(a[i]).ToLowerInvariant())
                {
                    case "fontsize": t.FontSize = D(a[i + 1]); break;
                    case "color": t.Color = Specs.Color(a[i + 1]); break;
                    case "fontweight": t.Bold = Specs.Text(a[i + 1]) == "bold"; break;
                    case "horizontalalignment": t.HAlign = Specs.Text(a[i + 1]); break;
                }
            }
            s.Gca().Add(t);
        });
        r.V("legend", (_, a) => Legend(s, a));
        r.V("colormap", (_, a) => SetColormap(s, Specs.Text(a[0])));
        r.V("colorbar", (_, a) => AddColorbar(s));
        r.V("caxis", (_, a) => CAxis(s.Gca(), a));
        r.V("clim", (_, a) => CAxis(s.Gca(), a));

        // ---- 2-D data plots
        r.N("plot", (_, a, n) => Plot(s, a, n, null, null));
        r.N("semilogx", (_, a, n) => Plot(s, a, n, "log", null));
        r.N("semilogy", (_, a, n) => Plot(s, a, n, null, "log"));
        r.N("loglog", (_, a, n) => Plot(s, a, n, "log", "log"));
        r.N("stem", (_, a, n) => Stem(s, a, n));
        r.N("stairs", (_, a, n) => Plot(s, StairsArgs(a), n, null, null));
        r.N("scatter", (_, a, n) => Handle(n, s.HandleFor(ScatterFn(s, a))));
        r.N("bar", (_, a, n) => Handle(n, s.HandleFor(Bar(s, a))));
        r.N("histogram", (_, a, n) => Hist(s, a, n));
        r.N("hist", (_, a, n) => Hist(s, a, n));
        r.N("fill", (_, a, n) => Handle(n, s.HandleFor(Fill(s, a))));

        // ---- 3-D: the first of these turns the current axes into a 3-D one
        r.N("plot3", (_, a, n) => Handle(n, s.HandleFor(Plot3Fn(s, a))));
        r.N("quiver3", (_, a, n) => Handle(n, s.HandleFor(Quiver3Fn(s, a))));
        r.N("fill3", (_, a, n) => Handle(n, s.HandleFor(Fill3(s, a))));
        r.V("zlabel", (_, a) => ThreeD(s).ZLabel = Specs.Text(a[0]));
        r.V("zlim", (_, a) => { var v = (Mat)a[0]; ThreeD(s).ZLimSet = (v.Re[0], v.Re[1]); });
        r.V("view", (_, a) =>
        {
            var ax = ThreeD(s);
            // view(3) is the default view; view(az, el) measures the azimuth from the negative y axis.
            if (a.Length == 1 && a[0].Numel == 1) { if (I(a[0]) == 2) ax.View = (90, -90); return; }
            double az = a.Length == 1 ? ((Mat)a[0]).Re[0] : D(a[0]), el = a.Length == 1 ? ((Mat)a[0]).Re[1] : D(a[1]);
            ax.View = (el, az - 90);
        });

        // ---- fields
        r.N("imagesc", (_, a, n) => Handle(n, s.HandleFor(ImageSc(s, a, scaled: true))));
        r.N("image", (_, a, n) => Handle(n, s.HandleFor(ImageSc(s, a, scaled: false))));
        r.N("imshow", (_, a, n) => Handle(n, s.HandleFor(ImShow(s, a))));
        r.N("contour", (_, a, n) => Handle(n, s.HandleFor(Contour(s, a, filled: false))));
        r.N("contourf", (_, a, n) => Handle(n, s.HandleFor(Contour(s, a, filled: true))));
        r.N("quiver", (_, a, n) => Handle(n, s.HandleFor(QuiverFn(s, a))));

        SchematicFunction.Register(r, s);
        AudioFunctions.Register(r, s);

        // ---- output
        r.V("saveas", (it, a) => { it.DemandHostAccess("saveas"); SaveAs(s, a[0], Specs.Text(a[1]), null); });
        r.V("exportgraphics", (it, a) => { it.DemandHostAccess("exportgraphics"); SaveAs(s, a[0], Specs.Text(a[1]), ResolutionOpt(a)); });
        r.V("print", (it, a) =>
        {
            it.DemandHostAccess("print");
            object target = a.Length > 0 && a[0] is Mat { IsChar: false } ? a[0] : Num(s.Gcf().Number);
            var rest = a.Where(x => Specs.IsText(x)).Select(Specs.Text).ToList();
            string? file = rest.FirstOrDefault(x => !x.StartsWith('-'));
            if (file == null) throw new MatException("MATLAB:print:noFile", "print: a file name is required (this implementation cannot print to a device).");
            double? dpi = rest.Where(x => x.StartsWith("-r")).Select(x => (double?)double.Parse(x[2..], System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
            SaveAs(s, (MValue)target, file, dpi);
        });
        r.V("set", (_, a) => SetProps(s, a));
        KeepArguments(it, before);
        return s;
    }

    // A figure keeps the arrays it is given. Marking the arguments as shared makes the interpreter copy them before the
    // script writes into them again, so that a later assignment cannot change what was already plotted.
    static void KeepArguments(Interp it, Dictionary<string, BuiltinFn> before)
    {
        foreach (var (name, fn) in it.Builtins.ToArray())
        {
            if (before.TryGetValue(name, out var old) && old == fn) continue;
            it.Builtins[name] = (i, args, nargout) =>
            {
                foreach (var a in args) a.Shared = true;
                return fn(i, args, nargout);
            };
        }
    }

    // ================================================================ figures / axes
    static void SetFigureProp(PlotFigure fig, string prop, MValue v)
    {
        switch (prop.ToLowerInvariant())
        {
            case "position":
                var p = ((Mat)v).Re;
                if (p.Length == 4) { fig.WidthIn = p[2] / fig.Dpi; fig.HeightIn = p[3] / fig.Dpi; }
                break;
            case "name": case "color": case "numbertitle": case "visible": break;      // accepted, no effect on a rendered PNG
            default: throw new MatException("MATLAB:graphics:unknownProperty", $"Unknown figure property '{prop}'.");
        }
    }

    static void Subplot(PlotSession s, MValue[] a)
    {
        int m, n, p;
        if (a.Length == 1) { int code = I(a[0]); m = code / 100; n = code / 10 % 10; p = code % 10; }
        else { m = I(a[0]); n = I(a[1]); p = I(a[2]); }
        if (m < 1 || n < 1 || p < 1 || p > m * n) throw new MatException("MATLAB:subplot:argumentsMustBeIntegers", "Index exceeds number of subplots.");
        var fig = s.Gcf();
        var cell = GridCell.Single(m, n, p - 1);
        // axes that overlap the new cell (possibly on a different grid) are deleted, as MATLAB does
        static (double l, double r, double t, double b) Box(GridCell c) => ((double)c.ColStart / c.Cols, (double)c.ColStop / c.Cols, (double)c.RowStart / c.Rows, (double)c.RowStop / c.Rows);
        var nb = Box(cell);
        fig.Axes.RemoveAll(x =>
        {
            if (x.HasColorbarAxes || x.Cell is not { } c || c == cell) return false;
            var ob = Box(c);
            return ob.l < nb.r - 1e-9 && nb.l < ob.r - 1e-9 && ob.t < nb.b - 1e-9 && nb.t < ob.b - 1e-9;
        });
        var existing = fig.Axes.FirstOrDefault(x => x.Cell == cell && !x.HasColorbarAxes);
        s.SetCurrent(existing ?? fig.AddAxes(cell));
    }

    static void Axis(PlotAxes ax, MValue[] a)
    {
        if (a.Length == 0) return;
        if (a[0] is Mat { IsChar: false } v && v.Numel >= 4)
        {
            ax.XLimSet = (v.Re[0], v.Re[1]); ax.YLimSet = (v.Re[2], v.Re[3]);
            return;
        }
        switch (Specs.Text(a[0]))
        {
            case "off": ax.AxisOff = true; break;
            case "on": ax.AxisOff = false; break;
            case "equal": ax.AspectMode = "equal"; ax.AspectIsAuto = false; ax.AspectValue = 1; break;
            case "image": ax.AspectMode = "equal"; ax.AspectIsAuto = false; ax.AspectValue = 1; Tight(ax); break;
            case "square": ax.AspectMode = "equal"; ax.AspectIsAuto = false; ax.BoxAspect = 1; break;
            case "auto": ax.AspectMode = "auto"; ax.AspectIsAuto = true; ax.BoxAspect = null; break;
            case "tight": Tight(ax); break;
            case "ij": SetYDirection(ax, inverted: true); break;
            case "xy": SetYDirection(ax, inverted: false); break;
            case "manual": break;
            default: throw new MatException("MATLAB:axis:unknownOption", $"Unknown axis option '{Specs.Text(a[0])}'.");
        }
    }

    // limits fitted exactly to the data, no margins
    static void Tight(PlotAxes ax)
    {
        double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y0 = double.PositiveInfinity, y1 = double.NegativeInfinity;
        foreach (var art in ax.Artists)
            if (art.Bounds is { } b)
            {
                if (double.IsFinite(b.X0)) x0 = Math.Min(x0, b.X0);
                if (double.IsFinite(b.X1)) x1 = Math.Max(x1, b.X1);
                if (double.IsFinite(b.Y0)) y0 = Math.Min(y0, b.Y0);
                if (double.IsFinite(b.Y1)) y1 = Math.Max(y1, b.Y1);
            }
        if (double.IsFinite(x0) && x1 > x0) ax.XLimSet = (x0, x1);
        if (double.IsFinite(y0) && y1 > y0) ax.YLimSet = (y0, y1);
    }

    static MValue[] Lim(PlotAxes ax, MValue[] a, bool x)
    {
        if (a.Length > 0 && a[0] is Mat { IsChar: false } v && v.Numel == 2)
        {
            if (x) ax.XLimSet = (v.Re[0], v.Re[1]); else ax.YLimSet = (v.Re[0], v.Re[1]);
            return None;
        }
        if (a.Length > 0 && Specs.IsText(a[0]) && Specs.Text(a[0]) is "auto" or "tight") { if (x) ax.XLimSet = null; else ax.YLimSet = null; return None; }
        ax.Figure.Layout();
        var (lo, hi) = x ? ax.ViewX() : ax.ViewY();
        return One(Mat.Row(new[] { lo, hi }));
    }

    static void Legend(PlotSession s, MValue[] a)
    {
        var ax = s.Gca();
        var labels = new List<string>();
        string? loc = null;
        bool boxOff = false;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] is MCell c) { labels.AddRange(c.Data.Select(Specs.Text)); continue; }
            if (!Specs.IsText(a[i])) continue;                                   // legend(handles, ...) : handles are matched by order
            string t = Specs.Text(a[i]);
            if (t.Equals("Location", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Length) { loc = Specs.Location(Specs.Text(a[++i])); continue; }
            if (t is "off" or "hide") { ax.Legend = null; return; }
            if (t == "boxoff") { boxOff = true; continue; }
            if (t == "boxon") continue;
            if (t.Equals("Orientation", StringComparison.OrdinalIgnoreCase) || t.Equals("FontSize", StringComparison.OrdinalIgnoreCase)) { i++; continue; }
            labels.Add(t);
        }
        var legendable = ax.Artists.Where(x => x is Line2D or Scatter or RectPatch or PolygonPatch or Quiver or Line3D or Quiver3D or Poly3D).ToList();
        var lg = ax.Legend ?? new NDSharp.Plot.Legend();
        lg.Entries.Clear();
        if (labels.Count > 0)
            for (int i = 0; i < labels.Count && i < legendable.Count; i++) lg.Entries.Add((legendable[i], labels[i]));
        else
            foreach (var art in legendable)
                if (art.Label is { Length: > 0 } l) lg.Entries.Add((art, l));
        if (loc != null) lg.Location = loc;
        if (boxOff) lg.Frame = false;
        ax.Legend = lg;
    }

    static void SetColormap(PlotSession s, string name)
    {
        var cmap = Specs.Cmap(name);
        s.Colormap = name.ToLowerInvariant() == "parula" ? "viridis" : name.ToLowerInvariant();
        foreach (var art in s.Gca().Artists)
            switch (art)
            {
                case ImageArtist im: im.Cmap = cmap; break;
                case ContourArtist c when c.Colors == null: c.Cmap = cmap; break;
                case NDSharp.Plot.Scatter sc: sc.Cmap = cmap; break;
            }
    }

    static void AddColorbar(PlotSession s)
    {
        var ax = s.Gca();
        if (ax.Colorbar != null) return;
        var mappable = ax.Artists.LastOrDefault(x => x is ImageArtist or ContourArtist || x is NDSharp.Plot.Scatter { Values: not null })
            ?? throw new MatException("MATLAB:colorbar:noMappable", "colorbar: there is nothing in the current axes to map colors for (use imagesc, contourf or scatter with a color vector).");
        ax.Figure.AddColorbar(mappable, ax);
    }

    static void CAxis(PlotAxes ax, MValue[] a)
    {
        if (a.Length == 0 || a[0] is not Mat { Numel: 2 } v) return;
        foreach (var art in ax.Artists)
            switch (art)
            {
                case ImageArtist im: im.VMin = v.Re[0]; im.VMax = v.Re[1]; break;
                case NDSharp.Plot.Scatter sc: sc.VMin = v.Re[0]; sc.VMax = v.Re[1]; break;
            }
    }

    // ================================================================ data plots
    static readonly HashSet<string> LineProps = new(StringComparer.OrdinalIgnoreCase)
        { "Color", "LineWidth", "LineStyle", "Marker", "MarkerSize", "MarkerFaceColor", "MarkerEdgeColor", "DisplayName" };

    /// <summary>Applies Name,Value pairs to a line.</summary>
    static void ApplyLineProps(Line2D line, List<(string name, MValue value)> props)
    {
        foreach (var (name, v) in props)
        {
            switch (name.ToLowerInvariant())
            {
                case "color": line.Color = Specs.Color(v); break;
                case "linewidth": line.LineWidth = 1 + D(v); break;
                case "linestyle": line.LineStyle = Specs.Text(v) is "none" ? "None" : Specs.Text(v); break;
                case "marker":
                    var sp = LineSpec.Parse(Specs.Text(v));
                    line.Marker = Specs.Text(v) == "none" ? null : sp?.Marker ?? Specs.Text(v);
                    break;
                case "markersize": line.MarkerSize = D(v); break;
                case "markerfacecolor": line.MarkerFace = Specs.Text(v) == "none" ? SKColors.Transparent : Specs.Color(v); break;
                case "markeredgecolor": line.MarkerEdge = Specs.Color(v); break;
                case "displayname": line.Label = Specs.Text(v); break;
                default: throw new MatException("MATLAB:graphics:unknownProperty", $"Unrecognized property '{name}' for class 'Line'.");
            }
        }
    }

    /// <summary><c>stem (y)</c>, <c>stem (x, y)</c>, with trailing Name, Value pairs: a line from zero to each point and a circle on it.</summary>
    static MValue[] Stem(PlotSession s, MValue[] a, int nout)
    {
        int data = a.Length > 1 && a[1] is Mat { IsChar: false } ? 2 : 1;
        if (a.Length < 1 || a[data - 1] is not Mat ys) throw new MatException("MATLAB:stem:noData", "stem: no data to plot.");
        double[] y = ys.Re, x = data == 2 ? ((Mat)a[0]).Re : [.. Enumerable.Range(1, y.Length).Select(i => (double)i)];
        if (x.Length != y.Length) throw new MatException("MATLAB:stem:size", "stem: x and y must have the same length.");
        var lx = x.SelectMany(v => new[] { v, v, double.NaN }).ToArray();
        var ly = y.SelectMany(v => new[] { 0, v, double.NaN }).ToArray();
        MValue[] options = a[data..];
        if (!options.Any(o => Specs.IsText(o) && Specs.Text(o).Equals("Color", StringComparison.OrdinalIgnoreCase)))
            options = [Mat.Str("Color"), new Mat([1, 3], [0.165, 0.471, 0.839]), .. options];

        var ax = s.AxesForPlot();
        bool held = s.IsHeld(ax);
        Plot(s, [new Mat([1, lx.Length], lx), new Mat([1, ly.Length], ly), Mat.Str("-"), .. options], 0, null, null);
        s.SetHold(ax, true);
        var handle = Plot(s, [new Mat([1, x.Length], x), new Mat([1, y.Length], y), Mat.Str("o"), .. options], nout, null, null);
        s.SetHold(ax, held);
        return handle;
    }

    static MValue[] Plot(PlotSession s, MValue[] a, int nout, string? xscale, string? yscale)
    {
        var ax = s.AxesForPlot();
        if (xscale != null) ax.XScale = xscale;
        if (yscale != null) ax.YScale = yscale;

        var lines = new List<Line2D>();
        var props = new List<(string, MValue)>();
        int i = 0;
        while (i < a.Length)
        {
            if (Specs.IsText(a[i])) break;                       // trailing Name,Value pairs
            var first = (Mat)a[i++];
            Mat x, y;
            if (i < a.Length && a[i] is Mat { IsChar: false } second) { x = first; y = second; i++; }
            else { y = first; x = null!; }
            LineSpec? spec = null;
            if (i < a.Length && Specs.IsText(a[i]) && !LineProps.Contains(Specs.Text(a[i])) && LineSpec.Parse(Specs.Text(a[i])) is { } ls)
            { spec = ls; i++; }

            foreach (var (xs, ys) in Columns(x, y))
            {
                var color = spec?.Color ?? s.NextColor(ax);
                var line = new Line2D(xs, ys, color) { LineWidth = 1.5 };
                if (spec is { } sp)
                {
                    line.Marker = sp.Marker;
                    line.LineStyle = sp.Line ?? (sp.Marker != null ? "None" : "-");
                }
                lines.Add(line);
            }
        }
        for (; i + 1 < a.Length; i += 2)
        {
            if (!Specs.IsText(a[i])) throw new MatException("MATLAB:plot:invalidArgs", "plot: property names must be text.");
            props.Add((Specs.Text(a[i]), a[i + 1]));
        }
        if (i < a.Length) throw new MatException("MATLAB:plot:invalidArgs", "plot: a property name is missing its value.");
        if (lines.Count == 0) throw new MatException("MATLAB:plot:noData", "plot: no data to plot.");
        foreach (var l in lines) { ApplyLineProps(l, props); ax.Add(l); }
        return nout > 0 ? One(Mat.Col(lines.Select(l => s.HandleFor(l)).ToArray())) : None;
    }

    /// <summary>
    /// stairs(y), stairs(x, y) with an optional line spec and Name,Value pairs: each data pair becomes the coordinates of a staircase
    /// (x1,y1) (x2,y1) (x2,y2) ... (xn,yn), which plot then draws. Matrices step along their rows, one staircase per column.
    /// </summary>
    static MValue[] StairsArgs(MValue[] a)
    {
        var res = new List<MValue>();
        int i = 0;
        while (i < a.Length)
        {
            if (Specs.IsText(a[i])) break;
            var first = (Mat)a[i++];
            Mat x, y;
            if (i < a.Length && a[i] is Mat { IsChar: false } second) { x = first; y = second; i++; }
            else
            {
                y = first;
                bool matrix = y.Dims.Length == 2 && y.Dims[0] > 1 && y.Dims[1] > 1;
                int n = matrix ? y.Dims[0] : y.Numel;
                var idx = Enumerable.Range(1, n).Select(q => (double)q).ToArray();
                x = new Mat(MClass.Double, matrix ? new[] { n, 1 } : (int[])y.Dims.Clone(), idx);
            }
            res.Add(Step(x, false));
            res.Add(Step(y, true));
            if (i < a.Length && Specs.IsText(a[i]) && !LineProps.Contains(Specs.Text(a[i])) && LineSpec.Parse(Specs.Text(a[i])) is not null) res.Add(a[i++]);
        }
        for (; i < a.Length; i++) res.Add(a[i]);
        return res.ToArray();
    }

    /// <summary>Doubles the samples of a vector (or of each column of a matrix) for a staircase: x takes x[(j+1)/2], y takes y[j/2].</summary>
    static Mat Step(Mat m, bool isY)
    {
        bool matrix = m.Dims.Length == 2 && m.Dims[0] > 1 && m.Dims[1] > 1;
        int rows = matrix ? m.Dims[0] : m.Numel, cols = matrix ? m.Dims[1] : 1;
        if (rows == 0) return m;
        int outRows = 2 * rows - 1;
        var re = new double[outRows * cols];
        for (int c = 0; c < cols; c++)
            for (int j = 0; j < outRows; j++)
                re[c * outRows + j] = m.Re[c * rows + (isY ? j / 2 : (j + 1) / 2)];
        int[] dims = matrix ? new[] { outRows, cols } : m.Dims.Length == 2 && m.Dims[0] == 1 ? new[] { 1, outRows } : new[] { outRows, 1 };
        return new Mat(MClass.Double, dims, re);
    }

    /// <summary>Pairs of coordinate vectors for plot(x, y): matrices contribute one series per column.</summary>
    static IEnumerable<(double[] x, double[] y)> Columns(Mat? x, Mat y)
    {
        if (y.Im != null && x == null) { yield return (y.Re, y.Im); yield break; }          // plot(z) : real vs imaginary
        bool yMatrix = y.Dims.Length == 2 && y.Dims[0] > 1 && y.Dims[1] > 1;
        bool xMatrix = x != null && x.Dims.Length == 2 && x.Dims[0] > 1 && x.Dims[1] > 1;
        if (!yMatrix && !xMatrix)
        {
            var yv = y.Re;
            var xv = x?.Re ?? Enumerable.Range(1, yv.Length).Select(q => (double)q).ToArray();
            if (xv.Length != yv.Length)
                throw new MatException("MATLAB:plot:vectorLengthMismatch", "Vectors must be the same length.");
            yield return (xv, yv);
            yield break;
        }
        var ym = yMatrix ? y : null;
        int rows = (ym ?? x!).Dims[0], cols = (ym ?? x!).Dims[1];
        for (int c = 0; c < cols; c++)
        {
            double[] yc = yMatrix ? Enumerable.Range(0, rows).Select(q => y.Re[c * rows + q]).ToArray() : y.Re;
            double[] xc = x == null ? Enumerable.Range(1, rows).Select(q => (double)q).ToArray()
                        : xMatrix ? Enumerable.Range(0, rows).Select(q => x.Re[c * rows + q]).ToArray() : x.Re;
            if (xc.Length != yc.Length) throw new MatException("MATLAB:plot:vectorLengthMismatch", "Vectors must be the same length.");
            yield return (xc, yc);
        }
    }

    static NDSharp.Plot.Scatter ScatterFn(PlotSession s, MValue[] a)
    {
        var ax = s.AxesForPlot();
        var x = ((Mat)a[0]).Re; var y = ((Mat)a[1]).Re;
        if (x.Length != y.Length) throw new MatException("MATLAB:scatter:sizeMismatch", "X and Y must be vectors of the same length.");
        var sc = new NDSharp.Plot.Scatter(x, y) { Cmap = Specs.Cmap(s.Colormap) };
        int next = 2;
        if (a.Length > 2 && a[2] is Mat { IsChar: false } sz && sz.Numel > 0) { sc.Sizes = sz.Re; next = 3; }
        else if (a.Length > 2 && a[2] is Mat { IsChar: false }) next = 3;
        else sc.Sizes = new[] { 36.0 };
        bool colored = false;
        if (a.Length > next)
        {
            var c = a[next];
            if (Specs.IsText(c) && LineSpec.Parse(Specs.Text(c)) is { } ls && Specs.Text(c) != "filled")
            { sc.Colors = new[] { ls.Color ?? s.NextColor(ax) }; if (ls.Marker != null) sc.Marker = ls.Marker; colored = true; }
            else if (c is Mat { IsChar: false } cm)
            {
                if (cm.Numel == 3 && x.Length != 3) { sc.Colors = new[] { Specs.Color(cm) }; colored = true; }
                else if (cm.Numel == x.Length) { sc.Values = cm.Re; colored = true; }
            }
        }
        if (!colored) sc.Colors = new[] { s.NextColor(ax) };
        for (int i = next + 1; i + 1 < a.Length; i += 2)
            if (Specs.IsText(a[i]) && Specs.Text(a[i]).Equals("DisplayName", StringComparison.OrdinalIgnoreCase)) sc.Label = Specs.Text(a[i + 1]);
        ax.Add(sc);
        return sc;
    }

    // bar(y), bar(x, y), bar(y, width), bar(x, y, width): one bar per element of a vector, then an optional colour
    // and the FaceColor, EdgeColor, FaceAlpha, BarWidth and DisplayName pairs
    static RectPatch Bar(PlotSession s, MValue[] a)
    {
        var nums = a.TakeWhile(x => x is Mat { IsChar: false }).Cast<Mat>().ToList();
        if (nums.Count == 0) throw new MatException("MATLAB:bar:noData", "bar: Y data is required.");
        double width = 0.8;
        if (nums.Count == 2 && nums[1].Numel == 1 && nums[0].Numel > 1) { width = nums[1].Re[0]; nums.RemoveAt(1); }
        double[] x, y;
        if (nums.Count == 1) { y = nums[0].Re; x = Enumerable.Range(1, y.Length).Select(q => (double)q).ToArray(); }
        else { x = nums[0].Re; y = nums[1].Re; if (nums.Count > 2) width = nums[2].Re[0]; }
        if (x.Length != y.Length) throw new MatException("MATLAB:bar:sizeMismatch", "bar: X and Y must have the same number of elements (grouped bars from matrices are not supported yet).");
        var ax = s.AxesForPlot();
        SKColor? color = s.NextColor(ax);
        SKColor? edge = SKColors.Black;
        var next = a.TakeWhile(v => v is Mat { IsChar: false }).Count();
        if ((a.Length - next) % 2 == 1) color = Specs.Color(a[next++]);       // bar(y, 'r')
        var pairs = Pairs(a, next);
        if (pairs.TryGetValue("facecolor", out var face)) color = IsNone(face) ? null : Specs.Color(face);
        if (pairs.TryGetValue("edgecolor", out var line)) edge = IsNone(line) ? null : Specs.Color(line);
        if (pairs.TryGetValue("barwidth", out var w)) width = D(w);
        RectPatch? first = null;
        for (int k = 0; k < y.Length; k++)
        {
            var bar = new RectPatch(x[k] - width / 2, 0, width, y[k]) { FaceColor = color, EdgeColor = edge, StickyBase = true };
            if (pairs.TryGetValue("facealpha", out var alpha)) bar.Alpha = D(alpha);
            if (k == 0 && pairs.TryGetValue("displayname", out var label)) bar.Label = Specs.Text(label);
            first ??= bar;
            ax.Add(bar);
        }
        return first ?? new RectPatch(0, 0, 0, 0);
    }

    static bool IsNone(MValue v) => Specs.IsText(v) && Specs.Text(v).Equals("none", StringComparison.OrdinalIgnoreCase);

    static MValue[] Hist(PlotSession s, MValue[] a, int nout)
    {
        var data = ((Mat)a[0]).Re.Where(double.IsFinite).ToArray();
        double[] edges;
        if (a.Length > 1 && a[1] is Mat { IsChar: false } b && b.Numel > 1) edges = b.Re;
        else
        {
            int nb = a.Length > 1 && a[1] is Mat { IsChar: false } nbm ? (int)nbm.Re[0] : Math.Max(1, (int)Math.Ceiling(Math.Log2(Math.Max(data.Length, 1)) + 1));
            double lo = data.Length > 0 ? data.Min() : 0, hi = data.Length > 0 ? data.Max() : 1;
            if (lo == hi) { lo -= 0.5; hi += 0.5; }
            edges = Enumerable.Range(0, nb + 1).Select(q => lo + (hi - lo) * q / nb).ToArray();
        }
        var counts = new double[edges.Length - 1];
        foreach (var v in data)
        {
            int k = Array.BinarySearch(edges, v);
            k = k >= 0 ? k : ~k - 1;
            if (k == edges.Length - 1) k--;                           // the last bin is closed on the right
            if (k >= 0 && k < counts.Length) counts[k]++;
        }
        var ax = s.AxesForPlot();
        var color = s.NextColor(ax);
        for (int k = 0; k < counts.Length; k++)
            ax.Add(new RectPatch(edges[k], 0, edges[k + 1] - edges[k], counts[k]) { FaceColor = color, EdgeColor = SKColors.White, StickyBase = true });
        if (nout > 0) return new MValue[] { Mat.Row(counts), Mat.Row(Enumerable.Range(0, counts.Length).Select(k => (edges[k] + edges[k + 1]) / 2).ToArray()) };
        return None;
    }

    static PolygonPatch Fill(PlotSession s, MValue[] a)
    {
        var ax = s.AxesForPlot();
        var color = a.Length > 2 ? Specs.Color(a[2]) : s.NextColor(ax);
        var p = new PolygonPatch(((Mat)a[0]).Re, ((Mat)a[1]).Re) { FaceColor = color };
        var pairs = Pairs(a, 3);
        if (pairs.TryGetValue("facealpha", out var alpha)) p.Alpha = D(alpha);
        if (pairs.TryGetValue("edgecolor", out var edge) && !(Specs.IsText(edge) && Specs.Text(edge) == "none")) p.EdgeColor = Specs.Color(edge);
        if (pairs.TryGetValue("displayname", out var label)) p.Label = Specs.Text(label);
        ax.Add(p);
        return p;
    }

    // ================================================================ 3-D
    static PlotAxes ThreeD(PlotSession s)
    {
        var ax = s.Gca();
        if (!ax.Is3D) { ax.Is3D = true; ax.Anchor = (0.5, 0.5); ax.View = (30, -127.5); }
        return ax;
    }

    static PlotAxes ThreeDForPlot(PlotSession s)
    {
        s.AxesForPlot();                                             // clears the axes when hold is off
        return ThreeD(s);
    }

    // Name,Value pairs after the data: Color, LineWidth, DisplayName, FaceAlpha.
    static Dictionary<string, MValue> Pairs(MValue[] a, int from)
    {
        var d = new Dictionary<string, MValue>(StringComparer.OrdinalIgnoreCase);
        for (int i = from; i + 1 < a.Length; i += 2) d[Specs.Text(a[i])] = a[i + 1];
        return d;
    }

    static Line3D Plot3Fn(PlotSession s, MValue[] a)
    {
        var ax = ThreeDForPlot(s);
        double[] x = ((Mat)a[0]).Re, y = ((Mat)a[1]).Re, z = ((Mat)a[2]).Re;
        int next = 3;
        LineSpec? spec = null;
        if (a.Length > next && Specs.IsText(a[next]) && !LineProps.Contains(Specs.Text(a[next])) && LineSpec.Parse(Specs.Text(a[next])) is { } parsed)
        { spec = parsed; next++; }
        var pairs = Pairs(a, next);
        var color = pairs.TryGetValue("color", out var c) ? Specs.Color(c) : spec?.Color ?? s.NextColor(ax);
        var line = new Line3D(x, y, z, color) { LineWidth = pairs.TryGetValue("linewidth", out var w) ? D(w) : 1.5 };
        if (spec is { } sp) { line.Marker = sp.Marker; line.LineStyle = sp.Line ?? (sp.Marker != null ? "None" : "-"); }
        if (pairs.TryGetValue("displayname", out var name)) line.Label = Specs.Text(name);
        ax.Add(line);
        return line;
    }

    // quiver3(x, y, z, u, v, w, scale, ...); scale 0 (or no scale) draws the arrows at their true length.
    static Quiver3D Quiver3Fn(PlotSession s, MValue[] a)
    {
        var ax = ThreeDForPlot(s);
        var data = Enumerable.Range(0, 6).Select(i => ((Mat)a[i]).Re).ToArray();
        int next = 6;
        double scale = 1;
        if (a.Length > next && !Specs.IsText(a[next])) { scale = D(a[next]); if (scale == 0) scale = 1; next++; }
        var pairs = Pairs(a, next);
        var arrows = new Quiver3D(data[0], data[1], data[2],
            data[3].Select(v => v * scale).ToArray(), data[4].Select(v => v * scale).ToArray(), data[5].Select(v => v * scale).ToArray())
        {
            Color = pairs.TryGetValue("color", out var c) ? Specs.Color(c) : s.NextColor(ax),
            LineWidth = pairs.TryGetValue("linewidth", out var w) ? D(w) : 1.5
        };
        if (pairs.TryGetValue("displayname", out var name)) arrows.Label = Specs.Text(name);
        ax.Add(arrows);
        return arrows;
    }

    // fill3(x, y, z, color, ...): one polygon.
    static Poly3D Fill3(PlotSession s, MValue[] a)
    {
        var ax = ThreeDForPlot(s);
        double[] x = ((Mat)a[0]).Re, y = ((Mat)a[1]).Re, z = ((Mat)a[2]).Re;
        var pairs = Pairs(a, 4);
        var color = a.Length > 3 ? Specs.Color(a[3]) : s.NextColor(ax);
        double alpha = pairs.TryGetValue("facealpha", out var given) ? D(given) : 1;
        var corners = Enumerable.Range(0, x.Length).Select(i => new[] { x[i], y[i], z[i] }).ToArray();
        SKColor? edge = pairs.TryGetValue("edgecolor", out var e) && !(Specs.IsText(e) && Specs.Text(e) == "none") ? Specs.Color(e) : null;
        double width = pairs.TryGetValue("linewidth", out var w) ? D(w) : 0.5;
        // Polygons of the same opacity and edge share one artist, so that surfaces that cross are sorted by depth together.
        if (!pairs.ContainsKey("displayname") && ax.Artists.LastOrDefault() is Poly3D { Label: null, FaceColors: { } colors } last
            && last.Alpha == alpha && last.EdgeColor == edge && (edge is null || last.LineWidth == width))
        {
            last.Polygons.Add(corners);
            colors.Add(color);
            return last;
        }
        var poly = new Poly3D { FaceColor = color, Alpha = alpha, FaceColors = [color], EdgeColor = edge, LineWidth = width };
        poly.Polygons.Add(corners);
        if (pairs.TryGetValue("displayname", out var name)) poly.Label = Specs.Text(name);
        ax.Add(poly);
        return poly;
    }

    // ================================================================ fields
    static (double[] xs, double[] ys, Mat z) GridArgs(MValue[] a, int zIndex, string fn)
    {
        var z = (Mat)a[zIndex];
        int rows = z.Dims[0], cols = z.Dims[1];
        if (zIndex < 2)
            return (Enumerable.Range(1, cols).Select(q => (double)q).ToArray(), Enumerable.Range(1, rows).Select(q => (double)q).ToArray(), z);
        var x = (Mat)a[0]; var y = (Mat)a[1];
        // meshgrid matrices carry the coordinates along their first row / first column; plain vectors are taken as they are
        double[] xs = x.Dims[0] > 1 && x.Dims[1] > 1 ? Enumerable.Range(0, cols).Select(j => x.Re[j * x.Dims[0]]).ToArray() : x.Re;
        double[] ys = y.Dims[0] > 1 && y.Dims[1] > 1 ? Enumerable.Range(0, rows).Select(i => y.Re[i]).ToArray() : y.Re;
        if (xs.Length != cols || ys.Length != rows)
            throw new MatException($"MATLAB:{fn}:sizeMismatch", $"{fn}: X and Y must match the size of Z.");
        return (xs, ys, z);
    }

    static ContourArtist Contour(PlotSession s, MValue[] a, bool filled)
    {
        string fn = filled ? "contourf" : "contour";
        // contour(Z), contour(Z, n|v), contour(X, Y, Z), contour(X, Y, Z, n|v), + LineSpec
        var numeric = a.TakeWhile(x => x is Mat { IsChar: false }).ToArray();
        int zi = numeric.Length >= 3 ? 2 : 0;
        var (xs, ys, z) = GridArgs(a, zi, fn);
        MValue? lev = numeric.Length > zi + 1 ? numeric[zi + 1] : null;
        var ax = s.AxesForPlot();
        var c = new ContourArtist { Filled = filled, Z = Specs.RowMajor(z), Xs = xs, Ys = ys, ZOrder = filled ? 1 : 2, Cmap = Specs.Cmap(s.Colormap) };
        var fin = c.Z.Where(double.IsFinite).ToArray();
        if (fin.Length == 0) throw new MatException($"MATLAB:{fn}:noData", $"{fn}: Z contains no finite values.");
        double zmin = fin.Min(), zmax = fin.Max();
        if (lev is Mat { Numel: > 1 } lv) c.Levels = lv.Re;
        else
        {
            int n = lev is Mat { Numel: 1 } ln ? (int)ln.Re[0] : 10;
            c.Levels = ContourArtist.AutoLevels(zmin, zmax, Math.Max(n, 1));
        }
        if (!filled) c.LineStyle = "-";
        // then an optional LineSpec and the LineColor, LineWidth and LineStyle pairs
        var next = numeric.Length;
        if ((a.Length - next) % 2 == 1 && Specs.IsText(a[next]) && LineSpec.Parse(Specs.Text(a[next])) is { } ls)
        {
            if (ls.Color is { } col) c.Colors = new[] { col };
            if (ls.Line is { } st) c.LineStyle = st;
            next++;
        }
        var pairs = Pairs(a, next);
        if (pairs.TryGetValue("linecolor", out var color) && !(Specs.IsText(color) && Specs.Text(color) == "flat"))
            c.Colors = new[] { IsNone(color) ? SKColors.Transparent : Specs.Color(color) };
        if (pairs.TryGetValue("linewidth", out var width)) c.LineWidth = D(width);
        if (pairs.TryGetValue("linestyle", out var style)) c.LineStyle = Specs.Text(style);
        ax.Add(c);
        return c;
    }

    static ImageArtist ImageSc(PlotSession s, MValue[] a, bool scaled)
    {
        // imagesc(C), imagesc(x, y, C), imagesc(..., [clo chi])
        var nums = a.TakeWhile(x => x is Mat { IsChar: false }).ToList();
        double[]? clim = null;
        if (scaled && nums.Count > 1 && ((Mat)nums[^1]).Numel == 2 && nums.Count is 2 or 4) { clim = ((Mat)nums[^1]).Re; nums.RemoveAt(nums.Count - 1); }
        var c = (Mat)nums[nums.Count == 3 ? 2 : 0];
        int rows = c.Dims[0], cols = c.Dims[1];
        double x0 = 1, x1 = cols, y0 = 1, y1 = rows;
        if (nums.Count == 3)
        {
            var x = ((Mat)nums[0]).Re; var y = ((Mat)nums[1]).Re;
            x0 = x[0]; x1 = x[^1]; y0 = y[0]; y1 = y[^1];
        }
        double dx = cols > 1 ? (x1 - x0) / (cols - 1) : 1, dy = rows > 1 ? (y1 - y0) / (rows - 1) : 1;
        var ax = s.AxesForPlot();
        var im = new ImageArtist
        {
            Rows = rows, Cols = cols, Values = Specs.RowMajor(c), Cmap = Specs.Cmap(s.Colormap),
            Origin = "upper", Interpolation = "nearest",
            ExtentValue = (x0 - dx / 2, x1 + dx / 2, y1 + dy / 2, y0 - dy / 2),
        };
        if (clim != null) { im.VMin = clim[0]; im.VMax = clim[1]; }
        ax.Add(im);
        var ext = im.Extent;
        ax.XLimSet = (ext.L, ext.R);
        ax.YLimSet = (ext.B, ext.T);
        // As in MATLAB, imagesc stretches to fill the axes: x and y usually have unrelated units.
        if (ax.AspectMode is null) ax.AspectIsAuto = true;
        return im;
    }

    // Limits that are already fixed (an image fixes its own) carry the direction, so they have to be turned too.
    static void SetYDirection(Axes ax, bool inverted)
    {
        ax.YInverted = inverted;
        if (ax.YLimSet is var (bottom, top))
            ax.YLimSet = inverted ? (Math.Max(bottom, top), Math.Min(bottom, top)) : (Math.Min(bottom, top), Math.Max(bottom, top));
    }

    static ImageArtist ImShow(PlotSession s, MValue[] a)
    {
        var m = (Mat)a[0];
        var ax = s.AxesForPlot();
        var im = new ImageArtist { Interpolation = "nearest", Origin = "upper" };
        if (m.Dims.Length == 3 && m.Dims[2] is 3 or 4)
        {
            int r = m.Dims[0], c = m.Dims[1], k = m.Dims[2];
            var px = new byte[r * c * 4];
            double scale = m.Class == MClass.UInt8 ? 1 : m.Class == MClass.UInt16 ? 1.0 / 257 : 255;
            for (int i = 0; i < r; i++)
                for (int j = 0; j < c; j++)
                {
                    int q = i * c + j;
                    for (int ch = 0; ch < 3; ch++) px[4 * q + ch] = (byte)Math.Clamp(Math.Round(m.Re[i + j * r + ch * r * c] * scale), 0, 255);
                    px[4 * q + 3] = k == 4 ? (byte)Math.Clamp(Math.Round(m.Re[i + j * r + 3 * r * c] * scale), 0, 255) : (byte)255;
                }
            im.Rgba = px; im.Rows = r; im.Cols = c;
        }
        else if (m.Dims.Length == 2)
        {
            im.Rows = m.Dims[0]; im.Cols = m.Dims[1];
            im.Values = Specs.RowMajor(m);
            im.Cmap = Specs.Cmap("gray");
            if (m.Class == MClass.UInt8) { im.VMin = 0; im.VMax = 255; }
            else if (m.IsLogical || m.IsFloat) { im.VMin = 0; im.VMax = 1; }
            if (a.Length > 1 && a[1] is Mat { IsChar: false, Numel: 2 } lim) { im.VMin = lim.Re[0]; im.VMax = lim.Re[1]; }
        }
        else throw new MatException("MATLAB:imshow:invalidSize", "imshow: image data must be M-by-N or M-by-N-by-3.");
        ax.Add(im);
        ax.AspectMode = "equal"; ax.AspectIsAuto = false; ax.AspectValue = 1;
        var ext = im.Extent;
        ax.XLimSet = (ext.L, ext.R);
        ax.YLimSet = (ext.B, ext.T);
        return im;
    }

    static Quiver QuiverFn(PlotSession s, MValue[] a)
    {
        // quiver(u, v), quiver(x, y, u, v), + scale (number or 'off') + LineSpec
        var numeric = a.TakeWhile(x => x is Mat { IsChar: false }).ToList();
        double scaleFactor = 1;                                   // MATLAB's default; the 0.9 lives inside MatlabQuiverScale
        bool autoscale = true;
        int tail = numeric.Count;
        // a trailing scalar after the data is the scale; the data blocks are 2 (u,v) or 4 (x,y,u,v) arrays
        if (numeric.Count is 3 or 5 && ((Mat)numeric[^1]).Numel == 1) { scaleFactor = ((Mat)numeric[^1]).Re[0]; tail--; }
        if (a.Length > numeric.Count && Specs.IsText(a[numeric.Count]) && Specs.Text(a[numeric.Count]) == "off") autoscale = false;
        double[] x, y, u, v;
        int m, n;
        if (tail >= 4)
        {
            var mx = (Mat)numeric[0]; var my = (Mat)numeric[1]; var mu = (Mat)numeric[2]; var mv = (Mat)numeric[3];
            if (mx.Numel == mu.Numel) { x = mx.Re; y = my.Re; }
            else
            {
                // vectors x (cols) and y (rows) against matrices u, v
                int rows = mu.Dims[0], cols = mu.Dims[1];
                x = new double[rows * cols]; y = new double[rows * cols];
                for (int j = 0; j < cols; j++) for (int i = 0; i < rows; i++) { x[j * rows + i] = mx.Re[j]; y[j * rows + i] = my.Re[i]; }
            }
            u = mu.Re; v = mv.Re;
            m = mu.Dims[0]; n = mu.Dims[1];
            if (mx.Numel == mu.Numel && (mu.Dims[0] == 1 || mu.Dims[1] == 1)) { n = (int)Math.Sqrt(mu.Numel); m = n; }   // vector input: effective square grid
        }
        else
        {
            var mu = (Mat)numeric[0]; var mv = (Mat)numeric[1];
            int rows = mu.Dims[0], cols = mu.Dims[1];
            x = new double[rows * cols]; y = new double[rows * cols];
            for (int j = 0; j < cols; j++) for (int i = 0; i < rows; i++) { x[j * rows + i] = j + 1; y[j * rows + i] = i + 1; }
            u = mu.Re; v = mv.Re;
            m = rows; n = cols;
        }
        if (x.Length != u.Length || u.Length != v.Length || x.Length != y.Length)
            throw new MatException("MATLAB:quiver:sizeMismatch", "quiver: X, Y, U and V must have the same number of elements.");
        double k = autoscale ? MatlabQuiverScale(x, y, u, v, m, n, scaleFactor) : 1;
        var ax = s.AxesForPlot();
        var q = new Quiver(x, y, u.Select(e => e * k).ToArray(), v.Select(e => e * k).ToArray()) { Color = SKColor.Parse(PlotSession.ColorOrder[0]) };
        // an optional line specification or 'off', then Name,Value pairs
        for (int i = numeric.Count; i < a.Length; i++)
        {
            if (!Specs.IsText(a[i])) continue;
            var name = Specs.Text(a[i]).ToLowerInvariant();
            if (name is "color" or "linewidth" or "displayname" && i + 1 < a.Length)
            {
                var value = a[++i];
                if (name == "color") q.Color = Specs.Color(value);
                else if (name == "linewidth") q.LineWidth = D(value);
                else q.Label = Specs.Text(value);
            }
            else if (LineSpec.Parse(name) is { Color: { } col }) q.Color = col;
        }
        ax.Add(q);
        return q;
    }

    /// <summary>
    /// quiver.m: delx = range(x)/n, dely = range(y)/m (n columns, m rows); the longest arrow is scale * 0.9 * sqrt(delx^2 + dely^2) long.
    /// </summary>
    static double MatlabQuiverScale(double[] x, double[] y, double[] u, double[] v, int m, int n, double scale)
    {
        double delx = (x.Max() - x.Min()) / Math.Max(n, 1), dely = (y.Max() - y.Min()) / Math.Max(m, 1);
        double del = delx * delx + dely * dely;
        if (del <= 0) return 1;
        double maxLen = 0;
        for (int i = 0; i < u.Length; i++)
        {
            double len = Math.Sqrt((u[i] * u[i] + v[i] * v[i]) / del);
            if (double.IsFinite(len) && len > maxLen) maxLen = len;
        }
        return maxLen > 0 ? scale * 0.9 / maxLen : 1;
    }

    // ================================================================ output / properties
    static double? ResolutionOpt(MValue[] a)
    {
        for (int i = 2; i + 1 < a.Length; i++)
            if (Specs.IsText(a[i]) && Specs.Text(a[i]).Equals("Resolution", StringComparison.OrdinalIgnoreCase)) return D(a[i + 1]);
        return null;
    }

    /// <summary>A drawing function gives its handle only when asked: without a semicolon it prints nothing.</summary>
    static MValue[] Handle(int outputs, double handle) => outputs > 0 ? One(Num(handle)) : None;

    static void SaveAs(PlotSession s, MValue target, string file, double? dpi)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        if (ext is not ".png")
            throw new MatException("MATLAB:saveas:unsupportedFormat", $"Unsupported output format '{(ext == "" ? "(none)" : ext)}': NDSharp.Plot renders PNG only.");
        PlotFigure fig = target is Mat { Numel: 1 } m && s.Resolve(m.Re[0]) switch
        {
            PlotFigure f => f,
            PlotAxes ax => ax.Figure,
            _ => null,
        } is { } found ? found : s.Gcf();
        fig.Layout();
        File.WriteAllBytes(file, dpi is { } d ? fig.RenderPng(d) : fig.RenderPng());
    }

    /// <summary>The value of an XScale or YScale property: 'linear' or 'log'.</summary>
    static string Scale(MValue v, string name)
    {
        string t = Specs.IsText(v) ? Specs.Text(v).ToLowerInvariant() : "";
        if (t is "linear" or "log") return t;
        throw new MatException("MATLAB:graphics:invalidPropertyValue", $"Invalid value for '{name}': use 'linear' or 'log'.");
    }

    static void SetProps(PlotSession s, MValue[] a)
    {
        if (a.Length < 3) return;
        object? target = a[0] is Mat { Numel: 1 } h ? s.Resolve(h.Re[0]) : null;
        for (int i = 1; i + 1 < a.Length; i += 2)
        {
            string name = Specs.Text(a[i]);
            switch (target)
            {
                case Line2D l: ApplyLineProps(l, new() { (name, a[i + 1]) }); break;
                case PlotFigure f: SetFigureProp(f, name, a[i + 1]); break;
                case PlotAxes ax:
                    switch (name.ToLowerInvariant())
                    {
                        case "xlim": { var v = ((Mat)a[i + 1]).Re; ax.XLimSet = (v[0], v[1]); break; }
                        case "ylim": { var v = ((Mat)a[i + 1]).Re; ax.YLimSet = (v[0], v[1]); break; }
                        case "xgrid": case "ygrid": ax.Grid = Specs.Text(a[i + 1]) == "on"; break;
                        case "xscale": ax.XScale = Scale(a[i + 1], name); break;
                        case "yscale": ax.YScale = Scale(a[i + 1], name); break;
                        default: throw new MatException("MATLAB:graphics:unknownProperty", $"Unrecognized property '{name}' for class 'Axes'.");
                    }
                    break;
                default: throw new MatException("MATLAB:graphics:invalidHandle", "set: invalid or deleted object handle.");
            }
        }
    }
}






