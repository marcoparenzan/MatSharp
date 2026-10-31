// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

public class TimerIsolationTests
{
    [Fact]
    public async Task AnotherEngineTicDoesNotResetTheFirstEngine()
    {
        var first = new MatEngine(TextWriter.Null);
        var second = new MatEngine(TextWriter.Null);
        first.Run("tic;");
        await Task.Delay(100);
        second.Run("tic;");
        first.Run("elapsed = toc;");
        Assert.True(Value(first, "elapsed") >= 0.08, "The first engine's timer was reset by another session.");
    }

    [Fact]
    public async Task ExplicitHandleSurvivesImplicitTimerReset()
    {
        var engine = new MatEngine(TextWriter.Null);
        engine.Run("origin = tic();");
        Assert.Equal(MClass.UInt64, Assert.IsType<Mat>(engine.GetVariable("origin")).Class);
        await Task.Delay(100);
        engine.Run("tic; elapsed = toc(origin);");
        Assert.True(Value(engine, "elapsed") >= 0.08);
    }

    [Fact]
    public void NoTicDefaultRemainsNonnegativeAndConstructionDoesNotResetTimers()
    {
        var engine = new MatEngine(TextWriter.Null);
        engine.Run("elapsed = toc;");
        Assert.True(Value(engine, "elapsed") >= 0);
        engine.Run("tic; before = toc;");
        _ = new MatEngine(TextWriter.Null);
        engine.Run("after = toc;");
        Assert.True(Value(engine, "after") >= Value(engine, "before"));
    }

    private static double Value(MatEngine engine, string name) => Assert.IsType<Mat>(engine.GetVariable(name)).Re[0];
}
