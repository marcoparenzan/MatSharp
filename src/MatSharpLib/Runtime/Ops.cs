using System.Numerics;

namespace MatSharpLib.Runtime;

/// <summary>Operators: implicit expansion (broadcasting), integer saturation, complex results, concatenation.</summary>
public static class Ops
{
    public static Action<string> Warn = _ => { };

    [ThreadStatic]
    internal static Action<string>? ScopedWarning;

    internal static void EmitWarning(string message) => (ScopedWarning ?? Warn)(message);

    static MatException Incompatible() => new("MATLAB:sizeDimensionsMustMatch", "Arrays have incompatible sizes for this operation.");

    static Mat Num(MValue v, string op)
    {
        if (v is Mat m) return m;
        throw new MatException("MATLAB:UndefinedFunction",
            $"Binary operator '{op}' is not supported for operands of type '{v.ClassName}'.");
    }

    // ---- result class ----
    public static MClass ResultClass(Mat a, Mat b, string op)
    {
        if (a.IsInteger && b.IsInteger)
        {
            if (a.Class != b.Class)
                throw new MatException("MATLAB:UndefinedFunction", $"Binary operation '{op}' is not supported for integer types of different classes ({a.ClassName} and {b.ClassName}).");
            return a.Class;
        }
        if (a.IsInteger) return a.Class;
        if (b.IsInteger) return b.Class;
        if (a.Class == MClass.Single || b.Class == MClass.Single) return MClass.Single;
        return MClass.Double;
    }

    // ---- broadcasting ----
    public static int[] BroadcastDims(int[] a, int[] b)
    {
        int k = Math.Max(a.Length, b.Length);
        var r = new int[k];
        for (int i = 0; i < k; i++)
        {
            int x = i < a.Length ? a[i] : 1, y = i < b.Length ? b[i] : 1;
            if (x == y) r[i] = x;
            else if (x == 1) r[i] = y;
            else if (y == 1) r[i] = x;
            else throw Incompatible();
        }
        return r;
    }

    // maps result linear index -> source linear index for a broadcast operand
    static int[] BroadcastMap(int[] src, int[] rd)
    {
        int n = Dm.Numel(rd);
        var map = new int[n];
        int k = rd.Length;
        var stride = new int[k];
        int s = 1;
        for (int d = 0; d < k; d++)
        {
            int sd = d < src.Length ? src[d] : 1;
            stride[d] = sd == 1 ? 0 : s;
            s *= sd;
        }
        var ctr = new int[k];
        int off = 0;
        for (int i = 0; i < n; i++)
        {
            map[i] = off;
            for (int d = 0; d < k; d++)
            {
                ctr[d]++; off += stride[d];
                if (ctr[d] < rd[d]) break;
                off -= stride[d] * ctr[d]; ctr[d] = 0;
            }
        }
        return map;
    }

    static double[] ZipRaw(double[] a, int[] ad, double[] b, int[] bd, Func<double, double, double> f, out int[] rd)
    {
        if (a.Length == 1 && b.Length == 1) { rd = Mat.D11; return new[] { f(a[0], b[0]) }; }
        if (b.Length == 1)
        {
            rd = ad; var r = new double[a.Length]; double y = b[0];
            for (int i = 0; i < r.Length; i++) r[i] = f(a[i], y);
            return r;
        }
        if (a.Length == 1)
        {
            rd = bd; var r = new double[b.Length]; double x = a[0];
            for (int i = 0; i < r.Length; i++) r[i] = f(x, b[i]);
            return r;
        }
        if (Dm.Eq(ad, bd))
        {
            rd = ad; var r = new double[a.Length];
            for (int i = 0; i < r.Length; i++) r[i] = f(a[i], b[i]);
            return r;
        }
        rd = BroadcastDims(ad, bd);
        var ma = BroadcastMap(ad, rd);
        var mb = BroadcastMap(bd, rd);
        var res = new double[ma.Length];
        for (int i = 0; i < res.Length; i++) res[i] = f(a[ma[i]], b[mb[i]]);
        return res;
    }

    public static Mat Zip(Mat a, Mat b, Func<double, double, double> f, MClass rc)
    {
        var re = ZipRaw(a.Re, a.Dims, b.Re, b.Dims, f, out var rd);
        if (rc != MClass.Double && rc != MClass.Char)
            for (int i = 0; i < re.Length; i++) re[i] = Mat.Sat(rc, re[i]);
        return new Mat(rc, rd, re);
    }

    static Mat ZipComplex(Mat a, Mat b, Func<Complex, Complex, Complex> f, MClass rc)
    {
        int[] rd;
        int n;
        int[]? ma = null, mb = null;
        if (a.Re.Length == 1 && b.Re.Length == 1) { rd = Mat.D11; n = 1; }
        else if (b.Re.Length == 1) { rd = a.Dims; n = a.Re.Length; }
        else if (a.Re.Length == 1) { rd = b.Dims; n = b.Re.Length; }
        else if (Dm.Eq(a.Dims, b.Dims)) { rd = a.Dims; n = a.Re.Length; }
        else { rd = BroadcastDims(a.Dims, b.Dims); ma = BroadcastMap(a.Dims, rd); mb = BroadcastMap(b.Dims, rd); n = ma.Length; }

        var re = new double[n];
        var im = new double[n];
        bool sa = a.Re.Length == 1, sb = b.Re.Length == 1;
        for (int i = 0; i < n; i++)
        {
            int ia = ma != null ? ma[i] : sa ? 0 : i;
            int ib = mb != null ? mb[i] : sb ? 0 : i;
            var x = new Complex(a.Re[ia], a.Im?[ia] ?? 0);
            var y = new Complex(b.Re[ib], b.Im?[ib] ?? 0);
            var z = f(x, y);
            re[i] = z.Real; im[i] = z.Imaginary;
        }
        return Normalize(new Mat(rc, rd, re, im));
    }

    /// <summary>Drops the imaginary part when it is identically zero (MATLAB narrows results automatically).</summary>
    public static Mat Normalize(Mat m)
    {
        if (m.Im == null) return m;
        foreach (var x in m.Im) if (x != 0) return m;
        m.Im = null;
        return m;
    }

    // ---- public entry points ----
    public static MValue Binary(string op, MValue av, MValue bv)
    {
        if(av is IGenericScalar left)return left.Binary(op,bv);
        if(bv is IGenericScalar right)return right.Binary(op,av,true);
        if (op is "==" or "~=")
        {
            if (av is MCell || bv is MCell || av is MStruct || bv is MStruct)
                throw new MatException("MATLAB:UndefinedFunction", $"Binary operator '{(op == "~=" ? "~=" : "==")}' is not supported for operands of type '{(av is Mat ? bv : av).ClassName}'.");
        }
        var a = Num(av, op);
        var b = Num(bv, op);

        switch (op)
        {
            case "+": return Arith(a, b, op);
            case "-": return Arith(a, b, op);
            case ".*": return Arith(a, b, op);
            case "./": return Arith(a, b, op);
            case ".\\": return Arith(b, a, "./");
            case ".^": return Power(a, b);
            case "*": return a.Re.Length == 1 || b.Re.Length == 1 ? Arith(a, b, ".*") : LinAlg.MatMul(a, b);
            case "/": return b.Re.Length == 1 ? Arith(a, b, "./") : LinAlg.RDivide(a, b);
            case "\\": return a.Re.Length == 1 ? Arith(b, a, "./") : LinAlg.LDivide(a, b);
            case "^": return a.Re.Length == 1 && b.Re.Length == 1 ? Power(a, b) : LinAlg.MatPower(a, b);
            case "==": case "~=": case "<": case "<=": case ">": case ">=": return Compare(a, b, op);
            case "&": return Logical(a, b, true);
            case "|": return Logical(a, b, false);
        }
        throw new MatException($"Unknown operator '{op}'.");
    }

    static Mat Arith(Mat a, Mat b, string op)
    {
        var rc = ResultClass(a, b, op);
        if (a.Im != null || b.Im != null)
        {
            Func<Complex, Complex, Complex> cf = op switch
            {
                "+" => (x, y) => x + y,
                "-" => (x, y) => x - y,
                ".*" => (x, y) => x * y,
                _ => (x, y) => x / y,
            };
            return ZipComplex(a, b, cf, rc);
        }
        // fast paths: real scalar double, the interpreter's hot case
        if (rc == MClass.Double && a.Re.Length == 1 && b.Re.Length == 1)
        {
            double x = a.Re[0], y = b.Re[0];
            return Mat.Scalar(op switch { "+" => x + y, "-" => x - y, ".*" => x * y, _ => x / y });
        }
        Func<double, double, double> f = op switch
        {
            "+" => static (x, y) => x + y,
            "-" => static (x, y) => x - y,
            ".*" => static (x, y) => x * y,
            _ => static (x, y) => x / y,
        };
        return Zip(a, b, f, rc);
    }

    static Mat Power(Mat a, Mat b)
    {
        var rc = ResultClass(a, b, ".^");
        bool needComplex = a.Im != null || b.Im != null;
        if (!needComplex)
        {
            // negative base with a non-integer exponent leaves the reals
            for (int i = 0; i < a.Re.Length && !needComplex; i++)
                if (a.Re[i] < 0)
                    for (int j = 0; j < b.Re.Length; j++)
                        if (b.Re[j] != Math.Floor(b.Re[j]) && !double.IsInfinity(b.Re[j])) { needComplex = true; break; }
        }
        if (needComplex) return ZipComplex(a, b, (x, y) => x == Complex.Zero && y == Complex.Zero ? Complex.One : Complex.Pow(x, y), rc);
        return Zip(a, b, Math.Pow, rc);
    }

    static Mat Compare(Mat a, Mat b, string op)
    {
        if ((a.Im != null || b.Im != null) && op is "==" or "~=")
        {
            var z = ZipComplex(a, b, (x, y) => x == y ? Complex.One : Complex.Zero, MClass.Logical);
            if (op == "~=") for (int i = 0; i < z.Re.Length; i++) z.Re[i] = 1 - z.Re[i];
            return new Mat(MClass.Logical, z.Dims, z.Re);
        }
        Func<double, double, double> f = op switch
        {
            "==" => static (x, y) => x == y ? 1 : 0,
            "~=" => static (x, y) => x != y ? 1 : 0,
            "<" => static (x, y) => x < y ? 1 : 0,
            "<=" => static (x, y) => x <= y ? 1 : 0,
            ">" => static (x, y) => x > y ? 1 : 0,
            _ => static (x, y) => x >= y ? 1 : 0,
        };
        var re = ZipRaw(a.Re, a.Dims, b.Re, b.Dims, f, out var rd);
        return new Mat(MClass.Logical, rd, re);
    }

    static Mat Logical(Mat a, Mat b, bool and)
    {
        Func<double, double, double> f = and
            ? static (x, y) => x != 0 && y != 0 ? 1 : 0
            : static (x, y) => x != 0 || y != 0 ? 1 : 0;
        var re = ZipRaw(a.Re, a.Dims, b.Re, b.Dims, f, out var rd);
        return new Mat(MClass.Logical, rd, re);
    }

    public static MValue Unary(string op, MValue v)
    {
        if(v is IGenericScalar scalar)return scalar.Unary(op);
        if (v is not Mat m) throw new MatException("MATLAB:UndefinedFunction", $"Unary operator '{op}' is not supported for operands of type '{v.ClassName}'.");
        switch (op)
        {
            case "+": return m.IsLogical || m.IsChar ? m.ConvertTo(MClass.Double) : m;
            case "-":
            {
                var rc = m.IsLogical || m.IsChar ? MClass.Double : m.Class;
                var re = new double[m.Re.Length];
                for (int i = 0; i < re.Length; i++) re[i] = Mat.Sat(rc, -m.Re[i]);
                double[]? im = null;
                if (m.Im != null) { im = new double[re.Length]; for (int i = 0; i < im.Length; i++) im[i] = -m.Im[i]; }
                return new Mat(rc, m.Dims, re, im);
            }
            case "~":
            {
                var re = new double[m.Re.Length];
                for (int i = 0; i < re.Length; i++) re[i] = m.Re[i] == 0 && (m.Im == null || m.Im[i] == 0) ? 1 : 0;
                return new Mat(MClass.Logical, m.Dims, re);
            }
        }
        throw new MatException($"Unknown unary operator '{op}'.");
    }

    public static MValue Transpose(MValue v, bool conj)
    {
        if(v is IGenericScalar typed)return typed.Transpose();
        if (v.Dims.Length > 2) throw new MatException("MATLAB:transpose:NDArray", "Transpose on ND array is not defined. Use PERMUTE instead.");
        int r = v.Dims[0], c = v.Dims[1];
        var offs = new int[r * c];
        // element (i,j) of result = element (j,i) of source
        for (int i = 0; i < c; i++)
            for (int j = 0; j < r; j++)
                offs[j * c + i] = i * r + j;
        var res = v.Gather(offs, new[] { c, r });
        if (conj && res is Mat m && m.Im != null)
            for (int i = 0; i < m.Im.Length; i++) m.Im[i] = -m.Im[i];
        return res;
    }

    // ---- concatenation ----
    static MValue Wrap(MValue v) => v is MCell ? v : new MCell(Mat.D11, new[] { v });

    public static MValue HorzCat(IList<MValue> items) => Cat(1, items);
    public static MValue VertCat(IList<MValue> items) => Cat(0, items);

    public static MValue Cat(int dim, IList<MValue> items)
    {
        if(items.FirstOrDefault(v=>v is IGenericScalar) is IGenericScalar typed)return typed.Cat(dim,items);
        if (items.Count == 0) return Mat.Empty();
        if (items.Count == 1) return items[0];

        bool anyCell = items.Any(x => x is MCell);
        bool anyStruct = items.Any(x => x is MStruct);
        if (items.Any(x => x is MFunc)) throw new MatException("MATLAB:UndefinedFunction", "Concatenation of function handles is not supported.");
        if (anyCell) items = items.Select(Wrap).ToList();
        else if (anyStruct)
        {
            if (items.Any(x => x is not MStruct && !(x is Mat { Numel: 0 })))
                throw new MatException("MATLAB:concatenation:mixed", "Concatenation operator is not supported for struct and non-struct operands.");
            items = items.Where(x => x is MStruct).ToList();
        }

        // result class for numeric content
        MClass rc = MClass.Double;
        if (!anyCell && !anyStruct)
        {
            var ms = items.Cast<Mat>().ToList();
            if (ms.Any(x => x.IsChar)) rc = MClass.Char;
            else if (ms.Any(x => x.IsInteger)) rc = ms.First(x => x.IsInteger).Class;
            else if (ms.Any(x => x.Class == MClass.Single)) rc = MClass.Single;
            else if (ms.All(x => x.IsLogical)) rc = MClass.Logical;
        }

        // [] (0x0) operands are ignored
        var live = items.Where(x => !(x.Dims.Length == 2 && x.Dims[0] == 0 && x.Dims[1] == 0)).ToList();
        if (live.Count == 0)
        {
            if (anyCell) return new MCell(new[] { 0, 0 }, Array.Empty<MValue>());
            if (anyStruct) return items[0];
            return new Mat(rc, new[] { 0, 0 }, Array.Empty<double>());
        }
        if (live.Count == 1 && !(live[0] is Mat lm && lm.Class != rc))
            return live[0];

        int k = Math.Max(dim + 1, live.Max(x => x.Dims.Length));
        int[] D(MValue x) { var d = new int[k]; for (int i = 0; i < k; i++) d[i] = i < x.Dims.Length ? x.Dims[i] : 1; return d; }
        var first = D(live[0]);
        var rd = (int[])first.Clone();
        rd[dim] = 0;
        foreach (var x in live)
        {
            var d = D(x);
            for (int i = 0; i < k; i++)
                if (i != dim && d[i] != first[i])
                    throw new MatException("MATLAB:catenate:dimensionMismatch",
                        dim == 0 ? "Dimensions of arrays being concatenated are not consistent." : "Dimensions of arrays being concatenated are not consistent.");
            rd[dim] += d[dim];
        }

        int total = Dm.Numel(rd);
        // destination offsets for each source element
        var rstride = new int[k];
        int s = 1;
        for (int i = 0; i < k; i++) { rstride[i] = s; s *= rd[i]; }
        var dst = new List<int[]>();
        int baseOff = 0;
        foreach (var x in live)
        {
            var d = D(x);
            int n = Dm.Numel(d);
            var map = new int[n];
            var ctr = new int[k];
            for (int i = 0; i < n; i++)
            {
                int o = baseOff * rstride[dim];
                for (int q = 0; q < k; q++) o += ctr[q] * rstride[q];
                map[i] = o;
                for (int q = 0; q < k; q++) { if (++ctr[q] < d[q]) break; ctr[q] = 0; }
            }
            dst.Add(map);
            baseOff += d[dim];
        }

        if (anyCell)
        {
            var data = new MValue[total];
            for (int j = 0; j < live.Count; j++)
            {
                var c = (MCell)live[j];
                for (int i = 0; i < c.Data.Length; i++) { data[dst[j][i]] = c.Data[i]; MValue.Bind(c.Data[i]); }
            }
            for (int i = 0; i < total; i++) data[i] ??= MCell.Blank;
            return new MCell(rd, data);
        }
        if (anyStruct)
        {
            var names = ((MStruct)live[0]).Names;
            foreach (var x in live.Cast<MStruct>())
                if (x.Names.Count != names.Count || x.Names.Any(n => !names.Contains(n)))
                    throw new MatException("MATLAB:catenate:structFieldBad", "Field names and order of structures being concatenated must match.");
            var r = new MStruct(rd);
            foreach (var n in names)
            {
                var arr = new MValue[total];
                for (int j = 0; j < live.Count; j++)
                {
                    var st = (MStruct)live[j];
                    for (int i = 0; i < st.Vals[n].Length; i++) { arr[dst[j][i]] = st.Vals[n][i]; st.Vals[n][i].Shared = true; }
                }
                r.Names.Add(n); r.Vals[n] = arr;
            }
            return r;
        }

        var re = new double[total];
        double[]? im = live.Any(x => ((Mat)x).Im != null) ? new double[total] : null;
        for (int j = 0; j < live.Count; j++)
        {
            var m = (Mat)live[j];
            var map = dst[j];
            bool conv = m.Class != rc && rc != MClass.Double && rc != MClass.Char && rc != MClass.Logical;
            for (int i = 0; i < m.Re.Length; i++)
            {
                re[map[i]] = conv ? Mat.Sat(rc, m.Re[i]) : m.Re[i];
                if (im != null && m.Im != null) im[map[i]] = m.Im[i];
            }
        }
        return new Mat(rc, rd, re, im) { DoubleQuoted = live.Any(x => x is Mat { DoubleQuoted: true }) };
    }

    // ---- ranges ----
    public static Mat MakeRange(double a, double step, double b)
    {
        if (step == 0 || double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(step) || (step > 0 && a > b) || (step < 0 && a < b))
            return new Mat(MClass.Double, new[] { 1, 0 }, Array.Empty<double>());
        int n = RangeCount(a, step, b);
        var r = new double[n];
        for (int i = 0; i < n; i++) r[i] = a + i * step;
        // never overshoot the limit through rounding
        if (n > 0 && ((step > 0 && r[n - 1] > b) || (step < 0 && r[n - 1] < b))) r[n - 1] = b;
        return new Mat(MClass.Double, new[] { 1, n }, r);
    }

    public static int RangeCount(double a, double step, double b)
    {
        if (step == 0 || (step > 0 && a > b) || (step < 0 && a < b)) return 0;
        double q = (b - a) / step;
        return (int)Math.Floor(q + 1e-10 * Math.Max(1, Math.Abs(q))) + 1;
    }
}

