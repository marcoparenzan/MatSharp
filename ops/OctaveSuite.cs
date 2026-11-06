#:property TargetFramework=net11.0
#:property TieredCompilation=false
#:property ConcurrentGarbageCollection=false
#:project ../src/MatSharpLib/MatSharpLib.csproj
#:project ../src/MatSharpLib.Kernels/MatSharpLib.Kernels.csproj
// Runs the tests that GNU Octave embeds in its own source (%!assert, %!test, %!error, ...) against MatSharp.
//
//   dotnet run --file ops/OctaveSuite.cs [-- [--function name] [--timeout seconds] [--keep-details] [--kernels]]
//   --kernels registers the optional MatSharpLib.Kernels package in every engine (quantile, prctile) and writes docs/octave-suite-kernels.md instead.
//
// The Octave tests are GPL-3 and MatSharp is MIT: this program never copies them into the repository. It downloads the Octave source
// tarball into D:\Dev\BuildArtifacts\MatSharp\octave (once), reads the test blocks in memory, runs them, and writes
//   - docs/octave-suite.md                                      counts per function only (committed)
//   - D:\Dev\BuildArtifacts\MatSharp\octave\results.csv         one row per test block with the status and a short engine message (not committed)
// A pass rate and a list of known failures are the expected result, not 100%: Octave is not MATLAB, many tests use classdef, graphics,
// file I/O or Octave-only behaviour, and the error-message patterns of Octave are not MatSharp's messages.
using System.Diagnostics;
using System.Globalization;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MatSharpLib;
using MatSharpLib.Runtime;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const string Version = "11.3.0";
var work = @"D:\Dev\BuildArtifacts\MatSharp\octave";
var tarball = Path.Combine(work, $"octave-{Version}.tar.gz");
var withKernels = args.Contains("--kernels");
var onlyFunction = Arg("--function");
var showStatus = Arg("--show");   // debugging aid: write the code of the tests with this status to BuildArtifacts (never to the repository)
var shown = new StringBuilder();
var timeoutSeconds = int.TryParse(Arg("--timeout"), out var t0) ? t0 : 5;
Directory.CreateDirectory(work);

if (!File.Exists(tarball))
{
    Console.WriteLine($"Downloading Octave {Version} source (about 38 MB) to {tarball} ...");
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("MatSharp-OctaveSuite/1.0 (+https://github.com/marcoparenzan/MatSharp)");
    await using var src = await http.GetStreamAsync($"https://ftpmirror.gnu.org/octave/octave-{Version}.tar.gz");
    await using var dst = File.Create(tarball + ".part");
    await src.CopyToAsync(dst);
    dst.Close();
    File.Move(tarball + ".part", tarball);
}

// ---------------------------------------------------------------- 1. read the test blocks, in memory
var skipDirs = new[] { "/private/", "/deprecated/", "/legacy/", "/gui/", "/java/", "/+", "/@" };
var byFunction = new SortedDictionary<string, List<Block>>(StringComparer.Ordinal);
await using (var fs = File.OpenRead(tarball))
await using (var gz = new GZipStream(fs, CompressionMode.Decompress))
{
    var tar = new TarReader(gz);
    TarEntry? entry;
    while ((entry = await tar.GetNextEntryAsync()) is not null)
    {
        var name = entry.Name.Replace('\\', '/');
        bool isScript = name.Contains("/scripts/") && name.EndsWith(".m");
        bool isCore = name.Contains("/libinterp/") && name.EndsWith(".cc");
        if (entry.EntryType != TarEntryType.RegularFile || entry.DataStream is null || !(isScript || isCore)) continue;
        if (skipDirs.Any(d => name.Contains(d, StringComparison.Ordinal))) continue;
        using var reader = new StreamReader(entry.DataStream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync();
        if (!text.Contains("\n%!", StringComparison.Ordinal)) continue;
        foreach (var (function, block) in ExtractBlocks(text, isScript ? Path.GetFileNameWithoutExtension(name) : null))
        {
            if (!byFunction.TryGetValue(function, out var list)) byFunction[function] = list = new();
            list.Add(block);
        }
    }
}
Console.WriteLine($"Octave {Version}: {byFunction.Count} functions with embedded tests, {byFunction.Values.Sum(l => l.Count(b => b.Kind is not ("shared" or "function")))} test blocks.");

// ---------------------------------------------------------------- 2. which of them does MatSharp implement?
bool Implemented(string function)
{
    try
    {
        var e = new MatEngine(TextWriter.Null, TextWriter.Null);
        if (withKernels) MatSharpLib.Kernels.ReductionFunctions.Register(e);
        e.Run($"__x__ = exist('{function}');");
        return ((Mat)e.GetVariable("__x__")!).Re[0] != 0;
    }
    catch { return false; }
}

var rows = new List<Row>();
var details = new StringBuilder("function,index,kind,status,message\n");
var clock = Stopwatch.StartNew();
int functionsRun = 0;
foreach (var (function, blocks) in byFunction)
{
    if (onlyFunction is not null && function != onlyFunction) continue;
    var tests = blocks.Where(b => b.Kind is not ("shared" or "function")).ToList();
    if (tests.Count == 0) continue;
    if (!Implemented(function)) { rows.Add(new Row(function, false, tests.Count, 0, 0, 0, 0, 0, 0)); continue; }
    functionsRun++;
    // In file order: every %!function adds to the prelude; a %!shared block replaces the shared part (its names start as [], then its lines
    // initialise them) for all the tests that follow it, as in Octave.
    var functionsPrelude = new StringBuilder("1;\n");
    string sharedPrelude = "";
    var preludeFor = new Dictionary<Block, string>();
    foreach (var b0 in blocks)
    {
        if (b0.Kind == "function") functionsPrelude.Append(b0.Code).Append('\n');
        else if (b0.Kind == "shared")
        {
            var names = Regex.Replace(b0.Header.Split('\n')[0], @"[#%].*$", "");
            var sp = new StringBuilder();
            foreach (var v in names.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)) sp.Append(v).Append(" = [];\n");
            sharedPrelude = sp.Append(b0.Code).Append('\n').ToString();
        }
        else preludeFor[b0] = functionsPrelude.ToString() + sharedPrelude;
    }
    int pass = 0, fail = 0, errored = 0, undefinedFn = 0, mismatch = 0, skipped = 0, index = 0;
    foreach (var b in tests)
    {
        index++;
        var prelude = preludeFor[b];
        var (status, message) = Run(prelude, b, timeoutSeconds, withKernels);
        switch (status)
        {
            case "pass": pass++; break;
            case "fail": fail++; break;
            case "undefined": undefinedFn++; break;
            case "message-differs": mismatch++; break;
            case "skipped": skipped++; break;
            default: errored++; break;
        }
        if (showStatus is not null && status == showStatus) shown.Append(index == 1 ? $"--- prelude of {function}\n{prelude}\n" : "").Append($"=== {function} #{index} [{b.Kind}] {message}\n{b.Header}\n{b.Code}\n");
        details.Append($"{function},{index},{b.Kind},{status},\"{message.Replace("\"", "'").Replace('\n', ' ').Replace('\r', ' ')}\"\n");
    }
    rows.Add(new Row(function, true, tests.Count, pass, fail, errored, undefinedFn, mismatch, skipped));
}
File.WriteAllText(Path.Combine(work, "results.csv"), details.ToString());
if (showStatus is not null) File.WriteAllText(Path.Combine(work, "shown.txt"), shown.ToString());

// ---------------------------------------------------------------- 3. the summary (counts only; no Octave test text)
var ran = rows.Where(r => r.Implemented).ToList();
var sb = new StringBuilder();
sb.Append($"# MatSharp against the tests embedded in GNU Octave {Version}\n\n");
sb.Append("Generated by `ops/OctaveSuite.cs`; do not edit by hand. The Octave tests are GPL-3 and are **not** stored here: the program downloads the source\n");
sb.Append("into `BuildArtifacts`, runs the blocks in memory and writes only these counts. Octave is not MATLAB, so a pass rate below 100% is expected;\n");
sb.Append("the aim of this table is to show what MatSharp agrees on and to give a list of known failures to work through.\n\n");
sb.Append($"Run on {DateTime.UtcNow:yyyy-MM-dd}, {clock.Elapsed.TotalSeconds:0} s, timeout {timeoutSeconds} s per test.\n\n");
int total = ran.Sum(r => r.Tests), passed = ran.Sum(r => r.Pass);
sb.Append("| | Functions | Test blocks |\n|---|---:|---:|\n");
sb.Append($"| Octave functions with embedded tests | {rows.Count} | {rows.Sum(r => r.Tests)} |\n");
sb.Append($"| Of which implemented by MatSharp (`exist` finds them) | {ran.Count} | {total} |\n");
sb.Append($"| Passed | | {passed} ({(total == 0 ? 0 : 100.0 * passed / total):0.0}%) |\n");
sb.Append($"| Wrong result (assertion failed) | | {ran.Sum(r => r.Fail)} |\n");
sb.Append($"| Unexpected error | | {ran.Sum(r => r.Error)} |\n");
sb.Append($"| Calls something MatSharp does not have | | {ran.Sum(r => r.Undefined)} |\n");
sb.Append($"| `%!error` blocks that raise an error with a different message | | {ran.Sum(r => r.MessageDiffers)} |\n");
sb.Append($"| Skipped (`testif`, `xtest`, `demo`, `warning`) | | {ran.Sum(r => r.Skipped)} |\n\n");
sb.Append("## Per function\n\n| Function | Tests | Pass | Wrong | Error | Missing feature | Other message | Skipped |\n|---|---:|---:|---:|---:|---:|---:|---:|\n");
foreach (var r in ran.OrderByDescending(r => r.Tests - r.Pass).ThenBy(r => r.Function))
    sb.Append($"| `{r.Function}` | {r.Tests} | {r.Pass} | {r.Fail} | {r.Error} | {r.Undefined} | {r.MessageDiffers} | {r.Skipped} |\n");
sb.Append("\n## Octave functions with tests that MatSharp does not implement\n\n");
sb.Append(string.Join(", ", rows.Where(r => !r.Implemented).Select(r => $"`{r.Function}`")) + "\n");
var summaryPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "docs", "octave-suite.md"));
summaryPath = onlyFunction is null ? Path.GetFullPath(withKernels ? @"D:\Dev\Science\MatSharp\docs\octave-suite-kernels.md" : @"D:\Dev\Science\MatSharp\docs\octave-suite.md") : Path.Combine(work, "octave-suite-partial.md");
Directory.CreateDirectory(Path.GetDirectoryName(summaryPath)!);
File.WriteAllText(summaryPath, sb.ToString());
LogRun();
Console.WriteLine($"{functionsRun} implemented functions, {total} test blocks run, {passed} passed. Summary: {summaryPath}; details: {Path.Combine(work, "results.csv")}");
return;

// ---------------------------------------------------------------- helpers
string? Arg(string name)
{
    var a = Environment.GetCommandLineArgs();
    int i = Array.IndexOf(a, name);
    return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
}

static IEnumerable<(string Function, Block Block)> ExtractBlocks(string text, string? scriptName)
{
    var lines = text.Replace("\r\n", "\n").Split('\n');
    string current = scriptName ?? "";
    var defun = new Regex(@"^\s*DEFUNX?\s*\(\s*""?(\w+)""?\s*,");
    for (int i = 0; i < lines.Length; i++)
    {
        if (scriptName is null) { var m = defun.Match(lines[i]); if (m.Success) current = m.Groups[1].Value; }
        var head = Regex.Match(lines[i], @"^%!([a-z]+)(.*)$");
        if (!head.Success) continue;
        string kind = head.Groups[1].Value, rest = head.Groups[2].Value;
        var body = new StringBuilder();
        int j = i + 1;
        while (j < lines.Length && (lines[j] == "%!" || lines[j].StartsWith("%! ") || lines[j].StartsWith("%!\t"))) { body.Append(lines[j].Length > 2 ? lines[j][2..] : "").Append('\n'); j++; }
        if (kind == "function")
        {
            // the function runs up to the line "%!endfunction"
            var fn = new StringBuilder("function" + rest + "\n" + body);
            while (j < lines.Length && !lines[j].StartsWith("%!endfunction")) { var l = lines[j]; if (l.StartsWith("%!")) fn.Append(l.Length > 2 ? l[2..] : "").Append('\n'); j++; }
            fn.Append("endfunction\n");
            if (current != "") yield return (current, new Block("function", "", fn.ToString()));
            i = j; continue;
        }
        if (current != "") yield return (current, new Block(kind, rest.Trim(), body.ToString()));
        i = j - 1;
    }
}

static (string Status, string Message) Run(string prelude, Block b, int timeoutSeconds, bool withKernels)
{
    if (b.Kind is "testif" or "xtest" or "demo" or "warning" or "endfunction") return ("skipped", b.Kind);
    string code;
    string? pattern = null;
    switch (b.Kind)
    {
        case "assert": code = "assert" + Regex.Replace(b.Header, @"^\s*<[^>]*>", "") + "\n" + b.Code; break;
        case "fail": code = "fail" + Regex.Replace(b.Header, @"^\s*<[^>]*>", "") + "\n" + b.Code; break;
        case "error":
        {
            var header = b.Header;
            var m = Regex.Match(header, @"^(?:id=\S+\s+)?<(.*?)>\s*(.*)$", RegexOptions.Singleline);
            if (m.Success) { pattern = m.Groups[1].Value; header = m.Groups[2].Value; }
            code = header + "\n" + b.Code; break;
        }
        case "test": code = Regex.Replace(b.Header, @"^\s*<[^>]*>", "") + "\n" + b.Code; break;
        default: return ("skipped", b.Kind);
    }
    Exception? thrown = null; bool done = false;
    var worker = new Thread(() =>
    {
        try { var e = new MatEngine(TextWriter.Null, TextWriter.Null); if (withKernels) MatSharpLib.Kernels.ReductionFunctions.Register(e); e.Run(prelude + code); }
        catch (Exception ex) { thrown = ex; }
        done = true;
    }, 64 * 1024 * 1024) { IsBackground = true };
    worker.Start();
    if (!worker.Join(TimeSpan.FromSeconds(timeoutSeconds))) return ("timeout", $"no result after {timeoutSeconds} s");
    if (!done) return ("timeout", "worker did not finish");
    string msg = thrown?.Message ?? "";
    if (b.Kind == "error")
    {
        if (thrown is null) return ("fail", "expected an error, none raised");
        if (Regex.IsMatch(msg, "undefined|not defined|unknown function|undeclared", RegexOptions.IgnoreCase)) return ("undefined", msg);
        if (pattern is null || pattern.Length == 0) return ("pass", "");
        try { return Regex.IsMatch(msg, pattern) ? ("pass", "") : ("message-differs", msg); }
        catch { return ("message-differs", msg); }
    }
    if (thrown is null) return ("pass", "");
    if (Regex.IsMatch(msg, "undefined|not defined|unknown function|undeclared", RegexOptions.IgnoreCase)) return ("undefined", msg);
    if (thrown is MatException me && me.Message.Contains("ssert", StringComparison.Ordinal)) return ("fail", msg);
    return ("error", msg);
}

void LogRun()
{
    // one line in the permanent record of test runs (see ScienceSharp/Log-TestRun.ps1)
    var log = @"D:\Dev\BuildArtifacts\logs\test-runs.log";
    Directory.CreateDirectory(Path.GetDirectoryName(log)!);
    if (!File.Exists(log)) File.WriteAllText(log, "when\trepo\twhat\tcommand\tresult\n");
    var command = "dotnet run --file ops/OctaveSuite.cs" + (onlyFunction is null ? "" : " --function " + onlyFunction);
    File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tMatSharp\tOctave embedded tests ({Version})\t{command}\t{functionsRun} functions, {total} blocks, {passed} passed\n");
}

record Block(string Kind, string Header, string Code);
record Row(string Function, bool Implemented, int Tests, int Pass, int Fail, int Error, int Undefined, int MessageDiffers, int Skipped);

