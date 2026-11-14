using CodeSharp;
using MatSharp.CodeSharp;
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

/// <summary>The CodeSharp contract checks, run against MatSharp.</summary>
public sealed class CodeSharpAdapterTests
{
    private static readonly MatSharpLanguage Language = new();

    private static double Num(object? value) => Assert.IsType<Mat>(value).Re[0];

    private static (ILanguageSession Session, StringWriter Output) Start(SessionOptions? options = null)
    {
        var output = new StringWriter();
        return (Language.CreateSession((options ?? new()) with { Output = output, Error = output }), output);
    }

    [Fact]
    public void Describes_itself_and_is_found_by_the_registry()
    {
        var registry = new LanguageRegistry().Register(Language);
        Assert.True(registry.TryGetByFile("analysis.m", out var found));
        Assert.Equal("matsharp", found.Id);
        Assert.False(found.Capabilities.HasFlag(LanguageCapabilities.Cancellation));
        Assert.False(found.Capabilities.HasFlag(LanguageCapabilities.Input));
    }

    [Fact]
    public async Task Output_goes_to_the_session_output()
    {
        var (session, output) = Start();
        await using var _ = session;
        Assert.True((await session.RunAsync(new SourceText("disp('hello')", "hello.m"))).Success);
        Assert.Contains("hello", output.ToString());
    }

    [Fact]
    public async Task State_survives_between_runs_but_not_between_sessions()
    {
        var (first, _) = Start(); var (second, _) = Start();
        await using var _1 = first; await using var _2 = second;
        Assert.True((await first.RunAsync("x = 20;")).Success);
        Assert.True((await first.RunAsync("x = x + 1;")).Success);
        var value = (await first.EvaluateAsync("x")).Value;
        Assert.Equal(21.0, Num(value));
        Assert.False((await second.EvaluateAsync("x")).Success);
        Assert.True(first.Variables.ContainsKey("x"));
        Assert.False(second.Variables.ContainsKey("x"));
    }

    [Fact]
    public async Task Variables_can_be_seeded_and_set()
    {
        var (session, _) = Start(new SessionOptions { Variables = new Dictionary<string, object?> { ["seed"] = 5 } });
        await using var _ = session;
        session.SetVariable("later", new[] { 1.0, 2.0, 3.0 });
        Assert.Equal(10.0, Num((await session.EvaluateAsync("seed * 2")).Value));
        Assert.Equal(6.0, Num((await session.EvaluateAsync("sum(later)")).Value));
        Assert.Throws<ArgumentException>(() => session.SetVariable("bad", new object()));
    }

    [Fact]
    public async Task Syntax_errors_come_back_as_diagnostics_with_a_line()
    {
        var (session, _) = Start();
        await using var _ = session;
        var source = new SourceText("a = 1;\nb = (2 +;\n", "broken.m");
        var checkd = Assert.Single(await session.CheckAsync(source));
        Assert.Equal("broken.m", checkd.Span!.FileName);
        Assert.Equal(2, checkd.Span.Start.Line);
        var run = await session.RunAsync(source);
        Assert.False(run.Success);
        Assert.Equal(2, run.Diagnostics[0].Span!.Start.Line);
    }

    [Fact]
    public async Task A_clean_source_checks_without_running()
    {
        var (session, output) = Start();
        await using var _ = session;
        Assert.Empty(await session.CheckAsync("disp('not run')"));
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public async Task Runtime_errors_are_results_and_the_session_stays_usable()
    {
        var (session, _) = Start();
        await using var _ = session;
        await session.RunAsync("a = 1;");
        var result = await session.RunAsync("b = missing_function(3);");
        Assert.False(result.Success);
        Assert.NotEmpty(result.Diagnostics[0].Message);
        Assert.Equal(1.0, Num((await session.EvaluateAsync("a")).Value));
    }

    [Fact]
    public async Task A_cancelled_token_throws_before_running()
    {
        var (session, output) = Start();
        await using var _ = session;
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await session.RunAsync("disp('x')", cts.Token));
        Assert.Equal("", output.ToString());
    }
}

