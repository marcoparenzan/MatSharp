using MatSharpLib;
using MatSharpLib.Builtins;
using MatSharpLib.Lexing;
using MatSharpLib.NDSharpBridge;
using MatSharpLib.Plot;
using MatSharpLib.Runtime;

// matsharp run <file.m>            run a script
// matsharp -e "<code>"             run code given on the command line
// matsharp [repl]                  interactive session
// --figures <dir>                  save every figure left open (and every figure at exit) as <dir>/figure<N>.png
static class Host
{
    static string? figuresDir;

    public static int Main(string[] argv)
    {
        var args = new List<string>(argv);
        int fi = args.IndexOf("--figures");
        if (fi >= 0)
        {
            if (fi + 1 >= args.Count) { Console.Error.WriteLine("--figures needs a directory"); return 2; }
            figuresDir = args[fi + 1];
            args.RemoveRange(fi, 2);
        }
        try
        {
            if (args.Count == 0 || args[0] == "repl") return Repl();
            if (args[0] is "-h" or "--help" or "help") { Usage(); return 0; }
            if (args[0] is "-v" or "--version" or "version") { Console.WriteLine(Version()); return 0; }
            if (args[0] == "-e" && args.Count > 1) return Execute((e, _) => e.Run(string.Join(" ", args.Skip(1)), "<cmdline>"));
            if (args[0] == "run" && args.Count > 1) return Execute((e, _) => e.RunFile(args[1]));
            if (File.Exists(args[0])) return Execute((e, _) => e.RunFile(args[0]));
            Usage();
            return 2;
        }
        catch (ExitException ex) { return ex.Code; }
    }

    static string Version() =>
        (typeof(Host).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "unknown").Split('+')[0];

    static void Usage()
    {
        Console.WriteLine("MatSharp — MATLAB/Octave interpreter for .NET\n");
        Console.WriteLine("  matsharp run <file.m>     run a script");
        Console.WriteLine("  matsharp -e \"<code>\"      run code");
        Console.WriteLine("  matsharp [repl]           interactive session (type 'exit' to leave)");
        Console.WriteLine("  --figures <dir>           write open figures to <dir>/figure<N>.png, and schematics to schematic<N>.svg, when the program ends");
        Console.WriteLine("  matsharp --version        print the version");
    }

    static (MatEngine engine, PlotSession plots) NewEngine()
    {
        var engine = new MatEngine();
        NDSharpFunctions.Register(engine);
        var plots = PlotFunctions.Register(engine);
        return (engine, plots);
    }

    static void SaveFigures(PlotSession plots)
    {
        int open = plots.Figures.Count(f => f.Axes.Count > 0);
        if (open + plots.Schematics.Count == 0) return;
        if (figuresDir == null)
        {
            Console.Error.WriteLine($"({open + plots.Schematics.Count} figure(s) were created but not saved; use --figures <dir> or saveas)");
            return;
        }
        Directory.CreateDirectory(figuresDir);
        plots.Sink = (n, png) =>
        {
            var path = Path.Combine(figuresDir, $"figure{n}.png");
            File.WriteAllBytes(path, png);
            Console.Error.WriteLine($"wrote {path}");
        };
        plots.FlushFigures(close: false);
        for (int k = 0; k < plots.Schematics.Count; k++)
        {
            var path = Path.Combine(figuresDir, $"schematic{k + 1}.svg");
            File.WriteAllText(path, plots.Schematics[k]);
            Console.Error.WriteLine($"wrote {path}");
        }
    }

    static int Execute(Action<MatEngine, PlotSession> body)
    {
        var (engine, plots) = NewEngine();
        try { body(engine, plots); SaveFigures(plots); return 0; }
        catch (ExitException ex) { return ex.Code; }
        catch (MatException ex) { Report(ex); return 1; }
        catch (MatSyntaxError ex) { Console.Error.WriteLine(ex.Message); return 1; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { Console.Error.WriteLine($"Error: file not found: {(ex as FileNotFoundException)?.FileName ?? ex.Message}"); return 2; }
    }

    static void Report(MatException ex)
    {
        string where = ex.Data["line"] is int l && l > 0 ? $" (line {l})" : "";
        Console.Error.WriteLine($"Error{where}: {ex.Message}");
    }

    static int Repl()
    {
        var (engine, plots) = NewEngine();
        Console.WriteLine("MatSharp 0.1 — type 'exit' to quit");
        var pending = new System.Text.StringBuilder();
        while (true)
        {
            Console.Write(pending.Length == 0 ? ">> " : "   ");
            var line = Console.ReadLine();
            if (line == null) { SaveFigures(plots); return 0; }
            if (pending.Length == 0 && line.Trim() is "exit" or "quit") { SaveFigures(plots); return 0; }
            pending.AppendLine(line);
            var src = pending.ToString();
            try
            {
                engine.Run(src, "<repl>");
                pending.Clear();
            }
            catch (MatSyntaxError ex) when (Incomplete(ex)) { /* keep reading */ }
            catch (MatSyntaxError ex) { Console.Error.WriteLine(ex.Message); pending.Clear(); }
            catch (MatException ex) { Report(ex); pending.Clear(); }
            catch (ExitException ex) { SaveFigures(plots); return ex.Code; }
        }
    }

    static bool Incomplete(MatSyntaxError ex) =>
        ex.Message.Contains("without matching") || ex.Message.Contains("end of input") || ex.Message.Contains("missing '");
}
