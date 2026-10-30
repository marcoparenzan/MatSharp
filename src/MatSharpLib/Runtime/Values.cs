using System.Text;
using MatSharpLib.Parsing;

namespace MatSharpLib.Runtime;

/// <summary>A MATLAB runtime error (catchable with try/catch, carries an identifier like <c>MATLAB:undefinedVarOrClass</c>).</summary>
public sealed class MatException : Exception
{
    public string Identifier { get; }
    public MStruct? Stack { get; set; }
    public MatException(string message) : this("", message) { }
    public MatException(string id, string message) : base(message) { Identifier = id; }
}

public enum MClass { Double, Single, Int8, Int16, Int32, Int64, UInt8, UInt16, UInt32, UInt64, Logical, Char }

public static class Dm
{
    public static int Numel(int[] d) { int n = 1; foreach (var x in d) n *= x; return n; }

    /// <summary>At least 2 dimensions, no trailing singletons beyond the second.</summary>
    public static int[] Norm(int[] d)
    {
        int n = d.Length;
        while (n > 2 && d[n - 1] == 1) n--;
        if (n == d.Length && n >= 2) return d;
        var r = new int[Math.Max(n, 2)];
        for (int i = 0; i < r.Length; i++) r[i] = i < d.Length ? d[i] : 1;
        return r;
    }

    public static bool Eq(int[] a, int[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    public static string Str(int[] d) => string.Join("x", d);

    public static int[] Of(params int[] d) => Norm(d);

    /// <summary>Folds the trailing dimensions into k dimensions (k >= 1) for k-subscript indexing.</summary>
    public static int[] Fold(int[] d, int k)
    {
        var r = new int[k];
        for (int i = 0; i < k; i++) r[i] = i < d.Length ? d[i] : 1;
        if (d.Length > k) { int rest = 1; for (int i = k - 1; i < d.Length; i++) rest *= d[i]; r[k - 1] = rest; }
        return r;
    }
}

public abstract class MValue
{
    public int[] Dims { get; protected set; } = new[] { 0, 0 };
    /// <summary>Copy-on-write bookkeeping: <see cref="Bound"/> once stored in a variable/container; a second binding sets <see cref="Shared"/>.</summary>
    public bool Bound, Shared;

    public int Numel => Dm.Numel(Dims);
    public int Rows => Dims[0];
    public int Cols { get { int r = Dims[0]; return r == 0 ? Dm.Numel(Dims[1..]) : Numel / r; } }
    public bool IsEmpty => Numel == 0;
    public bool IsScalar => Numel == 1;
    public bool IsVector => Dims.Length == 2 && (Dims[0] == 1 || Dims[1] == 1) && Numel >= 1;
    public abstract string ClassName { get; }

    public static void Bind(MValue v) { if (v.Bound) v.Shared = true; else v.Bound = true; }

    public abstract MValue Gather(int[] offs, int[] dims);
    /// <summary>Returns a value with dims <paramref name="nd"/> (each >= the current), padding with the default element.</summary>
    public abstract MValue Resize(int[] nd);
    /// <summary>Stores rhs (scalar broadcast, or same element count) into the given offsets. Mutates; caller guarantees exclusive ownership.</summary>
    public abstract void SetFrom(int[] offs, MValue rhs);
    public abstract MValue Clone();
    public abstract MValue Reshape(int[] nd);

    /// <summary>Copies the values at kept offsets for deletion.</summary>
    public MValue Delete(int[] keepOffs, int[] nd) => Gather(keepOffs, nd);
}

/// <summary>The magic colon ':' used as an index operand.</summary>
public sealed class MColon : MValue
{
    public static readonly MColon I = new();
    MColon() { Dims = new[] { 1, 1 }; }
    public override string ClassName => "colon";
    public override MValue Gather(int[] o, int[] d) => throw new InvalidOperationException();
    public override MValue Resize(int[] nd) => throw new InvalidOperationException();
    public override void SetFrom(int[] o, MValue r) => throw new InvalidOperationException();
    public override MValue Clone() => this;
    public override MValue Reshape(int[] nd) => throw new InvalidOperationException();
}

public sealed class Mat : MValue
{
    public MClass Class;
    public double[] Re;
    public double[]? Im;
    /// <summary>Set for double-quoted string literals (Octave-style); only affects printing/concatenation hints.</summary>
    public bool DoubleQuoted;
    /// <summary>Set by sparse(), speye(), sprand()...: the values are stored densely; the flag only drives issparse() and full().</summary>
    public bool Sparse;

    public Mat(MClass cls, int[] dims, double[] re, double[]? im = null)
    {
        Class = cls; Dims = Dm.Norm(dims); Re = re; Im = im;
    }

    public Mat(int[] dims, double[] re) : this(MClass.Double, dims, re) { }

    public static readonly int[] D11 = { 1, 1 };

    public static Mat Scalar(double v) => new(MClass.Double, D11, new[] { v });
    public static Mat Cplx(double re, double im) => new(MClass.Double, D11, new[] { re }, new[] { im });
    public static Mat Bool(bool b) => new(MClass.Logical, D11, new[] { b ? 1.0 : 0.0 });
    public static Mat Of(MClass c, double v) => new(c, D11, new[] { Sat(c, v) });
    public static Mat Zeros(params int[] dims) => new(MClass.Double, dims, new double[Dm.Numel(dims)]);
    public static Mat Zeros(MClass c, int[] dims) => new(c, dims, new double[Dm.Numel(dims)]);
    public static Mat Empty() => new(MClass.Double, new[] { 0, 0 }, Array.Empty<double>());
    public static Mat Row(double[] v) => new(MClass.Double, new[] { 1, v.Length }, v);
    public static Mat Col(double[] v) => new(MClass.Double, new[] { v.Length, 1 }, v);
    public static Mat Matrix(int rows, int cols, double[] colMajor) => new(MClass.Double, new[] { rows, cols }, colMajor);

    public static Mat Str(string s, bool dq = false)
    {
        var d = new double[s.Length];
        for (int i = 0; i < s.Length; i++) d[i] = s[i];
        return new Mat(MClass.Char, new[] { s.Length == 0 ? 0 : 1, s.Length }, d) { DoubleQuoted = dq };
    }

    /// <summary>Char matrix from several rows, right-padded with blanks.</summary>
    public static Mat CharRows(IReadOnlyList<string> rows)
    {
        int w = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
        var d = new double[rows.Count * w];
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < w; c++) d[c * rows.Count + r] = c < rows[r].Length ? rows[r][c] : ' ';
        return new Mat(MClass.Char, new[] { rows.Count, w }, d);
    }

    public bool IsReal => Im == null;
    public bool IsChar => Class == MClass.Char;
    public bool IsLogical => Class == MClass.Logical;
    public bool IsInteger => Class is >= MClass.Int8 and <= MClass.UInt64;
    public bool IsFloat => Class is MClass.Double or MClass.Single;
    public bool IsNumeric => Class != MClass.Char && Class != MClass.Logical;
    public bool IsString => Class == MClass.Char && Dims.Length == 2 && Dims[0] <= 1;
    public double S => Re[0];

    public override string ClassName => Class switch
    {
        MClass.Double => "double", MClass.Single => "single", MClass.Int8 => "int8", MClass.Int16 => "int16",
        MClass.Int32 => "int32", MClass.Int64 => "int64", MClass.UInt8 => "uint8", MClass.UInt16 => "uint16",
        MClass.UInt32 => "uint32", MClass.UInt64 => "uint64", MClass.Logical => "logical", _ => "char",
    };

    public static MClass ParseClass(string n) => n switch
    {
        "double" => MClass.Double, "single" => MClass.Single, "int8" => MClass.Int8, "int16" => MClass.Int16,
        "int32" => MClass.Int32, "int64" => MClass.Int64, "uint8" => MClass.UInt8, "uint16" => MClass.UInt16,
        "uint32" => MClass.UInt32, "uint64" => MClass.UInt64, "logical" => MClass.Logical, "char" => MClass.Char,
        _ => throw new MatException("MATLAB:UndefinedFunction", $"Unknown class '{n}'."),
    };

    public string AsString()
    {
        var sb = new StringBuilder(Re.Length);
        // row-major reading for multi-row char arrays would be ambiguous; column-major order is the storage order
        foreach (var c in Re) sb.Append((char)(int)c);
        return sb.ToString();
    }

    /// <summary>Rows of a char matrix as strings.</summary>
    public List<string> CharRowsList()
    {
        int r = Rows, c = Cols;
        var res = new List<string>(r);
        for (int i = 0; i < r; i++)
        {
            var sb = new StringBuilder(c);
            for (int j = 0; j < c; j++) sb.Append((char)(int)Re[j * r + i]);
            res.Add(sb.ToString());
        }
        return res;
    }

    public static (double lo, double hi) Range(MClass c) => c switch
    {
        MClass.Int8 => (sbyte.MinValue, sbyte.MaxValue), MClass.Int16 => (short.MinValue, short.MaxValue),
        MClass.Int32 => (int.MinValue, int.MaxValue), MClass.Int64 => (long.MinValue, long.MaxValue),
        MClass.UInt8 => (0, byte.MaxValue), MClass.UInt16 => (0, ushort.MaxValue),
        MClass.UInt32 => (0, uint.MaxValue), MClass.UInt64 => (0, ulong.MaxValue),
        _ => (double.NegativeInfinity, double.PositiveInfinity),
    };

    /// <summary>Converts a double to the representable value of class c (saturating integers, rounding half away from zero).</summary>
    public static double Sat(MClass c, double v)
    {
        switch (c)
        {
            case MClass.Double: case MClass.Char: return v;
            case MClass.Single: return (double)(float)v;
            case MClass.Logical: return v != 0 ? 1 : 0;
            default:
                if (double.IsNaN(v)) return 0;
                var (lo, hi) = Range(c);
                return Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), lo, hi);
        }
    }

    public Mat ConvertTo(MClass c)
    {
        if (c == Class) return this;
        var re = new double[Re.Length];
        for (int i = 0; i < re.Length; i++) re[i] = Sat(c, Re[i]);
        double[]? im = null;
        if (Im != null && (c is MClass.Double or MClass.Single))
        {
            im = new double[Im.Length];
            for (int i = 0; i < im.Length; i++) im[i] = Sat(c, Im[i]);
        }
        return new Mat(c, Dims, re, im);
    }

    public bool IsTrue()
    {
        if (Re.Length == 0) return false;
        for (int i = 0; i < Re.Length; i++)
            if (Re[i] == 0 && (Im == null || Im[i] == 0)) return false;
        return true;
    }

    // ---- container protocol ----
    public override MValue Gather(int[] offs, int[] dims)
    {
        var re = new double[offs.Length];
        for (int i = 0; i < offs.Length; i++) re[i] = Re[offs[i]];
        double[]? im = null;
        if (Im != null)
        {
            im = new double[offs.Length];
            for (int i = 0; i < offs.Length; i++) im[i] = Im[offs[i]];
            if (im.All(x => x == 0)) im = null;
        }
        return new Mat(Class, dims, re, im) { DoubleQuoted = DoubleQuoted };
    }

    public override MValue Resize(int[] nd)
    {
        nd = Dm.Norm(nd);
        int total = Dm.Numel(nd);
        var re = new double[total];
        double[]? im = Im != null ? new double[total] : null;
        if (Re.Length > 0)
        {
            var map = GrowMap(Dims, nd);
            for (int i = 0; i < Re.Length; i++) { re[map[i]] = Re[i]; if (im != null) im[map[i]] = Im![i]; }
        }
        if (Class == MClass.Char) { /* padding is \0 as in MATLAB */ }
        return new Mat(Class, nd, re, im) { DoubleQuoted = DoubleQuoted };
    }

    /// <summary>For each linear offset in the old shape, its offset in the (not smaller) new shape.</summary>
    public static int[] GrowMap(int[] od, int[] nd)
    {
        int n = Dm.Numel(od);
        var map = new int[n];
        int k = Math.Max(od.Length, nd.Length);
        var sub = new int[k];
        var ns = new int[k];
        int s = 1;
        for (int d = 0; d < k; d++) { ns[d] = s; s *= d < nd.Length ? nd[d] : 1; }
        int off = 0;
        for (int i = 0; i < n; i++)
        {
            map[i] = off;
            for (int d = 0; d < k; d++)
            {
                sub[d]++; off += ns[d];
                if (sub[d] < (d < od.Length ? od[d] : 1)) break;
                off -= ns[d] * sub[d]; sub[d] = 0;
            }
        }
        return map;
    }

    public override void SetFrom(int[] offs, MValue rhsv)
    {
        var rhs = (Mat)rhsv;
        bool scalar = rhs.Re.Length == 1;
        if (!scalar && rhs.Re.Length != offs.Length)
            throw new MatException("MATLAB:nonConformant", "Unable to perform assignment because the left and right sides have a different number of elements.");
        if (rhs.Im != null && Im == null) Im = new double[Re.Length];
        for (int i = 0; i < offs.Length; i++)
        {
            int j = scalar ? 0 : i;
            Re[offs[i]] = Class == rhs.Class ? rhs.Re[j] : Sat(Class, rhs.Re[j]);
            if (Im != null) Im[offs[i]] = rhs.Im != null ? rhs.Im[j] : 0;
        }
    }

    public override MValue Clone() => new Mat(Class, Dims, (double[])Re.Clone(), (double[]?)Im?.Clone()) { DoubleQuoted = DoubleQuoted, Sparse = Sparse };
    public override MValue Reshape(int[] nd) => new Mat(Class, nd, Re, Im) { DoubleQuoted = DoubleQuoted };

    public Mat Copy() => (Mat)Clone();
}

public sealed class MCell : MValue
{
    public MValue[] Data;
    static readonly Mat EmptyElem = new(MClass.Double, new[] { 0, 0 }, Array.Empty<double>()) { Bound = true, Shared = true };
    public static Mat Blank => EmptyElem;

    public MCell(int[] dims, MValue[] data) { Dims = Dm.Norm(dims); Data = data; }

    public static MCell Create(int[] dims)
    {
        var d = new MValue[Dm.Numel(dims)];
        Array.Fill(d, EmptyElem);
        return new MCell(dims, d);
    }

    public static MCell Row(IEnumerable<MValue> items) { var a = items.ToArray(); return new MCell(new[] { 1, a.Length }, a); }
    public static MCell Col(IEnumerable<MValue> items) { var a = items.ToArray(); return new MCell(new[] { a.Length, 1 }, a); }

    public override string ClassName => "cell";

    public override MValue Gather(int[] offs, int[] dims)
    {
        var d = new MValue[offs.Length];
        for (int i = 0; i < offs.Length; i++) { d[i] = Data[offs[i]]; d[i].Shared = true; }
        return new MCell(dims, d);
    }

    public override MValue Resize(int[] nd)
    {
        nd = Dm.Norm(nd);
        var d = new MValue[Dm.Numel(nd)];
        Array.Fill(d, EmptyElem);
        if (Data.Length > 0)
        {
            var map = Mat.GrowMap(Dims, nd);
            for (int i = 0; i < Data.Length; i++) { d[map[i]] = Data[i]; Data[i].Shared = true; }
        }
        return new MCell(nd, d);
    }

    public override void SetFrom(int[] offs, MValue rhsv)
    {
        var rhs = (MCell)rhsv;
        bool scalar = rhs.Data.Length == 1;
        if (!scalar && rhs.Data.Length != offs.Length)
            throw new MatException("MATLAB:nonConformant", "Unable to perform assignment because the left and right sides have a different number of elements.");
        for (int i = 0; i < offs.Length; i++)
        {
            var v = rhs.Data[scalar ? 0 : i];
            if (!ReferenceEquals(Data[offs[i]], v)) Bind(v);
            Data[offs[i]] = v;
        }
    }

    public override MValue Clone()
    {
        foreach (var x in Data) x.Shared = true;
        return new MCell(Dims, (MValue[])Data.Clone());
    }

    public override MValue Reshape(int[] nd) { foreach (var x in Data) x.Shared = true; return new MCell(nd, (MValue[])Data.Clone()); }
}

public sealed class MStruct : MValue
{
    public List<string> Names { get; } = new();
    public Dictionary<string, MValue[]> Vals { get; } = new();

    public MStruct() { Dims = new[] { 1, 1 }; }
    public MStruct(int[] dims) { Dims = Dm.Norm(dims); }

    /// <summary>Set for struct-backed objects such as MException; reported by class().</summary>
    public string? TypeName { get; set; }
    public override string ClassName => TypeName ?? "struct";

    public bool Has(string f) => Vals.ContainsKey(f);

    public void AddField(string f)
    {
        if (Vals.ContainsKey(f)) return;
        Names.Add(f);
        var a = new MValue[Numel];
        Array.Fill(a, MCell.Blank);
        Vals[f] = a;
    }

    public MValue Get(string f, int idx = 0) => Vals[f][idx];

    public void Set(string f, MValue v, int idx = 0)
    {
        AddField(f);
        if (!ReferenceEquals(Vals[f][idx], v)) Bind(v);
        Vals[f][idx] = v;
    }

    public void Remove(string f)
    {
        Names.Remove(f); Vals.Remove(f);
    }

    public static MStruct Scalar(params (string, MValue)[] fields)
    {
        var s = new MStruct();
        foreach (var (n, v) in fields) s.Set(n, v);
        return s;
    }

    public override MValue Gather(int[] offs, int[] dims)
    {
        var r = new MStruct(dims);
        foreach (var n in Names)
        {
            r.Names.Add(n);
            var a = new MValue[offs.Length];
            for (int i = 0; i < offs.Length; i++) { a[i] = Vals[n][offs[i]]; a[i].Shared = true; }
            r.Vals[n] = a;
        }
        return r;
    }

    public override MValue Resize(int[] nd)
    {
        nd = Dm.Norm(nd);
        var r = new MStruct(nd);
        int total = Dm.Numel(nd);
        var map = Numel > 0 ? Mat.GrowMap(Dims, nd) : Array.Empty<int>();
        foreach (var n in Names)
        {
            r.Names.Add(n);
            var a = new MValue[total];
            Array.Fill(a, MCell.Blank);
            for (int i = 0; i < Vals[n].Length; i++) { a[map[i]] = Vals[n][i]; Vals[n][i].Shared = true; }
            r.Vals[n] = a;
        }
        return r;
    }

    public override void SetFrom(int[] offs, MValue rhsv)
    {
        var rhs = (MStruct)rhsv;
        bool scalar = rhs.Numel == 1;
        if (!scalar && rhs.Numel != offs.Length)
            throw new MatException("MATLAB:nonConformant", "Unable to perform assignment because the left and right sides have a different number of elements.");
        foreach (var n in rhs.Names) AddField(n);
        foreach (var n in Names)
            for (int i = 0; i < offs.Length; i++)
            {
                MValue v = rhs.Vals.TryGetValue(n, out var arr) ? arr[scalar ? 0 : i] : MCell.Blank;
                if (!ReferenceEquals(Vals[n][offs[i]], v)) Bind(v);
                Vals[n][offs[i]] = v;
            }
    }

    public override MValue Clone()
    {
        var r = new MStruct(Dims);
        foreach (var n in Names)
        {
            r.Names.Add(n);
            foreach (var x in Vals[n]) x.Shared = true;
            r.Vals[n] = (MValue[])Vals[n].Clone();
        }
        return r;
    }

    public override MValue Reshape(int[] nd)
    {
        var r = (MStruct)Clone();
        r.Dims = Dm.Norm(nd);
        return r;
    }
}

public sealed class MFunc : MValue
{
    /// <summary>Named function (user or builtin), or null for an anonymous function.</summary>
    public string? Name { get; }
    public AnonFunc? Anon { get; }
    public Dictionary<string, MValue>? Captured { get; }
    /// <summary>Source text for func2str/display of anonymous functions.</summary>
    public string? Text { get; set; }

    public MFunc(string name) { Name = name; Dims = new[] { 1, 1 }; }
    public MFunc(AnonFunc anon, Dictionary<string, MValue> captured) { Anon = anon; Captured = captured; Dims = new[] { 1, 1 }; }

    public override string ClassName => "function_handle";
    public override MValue Gather(int[] o, int[] d) => o.Length == 1 ? this : throw new MatException("Indexing a function handle with more than one element is not supported.");
    public override MValue Resize(int[] nd) => throw new MatException("Cannot resize a function handle.");
    public override void SetFrom(int[] o, MValue r) => throw new MatException("Cannot assign into a function handle.");
    public override MValue Clone() => this;
    public override MValue Reshape(int[] nd) => this;
}

