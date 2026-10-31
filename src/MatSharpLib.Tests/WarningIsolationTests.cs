// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

public class WarningIsolationTests
{
    [Fact]
    public void NewEngineDoesNotStealExistingEngineWarnings()
    {
        var firstOutput = new StringWriter();
        var secondOutput = new StringWriter();
        var first = new MatEngine(firstOutput);
        var second = new MatEngine(secondOutput);
        first.Run("x = inv([1 2; 2 4]);");
        Assert.Contains("Matrix is singular", firstOutput.ToString());
        Assert.Equal("", secondOutput.ToString());
    }

    [Fact]
    public void CaptureOutputRestoresWriterAfterFailureAndKeepsWarningsLocal()
    {
        var original = new StringWriter();
        var other = new StringWriter();
        var engine = new MatEngine(original);
        _ = new MatEngine(other);
        Assert.Throws<MatException>(() => engine.CaptureOutput("x = missing_variable;"));
        engine.Run("x = inv([1 2; 2 4]);");
        Assert.Contains("Matrix is singular", original.ToString());
        Assert.Equal("", other.ToString());
        Assert.Contains("Matrix is singular", engine.CaptureOutput("x = inv([1 2; 2 4]);"));
    }

    [Fact]
    public async Task ConcurrentEnginesKeepDistinctErrorWriters()
    {
        var writers = Enumerable.Range(0, 8).Select(_ => new StringWriter()).ToArray();
        var engines = writers.Select(writer => new MatEngine(writer)).ToArray();
        await Task.WhenAll(engines.Select(engine => Task.Run(() =>
        {
            for (int i = 0; i < 3; i++) engine.Run("x = inv([1 2; 2 4]);");
        })));
        foreach (var writer in writers)
            Assert.Equal(3, writer.ToString().Split("Warning:", StringSplitOptions.None).Length - 1);
    }
}
