using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;

namespace MatSharpLib.Interpretation;

/// <summary>Registers every built-in function into an interpreter. Each Builtins/*.cs file contributes a static <c>Register</c>.</summary>
public static class BuiltinRegistry
{
    public static void RegisterAll(Interp it)
    {
        var r = new Reg(it);
        MatSharpLib.Builtins.GenericNumbers.Register(it);
        Builtins.CoreFns.Register(r);
        Builtins.MathFns.Register(r);
        Builtins.ReduceFns.Register(r);
        Builtins.LinAlgFns.Register(r);
        Builtins.StringFns.Register(r);
        Builtins.CellStructFns.Register(r);
        Builtins.SystemFns.Register(r);
        Builtins.OctaveFns.Register(r);
        Builtins.StatisticsFunctions.Register(it);
        Builtins.ComplexFns.Register(r);
        Builtins.ScienceFns.Register(r);
        MatSharpLib.Mathema.MathemaFunctions.Register(it);
    }
}

/// <summary>Registration helper plus argument-conversion utilities shared by all builtin files.</summary>
public sealed class Reg
{
    readonly Interp it;
    public Reg(Interp it) { this.it = it; }
    public Interp Interp => it;

    /// <summary>Function with any number of outputs.</summary>
    public void N(string name, BuiltinFn f) => it.Builtins[name] = f;
    public void N(string[] names, BuiltinFn f) { foreach (var n in names) it.Builtins[n] = f; }

    /// <summary>Function with exactly one output.</summary>
    public void F(string name, Func<MValue[], MValue> f) => it.Builtins[name] = (_, a, _) => new[] { f(a) };
    public void F(string[] names, Func<MValue[], MValue> f) { foreach (var n in names) F(n, f); }

    /// <summary>Function using the interpreter, one output.</summary>
    public void FI(string name, Func<Interp, MValue[], MValue> f) => it.Builtins[name] = (i, a, _) => new[] { f(i, a) };

    /// <summary>Function with no outputs (printing, side effects).</summary>
    public void V(string name, Action<Interp, MValue[]> f) => it.Builtins[name] = (i, a, _) => { f(i, a); return Array.Empty<MValue>(); };
}

public static class A
{
    public static MatException Err(string fn, string msg) => new($"MATLAB:{fn}", $"{fn}: {msg}");

    public static Mat M(MValue v, string fn = "")
        => v as Mat ?? throw new MatException("MATLAB:invalidType", $"{(fn == "" ? "" : fn + ": ")}argument must be numeric, char or logical, not {v.ClassName}.");

    public static double D(MValue v, string fn = "")
    {
        var m = M(v, fn);
        if (m.Re.Length < 1) throw new MatException("MATLAB:invalidType", $"{(fn == "" ? "" : fn + ": ")}expected a scalar value, got an empty array.");
        return m.Re[0];
    }

    public static int I(MValue v, string fn = "") => (int)D(v, fn);

    public static string S(MValue v, string fn = "")
    {
        if (v is Mat { IsChar: true } m) return m.AsString();
        throw new MatException("MATLAB:invalidType", $"{(fn == "" ? "" : fn + ": ")}argument must be a string, not {v.ClassName}.");
    }

    public static bool IsStr(MValue v) => v is Mat { IsChar: true } m && m.Dims.Length == 2 && m.Dims[0] <= 1;

    public static MValue[] One(MValue v) => new[] { v };
    public static MValue[] None => Array.Empty<MValue>();
    public static Mat Num(double d) => Mat.Scalar(d);
    public static Mat Bool(bool b) => Mat.Bool(b);
    public static Mat Str(string s) => Mat.Str(s);

    public static bool Truth(MValue v) => v is Mat m && m.IsTrue();

    /// <summary>Converts trailing "dims" arguments (zeros(3), zeros(2,3), zeros([2 3 4])) to a dims array.</summary>
    public static int[] DimsFrom(MValue[] args, int start, string fn)
    {
        var rest = args.Skip(start).ToArray();
        if (rest.Length == 0) return new[] { 1, 1 };
        if (rest.Length == 1)
        {
            var m = M(rest[0], fn);
            if (m.Numel == 1) { int n = Math.Max(0, (int)m.Re[0]); return new[] { n, n }; }
            return m.Re.Select(x => Math.Max(0, (int)x)).ToArray();
        }
        return rest.Select(x => Math.Max(0, (int)D(x, fn))).ToArray();
    }

    /// <summary>Splits a trailing class name ("int32", "like"…) off an argument list.</summary>
    public static (MValue[] args, MClass cls) SplitClass(MValue[] args)
    {
        MClass cls = MClass.Double;
        int n = args.Length;
        if (n > 0 && IsStr(args[^1]))
        {
            string s = S(args[^1]);
            cls = Mat.ParseClass(s);
            n--;
        }
        return (args[..n], cls);
    }

    public static IEnumerable<string> CellStrings(MValue v, string fn)
    {
        if (v is MCell c)
            foreach (var e in c.Data) yield return S(e, fn);
        else yield return S(v, fn);
    }
}
