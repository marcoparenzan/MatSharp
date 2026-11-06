#:property TargetFramework=net11.0
#:property TieredCompilation=false
#:property ConcurrentGarbageCollection=false
#:project ../src/MatSharpLib/MatSharpLib.csproj
#:project ../src/MatSharpLib.NDSharp/MatSharpLib.NDSharp.csproj
#:project ../src/MatSharpLib.Kernels/MatSharpLib.Kernels.csproj
// Differential test: the same expressions run in MatSharp and in a real GNU Octave, results compared.
//
//   dotnet run --file ops/OctaveDiff.cs [-- --octave <path to octave-cli.exe>] [--show]
//
// The cases are in ops/octave-diff-cases.txt (our own, MIT). Every line is evaluated as  r = <line>;  and reduced to
//     class | size | mat2str(r, 15)
// by one script that both engines run. Numbers are compared with a relative tolerance of 1e-9; an error on both sides is a match.
// Octave is found through --octave, the OCTAVE_CLI environment variable, the PATH, or the default per-user install folder.
// Output: docs/octave-diff.md (summary and the list of differences) and BuildArtifacts\MatSharp\octave-diff\ (the scripts and raw outputs).
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MatSharpLib;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var work = @"D:\Dev\Science\MatSharp\ops";
var outDir = @"D:\Dev\BuildArtifacts\MatSharp\octave-diff";
Directory.CreateDirectory(outDir);
var cases = File.ReadAllLines(Path.Combine(work, "octave-diff-cases.txt")).Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
var groups = new List<string>(); var expressions = new List<string>(); string group = "";
foreach (var line in cases) { if (line.StartsWith('#')) { group = line.TrimStart('#', ' '); continue; } expressions.Add(line); groups.Add(group); }

// ---- the script both engines run
string Q(string s) => "'" + s.Replace("'", "''") + "'";
var script = new StringBuilder("cases = {\n");
foreach (var e in expressions) script.Append("  ").Append(Q(e)).Append(";\n");
script.Append("};\n");
script.Append(@"for k = 1:numel(cases)
  try
    eval(['r = ' cases{k} ';']);
    if ischar(r), m = ['""' r(:)' '""']; elseif ndims(r) > 2, m = mat2str(r(:)', 15); else, m = mat2str(r, 15); end
    s = [class(r) '|' mat2str(size(r)) '|' m];
  catch
    s = 'ERROR';
  end
  printf('%d\t%s\n', k, s);
end
");
var scriptPath = Path.Combine(outDir, "cases.m");
File.WriteAllText(scriptPath, script.ToString());

// ---- run Octave
string? octave = Arg("--octave") ?? Environment.GetEnvironmentVariable("OCTAVE_CLI");
if (octave is null)
{
    var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GNU Octave");
    if (Directory.Exists(local))
        octave = Directory.GetDirectories(local, "Octave-*").OrderDescending().Select(d => Path.Combine(d, "mingw64", "bin", "octave-cli.exe")).FirstOrDefault(File.Exists);
}
octave ??= "octave-cli";
Console.WriteLine($"Octave: {octave}");
var psi = new ProcessStartInfo(octave, $"--no-gui --norc --quiet \"{scriptPath}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
string octaveOut, octaveVersion;
try
{
    using (var v = Process.Start(new ProcessStartInfo(octave, "--version") { RedirectStandardOutput = true, UseShellExecute = false })!) { octaveVersion = v.StandardOutput.ReadLine() ?? "?"; v.WaitForExit(); }
    using var p = Process.Start(psi)!;
    var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
    if (!p.WaitForExit(TimeSpan.FromMinutes(5))) { p.Kill(true); throw new TimeoutException("Octave did not finish in 5 minutes"); }
    octaveOut = await stdout; File.WriteAllText(Path.Combine(outDir, "octave.stderr.txt"), await stderr);
}
catch (Exception ex) { Console.WriteLine($"Could not run Octave: {ex.Message}"); return 1; }
File.WriteAllText(Path.Combine(outDir, "octave.out.txt"), octaveOut);

// ---- run MatSharp (each case in a fresh engine, so one failure cannot affect the next)
var matOut = new string[expressions.Count];
for (int k = 0; k < expressions.Count; k++)
{
    string result = "ERROR"; bool done = false;
    var t = new Thread(() =>
    {
        try
        {
            var sw = new StringWriter();
            var e = new MatEngine(sw, sw);
            MatSharpLib.NDSharpBridge.NDSharpFunctions.Register(e);   // the bridge, as in the matsharp tool: general eig, roots, FFT
            MatSharpLib.Kernels.ReductionFunctions.Register(e);       // the optional kernels package, registered last (quantile, prctile)
            e.Run("try\n  eval(['r = ' " + Q(expressions[k]) + " ';']);\n  if ischar(r), m = ['\"' r(:)' '\"']; elseif ndims(r) > 2, m = mat2str(r(:)', 15); else, m = mat2str(r, 15); end\n  s = [class(r) '|' mat2str(size(r)) '|' m];\ncatch\n  s = 'ERROR';\nend\n");
            result = ((MatSharpLib.Runtime.Mat)e.GetVariable("s")!).AsString();
        }
        catch (Exception) { result = "ERROR"; }
        done = true;
    }, 64 * 1024 * 1024) { IsBackground = true };
    t.Start();
    if (!t.Join(TimeSpan.FromSeconds(10)) || !done) result = "TIMEOUT";
    matOut[k] = result;
}
File.WriteAllLines(Path.Combine(outDir, "matsharp.out.txt"), matOut.Select((s, k) => $"{k + 1}\t{s}"));

// ---- compare
var octaveByIndex = new Dictionary<int, string>();
foreach (var line in octaveOut.Split('\n'))
{
    var m = Regex.Match(line.TrimEnd('\r'), @"^(\d+)\t(.*)$");
    if (m.Success) octaveByIndex[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value;
}
static bool Same(string a, string b)
{
    if (a == b) return true;
    // Octave prints an empty matrix as [] where MATLAB (and MatSharp) print zeros(r,c); Octave's NA is a NaN
    a = Regex.Replace(a, @"zeros\(\d+,\d+\)", "[]").Replace("NA", "NaN"); b = Regex.Replace(b, @"zeros\(\d+,\d+\)", "[]").Replace("NA", "NaN");
    if (a == b) return true;
    var num = new Regex(@"-?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?|NaN|Inf", RegexOptions.IgnoreCase);
    if (num.Replace(a, "#") != num.Replace(b, "#")) return false;
    var x = num.Matches(a).Select(m => m.Value).ToArray(); var y = num.Matches(b).Select(m => m.Value).ToArray();
    if (x.Length != y.Length) return false;
    for (int i = 0; i < x.Length; i++)
    {
        if (x[i] == y[i]) continue;
        if (!double.TryParse(x[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var p) || !double.TryParse(y[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var q)) return false;
        if (Math.Abs(p - q) > 1e-9 * Math.Max(1, Math.Max(Math.Abs(p), Math.Abs(q)))) return false;
    }
    return true;
}
int match = 0; var diffs = new List<(int K, string Expr, string Group, string Mat, string Oct)>();
int bothError = 0, onlyMatError = 0, onlyOctError = 0;
for (int k = 0; k < expressions.Count; k++)
{
    var oct = octaveByIndex.TryGetValue(k + 1, out var o) ? o : "(no output)";
    if (Same(matOut[k], oct)) { match++; if (oct == "ERROR") bothError++; continue; }
    if (matOut[k] == "ERROR") onlyMatError++;
    if (oct == "ERROR") onlyOctError++;
    diffs.Add((k + 1, expressions[k], groups[k], matOut[k], oct));
}

var sb = new StringBuilder();
sb.Append("# MatSharp against a real GNU Octave (differential test)\n\n");
sb.Append("Generated by `ops/OctaveDiff.cs`; do not edit by hand. The cases are in `ops/octave-diff-cases.txt`: every line is evaluated as `r = <line>;` by MatSharp and by Octave, ");
sb.Append("and reduced to `class | size | mat2str(r, 15)`. Numbers are compared with a relative tolerance of 1e-9. Octave is not MATLAB: where the two disagree, the difference ");
sb.Append("is either a MatSharp defect or a place where MatSharp follows MATLAB and Octave does not; each line below needs a decision.\n\n");
sb.Append($"Octave: {octaveVersion}. Run on {DateTime.UtcNow:yyyy-MM-dd}.\n\n");
sb.Append($"| | Cases |\n|---|---:|\n| Total | {expressions.Count} |\n| Same result | {match} ({100.0 * match / Math.Max(1, expressions.Count):0.0}%) |\n| Different | {diffs.Count} |\n");
sb.Append($"| — of which MatSharp raises an error and Octave does not | {onlyMatError} |\n| — of which Octave raises an error and MatSharp does not | {onlyOctError} |\n| Error on both sides (counted as same) | {bothError} |\n\n");
sb.Append("## Differences\n\n| Group | Expression | MatSharp | Octave |\n|---|---|---|---|\n");
foreach (var d in diffs)
    sb.Append($"| {d.Group} | `{d.Expr.Replace("|", "\\|")}` | `{d.Mat.Replace("|", "\\|")}` | `{d.Oct.Replace("|", "\\|")}` |\n");
File.WriteAllText(Path.Combine(work, "..", "docs", "octave-diff.md"), sb.ToString());
LogRun("differential test vs " + octaveVersion, "dotnet run --file ops/OctaveDiff.cs", $"{expressions.Count} cases, {match} same, {diffs.Count} different ({onlyMatError} only MatSharp errors, {onlyOctError} only Octave errors)");
Console.WriteLine($"{expressions.Count} cases: {match} same, {diffs.Count} different ({onlyMatError} only MatSharp errors, {onlyOctError} only Octave errors). docs/octave-diff.md written.");
if (args.Contains("--show")) foreach (var d in diffs.Take(60)) Console.WriteLine($"{d.Expr}\n   mat: {d.Mat}\n   oct: {d.Oct}");
return 0;

string? Arg(string name)
{
    var a = Environment.GetCommandLineArgs();
    int i = Array.IndexOf(a, name);
    return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
}

static void LogRun(string what, string command, string result)
{
    // one line in the permanent record of test runs (see ScienceSharp/Log-TestRun.ps1)
    var log = @"D:\Dev\BuildArtifacts\logs\test-runs.log";
    Directory.CreateDirectory(Path.GetDirectoryName(log)!);
    if (!File.Exists(log)) File.WriteAllText(log, "when\trepo\twhat\tcommand\tresult\n");
    File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tMatSharp\t{what}\t{command}\t{result.Replace('\n', ' ')}\n");
}
