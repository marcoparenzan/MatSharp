// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

public class FormatIsolationTests
{
    [Fact]
    public void AnotherEngineDoesNotChangeShortFormat()
    {
        var first = new MatEngine(TextWriter.Null);
        var second = new MatEngine(TextWriter.Null);
        first.Run("format short;");
        second.Run("format long;");
        Assert.Equal("0.3333\n", first.CaptureOutput("disp(1/3);"));
        Assert.Equal("0.333333333333333\n", second.CaptureOutput("disp(1/3);"));
    }

    [Fact]
    public void FormatPersistsAfterExceptionAndNewEnginesStartShort()
    {
        var engine = new MatEngine(TextWriter.Null);
        Assert.Throws<MatException>(() => engine.Run("format long; x=missing_variable;"));
        Assert.Equal("0.333333333333333\n", engine.CaptureOutput("disp(1/3);"));
        var another = new MatEngine(TextWriter.Null);
        Assert.Equal("0.3333\n", another.CaptureOutput("disp(1/3);"));
        engine.Run("format short;");
        Assert.Equal("0.3333\n", engine.CaptureOutput("disp(1/3);"));
    }

    [Fact]
    public async Task ConcurrentLongAndShortEnginesRenderTheirOwnFormat()
    {
        var engines = Enumerable.Range(0, 8).Select(_ => new MatEngine(TextWriter.Null)).ToArray();
        for (int i = 0; i < engines.Length; i++) engines[i].Run(i % 2 == 0 ? "format short;" : "format long;");
        await Task.WhenAll(engines.Select((engine, i) => Task.Run(() =>
        {
            for (int repeat = 0; repeat < 3; repeat++)
                Assert.Equal(i % 2 == 0 ? "0.3333\n" : "0.333333333333333\n", engine.CaptureOutput("disp(1/3);"));
        })));
    }
}
