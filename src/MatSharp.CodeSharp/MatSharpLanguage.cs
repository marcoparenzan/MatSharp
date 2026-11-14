using CodeSharp;
using MatSharpLib;
using MatSharpLib.Lexing;
using MatSharpLib.Parsing;
using MatSharpLib.Runtime;

namespace MatSharp.CodeSharp;

/// <summary>
/// MatSharp (MATLAB/Octave) as a CodeSharp language.
/// Not supported by the engine, so not claimed: cancellation (a running script cannot be interrupted) and input redirection.
/// Values of expressions and variables are <see cref="MValue"/>s, MatSharp's own value model.
/// </summary>
public sealed class MatSharpLanguage : ILanguage
{
    public string Id => "matsharp";
    public string DisplayName => "MatSharp";
    public string Version { get; } = typeof(MatEngine).Assembly.GetName().Version?.ToString() ?? "0";
    public IReadOnlyList<string> FileExtensions { get; } = [".m"];
    public LanguageCapabilities Capabilities => LanguageCapabilities.Check | LanguageCapabilities.Evaluate | LanguageCapabilities.Variables;
    public ILanguageSession CreateSession(SessionOptions? options = null) => new MatSharpLanguageSession(this, options ?? new());
}

internal sealed class MatSharpLanguageSession : ILanguageSession
{
    private readonly MatEngine engine;

    public MatSharpLanguageSession(MatSharpLanguage language, SessionOptions options)
    {
        Language = language;
        engine = new MatEngine(options.Output ?? Console.Out, options.Error ?? Console.Error);
        foreach (var (name, value) in options.Variables ?? new Dictionary<string, object?>()) SetVariable(name, value);
    }

    public ILanguage Language { get; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public IReadOnlyDictionary<string, object?> Variables =>
        engine.Interp.BaseScope.Vars.ToDictionary(pair => pair.Key, pair => (object?)pair.Value);

    public void SetVariable(string name, object? value)
    {
        switch (value)
        {
            case MValue m: engine.SetVariable(name, m); break;
            case string s: engine.SetVariable(name, s); break;
            case double[] row: engine.SetVariable(name, row); break;
            case double[,] matrix: engine.SetVariable(name, matrix); break;
            case int or long or float or double or decimal or short or byte: engine.SetVariable(name, Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)); break;
            default: throw new ArgumentException($"MatSharp cannot hold a {value?.GetType().Name ?? "null"}; use a number, string, double[], double[,] or MValue.", nameof(value));
        }
    }

    public ValueTask<IReadOnlyList<Diagnostic>> CheckAsync(SourceText source, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try { Parser.Parse(source.Text, source.FileName); return ValueTask.FromResult<IReadOnlyList<Diagnostic>>([]); }
        catch (Exception e) when (e is MatSyntaxError or MatException) { return ValueTask.FromResult<IReadOnlyList<Diagnostic>>([Map(e, source.FileName)]); }
    }

    public async ValueTask<ExecutionResult> RunAsync(SourceText source, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try { await Task.Run(() => engine.Run(source.Text, source.FileName), CancellationToken.None).ConfigureAwait(false); return ExecutionResult.Ok(); }
        catch (Exception e) { return ExecutionResult.Failed(Map(e, source.FileName)); }
    }

    public async ValueTask<ExecutionResult> EvaluateAsync(SourceText expression, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try { return ExecutionResult.Ok(await Task.Run(() => engine.Eval(expression.Text), CancellationToken.None).ConfigureAwait(false)); }
        catch (Exception e) { return ExecutionResult.Failed(Map(e, expression.FileName)); }
    }

    // MatSharp reports a line for syntax errors only, and never a column; runtime errors carry an identifier, no position.
    private static Diagnostic Map(Exception e, string file) => e switch
    {
        MatSyntaxError s => new Diagnostic("MAT-SYNTAX", s.Message, DiagnosticSeverity.Error, new SourceSpan(file, s.Line, 1)),
        MatException m => new Diagnostic(string.IsNullOrEmpty(m.Identifier) ? "MAT-ERROR" : m.Identifier, m.Message),
        _ => new Diagnostic("MAT-HOST", e.Message),
    };
}
