using MatSharpLib.NDSharpBridge;
using MatSharpLib.Plot;
using MatSharpLib.Runtime;
using NDSharp.Plot;
using SkiaSharp;

namespace MatSharpLib.Tests;

public class PlotTests
{
    sealed class Rig
    {
        public MatEngine Engine = new(TextWriter.Null, TextWriter.Null);
        public PlotSession Session;
        public List<(int number, byte[] png)> Shown = new();
        public Rig() { NDSharpFunctions.Register(Engine); Session = PlotFunctions.Register(Engine, (n, png) => Shown.Add((n, png))); }
        public void Run(string code) => Engine.Run(code);
        public byte[] Png(string code)
        {
            Run(code);
            var fig = Session.Gcf();
            return Session.RenderFigure(fig);
        }
    }

    [Theory]
    [InlineData("fill([0 1 1], [0 0 1], 'r')")]
    [InlineData("bar([1 2 3])")]
    [InlineData("scatter([1 2], [3 4])")]
    [InlineData("imagesc([1 2; 3 4])")]
    [InlineData("contourf([1 2; 3 4])")]
    [InlineData("stem([1 2 3])")]
    [InlineData("stem([0 1], [2 3], 'Color', [1 0 0])")]
    public void DrawingWithoutASemicolonPrintsNothing(string call)
    {
        var engine = new MatEngine(); PlotFunctions.Register(engine);
        Assert.Equal("", engine.CaptureOutput(call));
        Assert.NotEqual("", engine.CaptureOutput("h = " + call));
    }

    [Fact]
    public void SchematicGivesTheSvgOrShowsIt()
    {
        var rig = new Rig();
        rig.Run("parts = {'battery 0,2 0,0 E = 12 V'; '% a comment'; 'resistor 0,2 2,2 R_1'}; svg = schematic(parts, 'Title');");
        Assert.Empty(rig.Session.Schematics);
        Assert.StartsWith("<svg", ((Mat)rig.Engine.GetVariable("svg")!).AsString());
        rig.Run("schematic(parts); schematic(sprintf('ground 0,0\\nresistor 0,0 2,0 R'));");
        Assert.Equal(2, rig.Session.Schematics.Count);
        Assert.Empty(rig.Shown);
        var e = Assert.Throws<MatException>(() => rig.Run("schematic({'ground 0,0'; 'resistr 0,0 2,0'})"));
        Assert.Contains("line 2", e.Message);
    }

    [Theory]
    [InlineData("plot(q)")]
    [InlineData("plot(1:3, q, 'o-')")]
    [InlineData("bar(q)")]
    public void WritingIntoAnArrayAfterPlottingItDoesNotChangeTheFigure(string call)
    {
        const string fill = "q = zeros(1, 3); for k = 1:3, q(k) = k; end; ";
        var kept = new Rig().Png(fill + call + ";");
        var overwritten = new Rig().Png(fill + call + "; for k = 1:3, q(k) = 4 - k; end");
        Assert.Equal(kept, overwritten);
    }

    [Fact]
    public void BarTakesItsColours()
    {
        var rig = new Rig();
        rig.Run("bar([1 2], [3 4], 'FaceColor', [1 0 0], 'EdgeColor', 'none');");
        var bars = rig.Session.Gca().Artists.OfType<RectPatch>().ToList();
        Assert.Equal(2, bars.Count);
        Assert.All(bars, b => Assert.Equal((new SkiaSharp.SKColor(255, 0, 0), null), (b.FaceColor, b.EdgeColor)));
    }

    [Fact]
    public void StackedSubplotsAreMovedApartWhenTheirTitlesRunIntoTheTicks()
    {
        var rig = new Rig();
        rig.Run("figure('Position', [100 100 900 600]); for k = 1:4, subplot(4, 1, k), plot([1 2 3]), title('a title'), end");
        var figure = rig.Session.Gcf();
        Assert.NotEqual(figure.RenderPng(), rig.Session.RenderFigure(figure));
        Assert.False(figure.Tight);
    }

    [Fact]
    public void ContourTakesItsLineColourAndWidth()
    {
        var rig = new Rig();
        rig.Run("[X, Y] = meshgrid(linspace(0,1,10)); contour(X, Y, X + Y, 4, 'LineColor', [1 0 0], 'LineWidth', 3);");
        var contour = rig.Session.Gca().Artists.OfType<ContourArtist>().Single();
        Assert.Equal([new SkiaSharp.SKColor(255, 0, 0)], contour.Colors);
        Assert.Equal(3, contour.LineWidth);
    }

    [Fact]
    public void AWavFileKeepsChannelsRateAndSamples()
    {
        var file = Path.Combine(Path.GetTempPath(), $"matsharp-{Guid.NewGuid():N}.wav").Replace('\\', '/');
        try
        {
            var rig = new Rig();
            rig.Run($"y = [0 0.5; -0.5 -1; 0.25 2]; audiowrite('{file}', y, 8000); [z, fs] = audioread('{file}'); d = max(abs(z - min(y, 32767/32768))(:));");
            Assert.Equal(0, ((Mat)rig.Engine.GetVariable("d")!).Re[0]);
            Assert.Equal(8000, ((Mat)rig.Engine.GetVariable("fs")!).Re[0]);
            Assert.Equal([3, 2], ((Mat)rig.Engine.GetVariable("z")!).Dims);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ReadMatrixSkipsTheHeaderAndMarksTextAsNaN()
    {
        var file = Path.Combine(Path.GetTempPath(), $"matsharp-{Guid.NewGuid():N}.csv").Replace('\\', '/');
        try
        {
            File.WriteAllText(file, "time,power,state\n2026-01-01T00:00:00,1.5,1\n2026-01-01T01:00:00,,0\n");
            var rig = new Rig();
            rig.Run($"M = readmatrix('{file}'); s = size(M); p = M(1, 2); n = sum(isnan(M(:)));");
            Assert.Equal([2.0, 3.0], ((Mat)rig.Engine.GetVariable("s")!).Re);
            Assert.Equal(1.5, ((Mat)rig.Engine.GetVariable("p")!).Re[0]);
            Assert.Equal(3, ((Mat)rig.Engine.GetVariable("n")!).Re[0]);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void SoundPutsAPlayerUnderTheCell()
    {
        var rig = new Rig();
        rig.Run("sound([0 0.5 -0.5], 8000); soundsc([1 2 3]);");
        Assert.Equal(2, rig.Session.Schematics.Count);
        Assert.StartsWith("<audio controls src=\"data:audio/wav;base64,UklGR", rig.Session.Schematics[0]);
    }

    [Theory]
    [InlineData("hann(5)", new[] { 0, 0.5, 1, 0.5, 0 })]
    [InlineData("hamming(3)", new[] { 0.08, 1, 0.08 })]
    [InlineData("blackman(3)", new[] { 0.0, 1, 0 })]
    [InlineData("hann(1)", new[] { 1.0 })]
    public void Windows(string call, double[] expected)
    {
        var rig = new Rig();
        rig.Run($"w = {call};");
        var w = ((Mat)rig.Engine.GetVariable("w")!).Re;
        Assert.Equal(expected.Length, w.Length);
        for (int i = 0; i < w.Length; i++) Assert.Equal(expected[i], w[i], 12);
    }

    [Fact]
    public void ImagescFillsTheAxesAndAxisXyPutsTheFirstRowAtTheBottom()
    {
        var rig = new Rig();
        // two rows over a long x range: with equal aspect the picture would be a line a few pixels high
        var png = rig.Png("imagesc([0 2], [0 2000], [1 1; 2 2]); axis xy");
        using var bmp = SKBitmap.Decode(png);
        SKColor low = bmp.GetPixel(bmp.Width / 2, bmp.Height * 3 / 4), high = bmp.GetPixel(bmp.Width / 2, bmp.Height / 4);
        Assert.True(high.Red > 200 && high.Green > 200, $"the larger value is on top: {high}");
        Assert.True(low.Blue > low.Red, $"the smaller value is at the bottom: {low}");
    }

    static int Count(byte[] png, Func<SKColor, bool> pred)
    {
        using var bmp = SKBitmap.Decode(png);
        int n = 0;
        for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) if (pred(bmp.GetPixel(x, y))) n++;
        return n;
    }

    static bool Red(SKColor c) => c.Red > 200 && c.Green < 60 && c.Blue < 60;
    static bool Blue(SKColor c) => c.Blue > 200 && c.Red < 60 && c.Green < 60;

    [Theory]
    [InlineData("r", true, false, false)]
    [InlineData("--", false, true, false)]
    [InlineData("r--o", true, true, true)]
    [InlineData("ko", true, false, true)]
    [InlineData("-.g", true, true, false)]
    [InlineData("b:", true, true, false)]
    public void LineSpecParses(string spec, bool color, bool line, bool marker)
    {
        var p = LineSpec.Parse(spec);
        Assert.NotNull(p);
        Assert.Equal(color, p!.Value.Color != null);
        Assert.Equal(line, p.Value.Line != null);
        Assert.Equal(marker, p.Value.Marker != null);
    }

    [Theory]
    [InlineData("LineWidth")]
    [InlineData("Color")]
    [InlineData("rr")]       // two colours
    [InlineData("--:")]      // two styles
    [InlineData("")]
    public void NonSpecsAreRejected(string text) => Assert.Null(LineSpec.Parse(text));

    [Fact]
    public void PlotDrawsALineInTheRequestedColour()
    {
        var rig = new Rig();
        var png = rig.Png("x = 0:0.1:5; plot(x, sin(x), 'r', 'LineWidth', 2);");
        Assert.Equal(0x89, png[0]);
        using var bmp = SKBitmap.Decode(png);
        Assert.Equal((560, 420), (bmp.Width, bmp.Height));
        Assert.True(Count(png, Red) > 200);
        Assert.Equal(0, Count(png, Blue));
    }

    [Fact]
    public void HoldOnAccumulatesAndHoldOffReplaces()
    {
        var rig = new Rig();
        rig.Run("plot(1:3, 1:3); hold on; plot(1:3, 3:-1:1); plot(1:3, [2 2 2]);");
        Assert.Equal(3, rig.Session.Gca().Artists.Count);
        Assert.True(rig.Session.IsHeld(rig.Session.Gca()));
        rig.Run("hold off; plot(1:3, [1 4 9]);");
        Assert.Single(rig.Session.Gca().Artists);
    }

    [Fact]
    public void ColourOrderFollowsMatlabDefaults()
    {
        var rig = new Rig();
        rig.Run("hold on; plot(1:3, 1:3); plot(1:3, 3:-1:1);");
        var lines = rig.Session.Gca().Artists.OfType<Line2D>().ToList();
        Assert.Equal(SKColor.Parse("#0072BD"), lines[0].Color);
        Assert.Equal(SKColor.Parse("#D95319"), lines[1].Color);
    }

    [Fact]
    public void MatrixColumnsBecomeSeparateLines()
    {
        var rig = new Rig();
        rig.Run("plot([1 2 3]', [1 2; 3 4; 5 6]);");
        Assert.Equal(2, rig.Session.Gca().Artists.OfType<Line2D>().Count());
    }

    [Fact]
    public void PlotWithOnlyMarkersHasNoLine()
    {
        var rig = new Rig();
        rig.Run("plot(1:3, 1:3, 'o');");
        var l = rig.Session.Gca().Artists.OfType<Line2D>().Single();
        Assert.Equal("None", l.LineStyle);
        Assert.Equal("o", l.Marker);
    }

    [Fact]
    public void LabelsTitleGridAndLimits()
    {
        var rig = new Rig();
        rig.Run("plot(1:5); xlabel('time'); ylabel('value'); title('T'); grid on; xlim([0 10]); ylim([-1 6]);");
        var ax = rig.Session.Gca();
        Assert.Equal(("time", "value", "T", true), (ax.XLabel, ax.YLabel, ax.Title, ax.Grid));
        Assert.Equal(((0.0, 10.0), (-1.0, 6.0)), (ax.XLim, ax.YLim));
        Assert.Equal("[0 10]", ((Mat)rig.Engine.Eval("mat2str(xlim)")).AsString());
    }

    [Fact]
    public void CommandSyntaxWorks()
    {
        var rig = new Rig();
        rig.Run("plot(1:3); hold on\ngrid on\naxis equal\nhold off");
        var ax = rig.Session.Gca();
        Assert.True(ax.Grid);
        Assert.Equal("equal", ax.AspectMode);
        Assert.False(rig.Session.IsHeld(ax));
    }

    [Fact]
    public void LegendUsesLabelsInOrder()
    {
        var rig = new Rig();
        rig.Run("hold on; plot(1:3, 'r'); plot(3:-1:1, 'b'); legend('up', 'down', 'Location', 'northwest');");
        var lg = rig.Session.Gca().Legend!;
        Assert.Equal(new[] { "up", "down" }, lg.Entries.Select(e => e.Label).ToArray());
        Assert.Equal("upper left", lg.Location);
    }

    [Fact]
    public void LegendFromDisplayName()
    {
        var rig = new Rig();
        rig.Run("hold on; plot(1:3, 'DisplayName', 'a'); plot(3:-1:1, 'DisplayName', 'b'); legend show".Replace(" show", ""));
        Assert.Equal(new[] { "a", "b" }, rig.Session.Gca().Legend!.Entries.Select(e => e.Label).ToArray());
    }

    [Fact]
    public void SubplotLaysOutAGridAndReusesCells()
    {
        var rig = new Rig();
        rig.Run("subplot(2,1,1); plot(1:3); subplot(2,1,2); plot(3:-1:1); subplot(2,1,1); hold on; plot(2:4);");
        var fig = rig.Session.Gcf();
        Assert.Equal(2, fig.Axes.Count);
        Assert.Equal(2, fig.Axes.First().Artists.Count);
        rig.Run("subplot(221);");
        // subplot(2,2,1) covers the top-left quadrant: it deletes the top (2,1,1) axes but not the bottom (2,1,2) one
        Assert.Equal(2, fig.Axes.Count);
        Assert.Equal(1, fig.Axes.Count(a => a.Cell == GridCell.Single(2, 2, 0)));
    }

    [Fact]
    public void FigureNumbersAndSelection()
    {
        var rig = new Rig();
        rig.Run("figure; plot(1:3); figure; plot(1:2); figure(1);");
        Assert.Equal(1, rig.Session.Gcf().Number);
        Assert.Equal(2, rig.Session.Figures.Count);
        rig.Run("close(1);");
        Assert.Single(rig.Session.Figures);
        rig.Run("close all");
        Assert.Empty(rig.Session.Figures);
    }

    [Fact]
    public void SaveasWritesAPng()
    {
        var rig = new Rig();
        var path = Path.Combine(Path.GetTempPath(), $"matsharp_{Guid.NewGuid():N}.png");
        try
        {
            rig.Run($"plot(1:10, (1:10).^2, 'b'); saveas(gcf, '{path.Replace('\\', '/')}');");
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(0x89, bytes[0]);
            Assert.True(Count(bytes, Blue) > 100);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SaveasRejectsFormatsItCannotWrite()
    {
        var rig = new Rig();
        rig.Run("plot(1:3)");
        var ex = Assert.Throws<MatException>(() => rig.Run("saveas(gcf, 'x.pdf')"));
        Assert.Contains("PNG only", ex.Message);
    }

    [Fact]
    public void PlotErrorsAreMatlabErrors()
    {
        var rig = new Rig();
        Assert.Contains("same length", Assert.Throws<MatException>(() => rig.Run("plot(1:3, 1:4)")).Message);
        Assert.Contains("Unrecognized property", Assert.Throws<MatException>(() => rig.Run("plot(1:3, 'Bogus', 1)")).Message);
        Assert.Contains("nothing in the current axes", Assert.Throws<MatException>(() => rig.Run("figure; plot(1:3); colorbar")).Message);
    }

    [Fact]
    public void ContourfWithColorbar()
    {
        var rig = new Rig();
        var png = rig.Png("[X, Y] = meshgrid(linspace(0,1,30)); Z = X + Y; contourf(X, Y, Z, 8); colorbar; axis equal");
        var fig = rig.Session.Gcf();
        Assert.Equal(2, fig.Axes.Count);                                           // plot axes + colorbar axes
        Assert.True(Count(png, c => c.Red > 230 && c.Green > 200 && c.Blue < 90) > 50, "yellow end of the colormap");
        Assert.True(Count(png, c => c.Red < 100 && c.Green < 40 && c.Blue > 60) > 50, "purple end of the colormap");
    }

    [Fact]
    public void ContourReadsMatricesInColumnMajorOrder()
    {
        // Z grows with the column index only: level lines must be vertical, so X spans the data width and Y the height
        var rig = new Rig();
        rig.Run("[X, Y] = meshgrid(1:4, 1:3); Z = X; contour(X, Y, Z);");
        var c = rig.Session.Gca().Artists.OfType<ContourArtist>().Single();
        Assert.Equal(new double[] { 1, 2, 3, 4 }, c.Xs);
        Assert.Equal(new double[] { 1, 2, 3 }, c.Ys);
        Assert.Equal(new double[] { 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4 }, c.Z);   // row-major: three identical rows
    }

    [Fact]
    public void ImagescShowsRowOneOnTop()
    {
        var rig = new Rig();
        rig.Run("imagesc([1 2; 3 4]); colorbar;");
        var ax = rig.Session.Gcf().Axes[0];
        var im = ax.Artists.OfType<ImageArtist>().Single();
        Assert.Equal(new double[] { 1, 2, 3, 4 }, im.Values);
        Assert.Equal((0.5, 2.5), ((double)ax.XLimSet!.Value.Lo, (double)ax.XLimSet.Value.Hi));
        Assert.True(ax.YLimSet!.Value.Lo > ax.YLimSet.Value.Hi, "y axis points down for images");
        Assert.NotNull(ax.Colorbar);
    }

    [Fact]
    public void ImagescHonoursColorLimitsAndColormap()
    {
        var rig = new Rig();
        rig.Run("imagesc([1 2; 3 4], [0 10]); colormap gray;");
        var im = rig.Session.Gca().Artists.OfType<ImageArtist>().Single();
        Assert.Equal((0.0, 10.0), (im.VMin!.Value, im.VMax!.Value));
        Assert.Equal("gray", im.Cmap.Name);
    }

    [Fact]
    public void QuiverScalesArrowsToTheGridSpacing()
    {
        var rig = new Rig();
        var png = rig.Png("[X, Y] = meshgrid(1:5); quiver(X, Y, ones(5), zeros(5), 'r');");
        var q = rig.Session.Gca().Artists.OfType<Quiver>().Single();
        Assert.Equal(25, q.X.Length);
        // quiver.m: delx = dely = range/n = 4/5, so the longest arrow is 0.9 * sqrt(0.8^2 + 0.8^2) long
        Assert.Equal(0.9 * Math.Sqrt(2 * 0.64), q.DX[0], 12);
        Assert.Equal(0.0, q.DY[0], 12);
        Assert.True(Count(png, Red) > 200);
    }

    [Fact]
    public void QuiverScaleOffKeepsDataUnits()
    {
        var rig = new Rig();
        rig.Run("quiver([1 2], [1 1], [3 4], [0 0], 'off');");
        var q = rig.Session.Gca().Artists.OfType<Quiver>().Single();
        Assert.Equal(new double[] { 3, 4 }, q.DX);
    }

    [Fact]
    public void ScatterWithColourVectorUsesTheColormap()
    {
        var rig = new Rig();
        rig.Run("scatter(1:5, 1:5, 40, [1 2 3 4 5]); colorbar;");
        var sc = rig.Session.Gcf().Axes[0].Artists.OfType<NDSharp.Plot.Scatter>().Single();
        Assert.Equal(new double[] { 1, 2, 3, 4, 5 }, sc.Values);
        Assert.NotNull(rig.Session.Gcf().Axes[0].Colorbar);
    }

    [Fact]
    public void BarAndHistogram()
    {
        var rig = new Rig();
        rig.Run("bar([3 5 2]);");
        Assert.Equal(3, rig.Session.Gca().Artists.OfType<RectPatch>().Count());
        rig.Run("hold off; [n, c] = histogram([1 1 2 2 2 3], 3);");
        Assert.Equal("[2 3 1]", ((Mat)rig.Engine.Eval("mat2str(n)")).AsString());
    }

    [Fact]
    public void SemilogySetsLogScale()
    {
        var rig = new Rig();
        rig.Run("semilogy(1:5, [1 10 100 1000 10000]);");
        Assert.Equal("log", rig.Session.Gca().YScale);
        Assert.Equal("linear", rig.Session.Gca().XScale);
    }

    [Fact]
    public void FlushFiguresSendsEachOpenFigureToTheSink()
    {
        var rig = new Rig();
        rig.Run("figure; plot(1:3); figure; plot(3:-1:1);");
        Assert.Equal(2, rig.Session.FlushFigures());
        Assert.Equal(new[] { 1, 2 }, rig.Shown.Select(s => s.number).ToArray());
        Assert.All(rig.Shown, s => Assert.Equal(0x89, s.png[0]));
        Assert.Empty(rig.Session.Figures);
    }

    [Fact]
    public void SetChangesLineProperties()
    {
        var rig = new Rig();
        rig.Run("h = plot(1:3); set(h, 'Color', 'k', 'LineWidth', 3);");
        var l = rig.Session.Gca().Artists.OfType<Line2D>().Single();
        Assert.Equal(SKColors.Black, l.Color);
        Assert.Equal(4.0, l.LineWidth);
    }

    [Fact]
    public void SetChangesAxesScale()
    {
        var rig = new Rig();
        rig.Run("plot(1:5, [1 10 100 1000 10000]); set(gca, 'YScale', 'log', 'XScale', 'log');");
        Assert.Equal("log", rig.Session.Gca().YScale);
        Assert.Equal("log", rig.Session.Gca().XScale);
        rig.Run("set(gca, 'YScale', 'linear');");
        Assert.Equal("linear", rig.Session.Gca().YScale);
        Assert.Throws<MatException>(() => rig.Run("set(gca, 'YScale', 'logarithmic');"));
    }

    [Fact]
    public void StairsDrawsAStaircase()
    {
        var rig = new Rig();
        rig.Run("stairs([0 1 2], [5 7 6], 'r', 'LineWidth', 2);");
        var l = rig.Session.Gca().Artists.OfType<Line2D>().Single();
        Assert.Equal(new double[] { 0, 1, 1, 2, 2 }, l.X);
        Assert.Equal(new double[] { 5, 5, 7, 7, 6 }, l.Y);
        rig.Run("hold off; stairs([1 3; 2 4]);");
        var cols = rig.Session.Gca().Artists.OfType<Line2D>().ToList();
        Assert.Equal(2, cols.Count);
        Assert.Equal(new double[] { 1, 2, 2 }, cols[0].X);
        Assert.Equal(new double[] { 3, 3, 4 }, cols[1].Y);
    }
}



