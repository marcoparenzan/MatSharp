using System.Diagnostics;
using MatSharpLib.Interpretation;
using MatSharpLib.Parsing;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Errors, workspace and session control, timing, evaluation, and environment queries.</summary>
public static class SystemFns
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    static bool LooksLikeId(string s)
    {
        if (s.Length == 0 || s.Contains(' ') || !s.Contains(':') || s.EndsWith(':')) return false;
        return char.IsLetter(s[0]) && s.All(c => char.IsLetterOrDigit(c) || c == ':' || c == '_' || c == '-' || c == '.');
    }

    /// <summary>Why <paramref name="obs"/> is not equal to <paramref name="exp"/> in the sense of Octave's assert, or null if it is.</summary>
    static string? AssertDiffers(MValue obs, MValue exp, double tol, bool strictClass)
    {
        if (obs is Mat x && exp is Mat y)
        {
            if (!Dm.Eq(x.Dims, y.Dims)) return "Dimensions don't match";
            if (x.IsChar != y.IsChar) return "Class " + x.ClassName + " != " + y.ClassName;
            if (strictClass)
            {
                if (x.Class != y.Class) return "Class " + x.ClassName + " != " + y.ClassName;
                if ((x.Im != null) != (y.Im != null)) return "Complex != real";
            }
            if (x.IsChar) { for (int i = 0; i < x.Re.Length; i++) if (x.Re[i] != y.Re[i]) return "Strings don't match"; return null; }
            for (int i = 0; i < x.Re.Length; i++)
            {
                double xr = x.Re[i], yr = y.Re[i], xi = x.Im?[i] ?? 0, yi = y.Im?[i] ?? 0;
                if (double.IsNaN(xr) || double.IsNaN(yr) || double.IsNaN(xi) || double.IsNaN(yi))
                {
                    if (double.IsNaN(xr) != double.IsNaN(yr) || double.IsNaN(xi) != double.IsNaN(yi)) return "'NaN' mismatch";
                    continue;
                }
                if (double.IsInfinity(xr) || double.IsInfinity(yr) || double.IsInfinity(xi) || double.IsInfinity(yi))
                {
                    if (xr != yr || xi != yi) return "'Inf' mismatch";
                    continue;
                }
                double err = Math.Sqrt((xr - yr) * (xr - yr) + (xi - yi) * (xi - yi));
                if (tol == 0) { if (xr != yr || xi != yi) return "Abs err " + err.ToString("G5", System.Globalization.CultureInfo.InvariantCulture) + " exceeds tol 0"; }
                else if (tol > 0) { if (err > tol) return "Abs err " + err.ToString("G5", System.Globalization.CultureInfo.InvariantCulture) + " exceeds tol " + tol.ToString("G5", System.Globalization.CultureInfo.InvariantCulture); }
                else
                {
                    double mag = Math.Sqrt(yr * yr + yi * yi);
                    if (err / (mag == 0 ? 1 : mag) > -tol) return "Rel err " + (err / (mag == 0 ? 1 : mag)).ToString("G5", System.Globalization.CultureInfo.InvariantCulture) + " exceeds tol " + (-tol).ToString("G5", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            return null;
        }
        if (obs is MCell c && exp is MCell d)
        {
            if (!Dm.Eq(c.Dims, d.Dims)) return "Dimensions don't match";
            for (int i = 0; i < c.Data.Length; i++) { var w = AssertDiffers(c.Data[i], d.Data[i], tol, strictClass); if (w != null) return w; }
            return null;
        }
        if (obs is MStruct s && exp is MStruct t)
        {
            if (!Dm.Eq(s.Dims, t.Dims) || s.Names.Count != t.Names.Count) return "Structure fields don't match";
            foreach (var n in s.Names)
            {
                if (!t.Has(n)) return "Structure fields don't match";
                for (int i = 0; i < s.Vals[n].Length; i++) { var w = AssertDiffers(s.Vals[n][i], t.Vals[n][i], tol, strictClass); if (w != null) return w; }
            }
            return null;
        }
        return CoreFns.Equal(obs, exp) ? null : "Class " + obs.ClassName + " != " + exp.ClassName;
    }

    static MatException MakeError(MValue[] a)
    {
        if (a.Length == 1 && a[0] is MStruct es)
            return new MatException(es.Has("identifier") ? S(es.Get("identifier")) : "", es.Has("message") ? S(es.Get("message")) : "");
        if (a.Length == 0) throw new MatException("MATLAB:minrhs", "Not enough input arguments.");
        string first = S(a[0], "error");
        if (a.Length > 1 && LooksLikeId(first))
            return new MatException(first, Printf.Format(S(a[1]), a.Skip(2).ToArray()));
        // a single argument is used literally (no format processing of '%' beyond escapes) when there is nothing to substitute
        string msg = a.Length == 1 ? Printf.Format(first, Array.Empty<MValue>()) : Printf.Format(first, a.Skip(1).ToArray());
        return new MatException("", msg);
    }

    public static void Register(Reg r)
    {
        r.V("error", (it, a) => throw MakeError(a));
        r.V("warning", (it, a) =>
        {
            if (a.Length == 0) return;
            string first = S(a[0], "warning");
            if (first is "on" or "off" or "error" or "query") return;
            string msg;
            if (a.Length > 1 && LooksLikeId(first)) msg = Printf.Format(S(a[1]), a.Skip(2).ToArray());
            else msg = Printf.Format(first, a.Skip(1).ToArray());
            it.Err.Write("Warning: " + msg + "\n");
        });
        r.V("assert", (it, a) =>
        {
            if (a.Length == 1)
            {
                if (!Truth(a[0])) throw new MatException("MATLAB:assertion:failed", "Assertion failed.");
                return;
            }
            if (a.Length >= 2 && IsStr(a[1]) && a[0] is Mat { Numel: > 0 } c0 && !(a[0] is Mat { IsChar: true }))
            {
                if (!Truth(a[0])) throw MakeError(a.Skip(1).ToArray());
                return;
            }
            // assert(observed, expected [, tol]) follows GNU Octave: NaN equals NaN, sizes must match, and without a tolerance the classes
            // (and complexness) must match too; a tolerance is absolute when positive and relative when negative.
            if (a.Length >= 2)
            {
                double tol = a.Length > 2 ? D(a[2]) : 0;
                string? why = AssertDiffers(a[0], a[1], tol, a.Length < 3);
                if (why != null) throw new MatException("MATLAB:assertion:failed", "ASSERT errors for:  assert (cond,expected,tol)\n\n  Location | Observed | Expected | Reason\n     ()          O(1x1)       E(1x1)      " + why);
            }
        });
        r.V("rethrow", (it, a) => throw MakeError(a));
        r.V("throw", (it, a) => throw MakeError(a));
        r.F("MException", a =>
        {
            var s = new MStruct { TypeName = "MException" };
            s.Set("identifier", Mat.Str(S(a[0])));
            s.Set("message", Mat.Str(a.Length > 1 ? Printf.Format(S(a[1]), a.Skip(2).ToArray()) : ""));
            s.Set("stack", new MStruct());
            return s;
        });
        r.FI("lasterr", (it, a) => Mat.Str(it.LastError ?? ""));
        r.F("getReport", a => Mat.Str("Error: " + S(((MStruct)a[0]).Get("message"))));
        r.V("print_usage", (it, a) => throw new MatException("Octave:invalid-fun-call", "Invalid call."));

        r.N("nargin", (it, a, n) => One(Num(it.CurrentScope.Nargin)));
        r.N("nargout", (it, a, n) => One(Num(it.CurrentScope.Nargout)));
        r.V("narginchk", (it, a) =>
        {
            int n = it.CurrentScope.Nargin;
            if (n < D(a[0])) throw new MatException("MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
            if (n > D(a[1])) throw new MatException("MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
        });
        r.V("nargoutchk", (it, a) => { });
        r.FI("isargout", (it, a) => Bool(I(a[0]) <= Math.Max(it.CurrentScope.Nargout, 1)));
        r.FI("exist", (it, a) =>
        {
            string n = S(a[0], "exist");
            string kind = a.Length > 1 ? S(a[1]) : "";
            bool isVar = it.TryGetVar(n, out _);
            if (kind == "var") return Num(isVar ? 1 : 0);
            if (isVar) return Num(1);
            if (kind == "builtin") return Num(it.Builtins.ContainsKey(n) ? 5 : 0);
            if ((kind == "file" || kind == "") && it.AllowHostAccess)
            {
                if (File.Exists(n)) return Num(2);
                if (Directory.Exists(n)) return Num(7);
            }
            if (it.Functions.ContainsKey(n)) return Num(103);
            if (it.Builtins.ContainsKey(n)) return Num(5);
            return Num(0);
        });
        r.FI("readmatrix", (it, a) =>
        {
            it.DemandHostAccess("readmatrix");
            if (a.Length != 1) throw new MatException("MatSharp:readmatrix", "Use M = readmatrix (filename).");
            return ReadMatrix(S(a[0], "readmatrix"));
        });
        r.FI("isvarname", (it, a) => Bool(IsStr(a[0]) && System.Text.RegularExpressions.Regex.IsMatch(S(a[0]), @"^[A-Za-z_]\w*$")));
        r.V("clear", (it, a) =>
        {
            if (a.Length == 0 || (a.Length == 1 && S(a[0]) is "all" or "-all" or "variables")) { it.CurrentScope.Vars.Clear(); it.CurrentScope.Linked?.Clear(); return; }
            foreach (var x in a)
            {
                string n = S(x);
                if (n.Contains('*')) { var pre = n.TrimEnd('*'); foreach (var k in it.CurrentScope.Vars.Keys.Where(k => k.StartsWith(pre)).ToList()) it.ClearVar(k); }
                else it.ClearVar(n);
            }
        });
        r.V("clearvars", (it, a) => it.Builtins["clear"](it, a, 0));
        r.V("clc", (it, a) => { });
        r.V("close", (it, a) => { });
        r.V("more", (it, a) => { });
        r.V("pkg", (it, a) => { });
        r.V("fflush", (it, a) => it.Out.Flush());
        r.F("stdout", _ => Num(1));
        r.F("stderr", _ => Num(2));
        r.V("format", (it, a) => it.LongFormat = a.Length > 0 && S(a[0]).Equals("long", StringComparison.OrdinalIgnoreCase));
        r.V("beep", (it, a) => { });
        r.V("pause", (it, a) => { if (a.Length > 0 && D(a[0]) > 0 && D(a[0]) < 0.25) Thread.Sleep((int)(D(a[0]) * 1000)); });
        r.V("drawnow", (it, a) => { });
        r.V("who", (it, a) => { foreach (var k in it.CurrentScope.Vars.Keys.OrderBy(k => k)) it.Out.Write(k + "\n"); });
        r.V("exit", (it, a) => { it.DemandHostAccess("exit"); throw new ExitException(a.Length > 0 ? I(a[0]) : 0); });
        r.V("quit", (it, a) => { it.DemandHostAccess("quit"); throw new ExitException(a.Length > 0 ? I(a[0]) : 0); });

        // ---- timing
        r.FI("tic", (it, a) => { it.LastTic = Clock.Elapsed.TotalSeconds; return Num(it.LastTic); });
        r.N("tic", (it, a, n) =>
        {
            it.LastTic = Clock.Elapsed.TotalSeconds;
            return n > 0 ? One(Mat.Of(MClass.UInt64, it.LastTic * 1e6)) : None;
        });
        r.N("toc", (it, a, n) =>
        {
            double t0 = a.Length > 0 ? ((Mat)a[0]).Re[0] / 1e6 : it.LastTic;
            double el = Clock.Elapsed.TotalSeconds - t0;
            if (n > 0) return One(Num(el));
            it.Out.Write($"Elapsed time is {el:0.######} seconds.\n");
            return None;
        });
        r.F("clock", _ =>
        {
            var d = DateTime.Now;
            return Mat.Row(new double[] { d.Year, d.Month, d.Day, d.Hour, d.Minute, d.Second + d.Millisecond / 1000.0 });
        });
        r.F("cputime", _ => Num(Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds));
        r.F("now", _ => Num(DateTime.Now.ToOADate() + 693960));
        r.F("time", _ => Num((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds));
        r.F("date", _ => Mat.Str(DateTime.Now.ToString("dd-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture)));

        // ---- evaluation and function values
        r.N("feval", (it, a, n) => it.Call(a[0], a.Skip(1).ToArray(), n));
        r.F("func2str", a => a[0] is MFunc f ? Mat.Str(f.Anon != null ? f.Text ?? "" : f.Name!) : throw new MatException("MATLAB:func2str:invalid", "func2str: FCN_HANDLE argument must be a valid function handle."));
        r.FI("str2func", (it, a) =>
        {
            string s = S(a[0]).Trim();
            if (s.StartsWith('@'))
            {
                var prog = Parser.Parse("__f__ = " + s + ";");
                it.Run(prog);
                var f = it.GetVar("__f__")!;
                it.ClearVar("__f__");
                return f;
            }
            return new MFunc(s);
        });
        r.N("eval", (it, a, n) =>
        {
            string code = S(a[0], "eval");
            try
            {
                var prog = Parser.Parse(code, "<eval>");
                it.Run(prog);
            }
            catch (MatException) when (a.Length > 1)
            {
                it.Run(Parser.Parse(S(a[1]), "<eval>"));
            }
            catch (Lexing.MatSyntaxError ex) when (a.Length > 1)
            {
                _ = ex;
                it.Run(Parser.Parse(S(a[1]), "<eval>"));
            }
            return None;
        });
        r.V("run", (it, a) => { it.DemandHostAccess("run"); RunScript(it, S(a[0])); });
        r.V("source", (it, a) => { it.DemandHostAccess("source"); RunScript(it, S(a[0])); });
        r.V("addpath", (it, a) => { it.DemandHostAccess("addpath"); foreach (var x in a) if (IsStr(x)) it.SearchPaths.Add(S(x)); });
        r.V("rmpath", (it, a) => { it.DemandHostAccess("rmpath"); foreach (var x in a) it.SearchPaths.Remove(S(x)); });
        r.F("genpath", a => a[0]);
        r.FI("pwd", (it, _) => { it.DemandHostAccess("pwd"); return Mat.Str(Directory.GetCurrentDirectory()); });
        r.V("cd", (it, a) => { it.DemandHostAccess("cd"); if (a.Length > 0) Directory.SetCurrentDirectory(S(a[0])); });
        r.FI("getenv", (it, a) => { it.DemandHostAccess("getenv"); return Mat.Str(Environment.GetEnvironmentVariable(S(a[0])) ?? ""); });
        r.F("ispc", _ => Bool(OperatingSystem.IsWindows()));
        r.F("isunix", _ => Bool(!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()));
        r.F("ismac", _ => Bool(OperatingSystem.IsMacOS()));
        r.F("isdeployed", _ => Bool(false));
        r.F("version", _ => Mat.Str("0.1.0 (MatSharp)"));
        r.F("computer", _ => Mat.Str("PCWIN64"));
        r.F("OCTAVE_VERSION", _ => Mat.Str("MatSharp 0.1.0"));
        r.F("validateattributes", _ => Mat.Empty());
        r.V("keyboard", (it, a) => { });
    }

    static void RunScript(Interp it, string path)
    {
        if (!File.Exists(path) && File.Exists(path + ".m")) path += ".m";
        if (!File.Exists(path)) throw new MatException("MATLAB:run:FileNotFound", $"run: file '{path}' not found.");
        it.RunFile(path);
    }

    // A delimited text file as numbers: leading lines without any number are a header; a field that is not a number is NaN.
    private static Mat ReadMatrix(string path)
    {
        if (!File.Exists(path)) throw new MatException("MatSharp:readmatrix", $"readmatrix: no file '{path}'.");
        var lines = File.ReadLines(path).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        char delimiter = lines.Count == 0 ? ',' : new[] { ',', ';', '\t' }.FirstOrDefault(lines[^1].Contains);
        var rows = new List<double[]>();
        foreach (var line in lines)
        {
            var fields = delimiter == '\0' ? line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : line.Split(delimiter);
            var row = fields.Select(f => double.TryParse(f.Trim().Trim('"'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
            if (rows.Count > 0 || row.Any(v => !double.IsNaN(v))) rows.Add(row);
        }
        if (rows.Count == 0) return Mat.Empty();
        int cols = rows.Max(r => r.Length);
        var data = new double[rows.Count * cols];
        for (int i = 0; i < rows.Count; i++)
            for (int j = 0; j < cols; j++) data[j * rows.Count + i] = j < rows[i].Length ? rows[i][j] : double.NaN;
        return Mat.Matrix(rows.Count, cols, data);
    }
}

/// <summary>Thrown by exit/quit to unwind the interpreter cleanly.</summary>
public sealed class ExitException : Exception
{
    public int Code { get; }
    public ExitException(int code) { Code = code; }
}
