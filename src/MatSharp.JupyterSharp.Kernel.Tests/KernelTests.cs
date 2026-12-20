using System.Text;
using JupyterSharp.Kernels.Abstractions;
using MatSharp.JupyterSharp.Kernel;

namespace MatSharp.JupyterSharp.Kernel.Tests;

public class KernelTests
{
    sealed class Sink : IKernelOutputSink
    {
        public StringBuilder Text { get; } = new();
        public List<string> Errors { get; } = [];
        public List<(string Mime, byte[] Data)> Images { get; } = [];
        public void WriteText(string text) => Text.Append(text);
        public void WriteHtml(string html) => Text.Append(html);
        public void WriteError(string message, string? stackTrace = null) => Errors.Add(message);
        public void WriteImage(string mimeType, byte[] data) => Images.Add((mimeType, data));
    }

    static Task Run(MatSharpKernel k, Sink s, string code) => k.ExecuteAsync(code, s, CancellationToken.None);

    [Fact]
    public void PluginAdvertisesTheKernelId()
    {
        var plugin = new MatSharpKernelPlugin();
        Assert.Equal("matsharp", plugin.KernelId);
        Assert.Equal("matsharp", plugin.CreateKernel(null!).Id);
    }

    [Fact]
    public async Task UnterminatedStatementPrintsItsValue()
    {
        var k = new MatSharpKernel(); var s = new Sink();
        await Run(k, s, "x = [1 2 3]");
        Assert.Contains("x =", s.Text.ToString());
        Assert.Contains("1", s.Text.ToString());
    }

    [Fact]
    public async Task WorkspacePersistsAcrossCells()
    {
        var k = new MatSharpKernel(); var s = new Sink();
        await Run(k, s, "a = 21;");
        await Run(k, s, "b = a * 2");
        Assert.Contains("42", s.Text.ToString());
    }

    [Fact]
    public async Task ErrorsAreReportedAndThrown()
    {
        var k = new MatSharpKernel(); var s = new Sink();
        await Assert.ThrowsAnyAsync<Exception>(() => Run(k, s, "undefined_name_xyz + 1"));
        Assert.Single(s.Errors);
    }

    [Fact]
    public async Task OpenFiguresBecomeInlinePngImages()
    {
        var k = new MatSharpKernel(); var s = new Sink();
        await Run(k, s, "plot([1 2 3],[4 5 6]);");
        Assert.Single(s.Images);
        Assert.Equal("image/png", s.Images[0].Mime);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, s.Images[0].Data.Take(4).ToArray());
    }

    [Fact]
    public async Task ASchematicIsShownAsSvgBetweenTheTextAroundIt()
    {
        var k = new MatSharpKernel(); var s = new Sink();
        await Run(k, s, "disp('before'); schematic({'battery 0,2 0,0 E', 'resistor 0,2 0,0 R_1'}(1)); disp('after');");
        var text = s.Text.ToString();
        Assert.InRange(text.IndexOf("<svg"), text.IndexOf("before"), text.IndexOf("after"));
        Assert.Empty(s.Images);
    }

    [Fact]
    public async Task ExitEndsTheCellNotTheSession()
    {
        var k = new MatSharpKernel(); var s = new Sink();
        await Run(k, s, "exit");
        await Run(k, s, "y = 7");
        Assert.Contains("7", s.Text.ToString());
    }
}
