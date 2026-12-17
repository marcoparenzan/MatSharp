using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using Xunit;

namespace MatSharpLib.Tests;

public sealed class ExecutionLimitsTests
{
    private static MatEngine Restricted()
    {
        var engine = new MatEngine(TextWriter.Null);
        engine.Interp.AllowHostAccess = false;
        return engine;
    }

    [Theory]
    [InlineData("x = getenv('PATH');")]
    [InlineData("x = pwd();")]
    [InlineData("cd('..');")]
    [InlineData("run('anything');")]
    [InlineData("source('anything');")]
    [InlineData("addpath('.');")]
    [InlineData("rmpath('.');")]
    [InlineData("exit(1);")]
    [InlineData("quit();")]
    [InlineData("eval('x = getenv(''PATH'');');")]
    [InlineData("f = @getenv; x = f('PATH');")]
    [InlineData("x = feval('getenv', 'PATH');")]
    public void RestrictedScriptCannotReachTheMachine(string code)
    {
        var error = Assert.Throws<MatException>(() => Restricted().Run(code));
        Assert.Contains("not allowed by the host", error.Message);
    }

    [Fact]
    public void AccessIsAllowedByDefault()
    {
        var engine = new MatEngine(TextWriter.Null);
        engine.Run("x = getenv('MATSHARP_NOT_SET'); y = exist('.', 'file');");
        Assert.True(engine.Interp.AllowHostAccess);
        Assert.Null(engine.Interp.CallTimeLimit);
    }

    [Fact]
    public void RestrictedScriptDoesNotSeeFiles()
    {
        var engine = Restricted();
        engine.Run("a = exist('.', 'file');");
        Assert.Equal(0, ((Mat)engine.GetVariable("a")!).Re[0]);
    }

    [Fact]
    public void RestrictedScriptFindsFunctionsOnlyInTheHostFoldersAndByPlainName()
    {
        var folder = Directory.CreateTempSubdirectory("matsharp-limits-").FullName;
        try
        {
            var listed = Directory.CreateDirectory(Path.Combine(folder, "listed")).FullName;
            File.WriteAllText(Path.Combine(listed, "seen.m"), "function y = seen()\n y = 7;\nend\n");
            File.WriteAllText(Path.Combine(folder, "hidden.m"), "function y = hidden()\n y = 1;\nend\n");
            var engine = Restricted();
            engine.Interp.SearchPaths.Add(listed);

            engine.Run("a = seen();");
            Assert.Equal(7, ((Mat)engine.GetVariable("a")!).Re[0]);

            var byPath = Path.Combine(folder, "hidden").Replace('\\', '/');
            Assert.Throws<MatException>(() => engine.Run($"b = feval('{byPath}');"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("while true\n end")]
    [InlineData("while true\n x = 1;\n end")]
    [InlineData("do\n until false")]
    [InlineData("for i = 1:2e9\n end")]
    [InlineData("try\n while true\n end\n catch\n end")]
    [InlineData("eval('while true; end');")]
    public void CallThatRunsTooLongIsStoppedAndCannotBeCaught(string code)
    {
        var engine = new MatEngine(TextWriter.Null);
        engine.Interp.CallTimeLimit = TimeSpan.FromMilliseconds(200);
        Assert.Throws<MatTimeLimitException>(() => engine.Run(code));
    }

    [Fact]
    public void EveryCallFromTheHostGetsItsOwnTime()
    {
        var engine = new MatEngine(TextWriter.Null);
        engine.Run("function y = spin()\n while true\n end\n y = 0;\nend\nfunction y = quick()\n y = 1;\nend");
        engine.Interp.CallTimeLimit = TimeSpan.FromMilliseconds(200);

        Assert.Throws<MatTimeLimitException>(() => engine.Interp.CallNamed("spin", [], 1));
        Thread.Sleep(250);
        Assert.Equal(1, ((Mat)engine.Interp.CallNamed("quick", [], 1)[0]).Re[0]);
    }
}
