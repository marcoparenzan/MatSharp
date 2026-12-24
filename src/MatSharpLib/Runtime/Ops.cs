using System.Numerics;
using MathemaSharp.Arrays;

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

    // MATLAB aligns dimensions from the first one and stores by columns; with the shapes reversed that is NumPy's rule over rows,
    // so the shared elementwise engine does the broadcasting.
    static NDArray<T> Reversed<T>(T[] data, int[] dims)
    {
        var shape = (int[])dims.Clone();
        Array.Reverse(shape);
        return NDArray<T>.Wrap(data, shape);
    }

    static int[] ResultDims<T>(T[] a, int[] ad, T[] b, int[] bd) =>
        b.Length == 1 && a.Length != 1 ? ad : a.Length == 1 && b.Length != 1 ? bd : Dm.Eq(ad, bd) ? ad : BroadcastDims(ad, bd);

    static double[] ZipRaw<TOperator>(double[] a, int[] ad, double[] b, int[] bd, out int[] rd) where TOperator : IBinaryOperator<double, double, double>
    {
        if (a.Length == 1 && b.Length == 1) { rd = Mat.D11; return new[] { TOperator.Invoke(a[0], b[0]) }; }
        rd = ResultDims(a, ad, b, bd);
        return Elementwise.Apply<double, double, double, TOperator>(Reversed(a, ad), Reversed(b, bd)).Buffer;
    }

    static Mat Saturated(double[] re, int[] dims, MClass rc)
    {
        if (rc != MClass.Double && rc != MClass.Char)
            for (int i = 0; i < re.Length; i++) re[i] = Mat.Sat(rc, re[i]);
        return new Mat(rc, dims, re);
    }

    static Mat Zip<TOperator>(Mat a, Mat b, MClass rc) where TOperator : IBinaryOperator<double, double, double>
    {
        var re = ZipRaw<TOperator>(a.Re, a.Dims, b.Re, b.Dims, out var rd);
        return Saturated(re, rd, rc);
    }

    /// <summary>A function of two real values over broadcast operands, saturated to the result class.</summary>
    public static Mat Zip(Mat a, Mat b, Func<double, double, double> f, MClass rc)
    {
        if (a.Re.Length == 1 && b.Re.Length == 1) return Saturated(new[] { f(a.Re[0], b.Re[0]) }, Mat.D11, rc);
        var rd = ResultDims(a.Re, a.Dims, b.Re, b.Dims);
        return Saturated(Reversed(a.Re, a.Dims).Combine(Reversed(b.Re, b.Dims), f).Buffer, rd, rc);
    }

    static Mat ZipComplex(Mat a, Mat b, Func<Complex, Complex, Complex> f, MClass rc)
    {
        static Complex[] Values(Mat m)
        {
            var z = new Complex[m.Re.Length];
            for (int i = 0; i < z.Length; i++) z[i] = new(m.Re[i], m.Im?[i] ?? 0);
            return z;
        }
        Complex[] x = Values(a), y = Values(b);
        var rd = ResultDims(x, a.Dims, y, b.Dims);
        var values = Reversed(x, a.Dims).Combine(Reversed(y, b.Dims), f).Buffer;
        var re = new double[values.Length];
        var im = new double[values.Length];
        for (int i = 0; i < values.Length; i++) { re[i] = values[i].Real; im[i] = values[i].Imaginary; }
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

    /// <summary>A matrix times a real number, both parts.</summary>
    internal static Mat Scale(Mat m, double factor) =>
        new(m.Class, (int[])m.Dims.Clone(), m.Re.Select(x => x * factor).ToArray(), m.Im?.Select(x => x * factor).ToArray());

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
            // A real operand scales each part on its own, as MATLAB and Octave do: 2 * (1 - Inf i) is 2 - Inf i, not NaN - Inf i.
            bool aReal = a.Im == null, bReal = b.Im == null;
            Func<Complex, Complex, Complex> cf = op switch
            {
                "+" => (x, y) => x + y,
                "-" => (x, y) => x - y,
                ".*" when aReal => (x, y) => new Complex(x.Real * y.Real, x.Real * y.Imaginary),
                ".*" when bReal => (x, y) => new Complex(x.Real * y.Real, x.Imaginary * y.Real),
                ".*" => (x, y) => x * y,
                _ when bReal => (x, y) => new Complex(x.Real / y.Real, x.Imaginary / y.Real),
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
        return op switch
        {
            "+" => Zip<Plus<double>>(a, b, rc),
            "-" => Zip<Minus<double>>(a, b, rc),
            ".*" => Zip<Times<double>>(a, b, rc),
            _ => Zip<Over<double>>(a, b, rc),
        };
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
        if (needComplex) return ZipComplex(a, b, (x, y) => Pow(x, y), rc);
        return Zip<Raised>(a, b, rc);
    }

    /// <summary>Small whole exponents by multiplication, so that (1i)^2 is exactly -1.</summary>
    static Complex Pow(Complex x, Complex y)
    {
        if (y.Imaginary != 0 || y.Real != Math.Floor(y.Real) || Math.Abs(y.Real) > 64)
            return x == Complex.Zero && y == Complex.Zero ? Complex.One : Complex.Pow(x, y);
        var result = Complex.One;
        for (int k = (int)Math.Abs(y.Real); k > 0; k >>= 1, x *= x) if ((k & 1) != 0) result *= x;
        return y.Real < 0 ? Complex.One / result : result;
    }

    static Mat Compare(Mat a, Mat b, string op)
    {
        if ((a.Im != null || b.Im != null) && op is "==" or "~=")
        {
            var z = ZipComplex(a, b, (x, y) => x == y ? Complex.One : Complex.Zero, MClass.Logical);
            if (op == "~=") for (int i = 0; i < z.Re.Length; i++) z.Re[i] = 1 - z.Re[i];
            return new Mat(MClass.Logical, z.Dims, z.Re);
        }
        int[] rd;
        var re = op switch
        {
            "==" => ZipRaw<Equal<double>>(a.Re, a.Dims, b.Re, b.Dims, out rd),
            "~=" => ZipRaw<Unequal<double>>(a.Re, a.Dims, b.Re, b.Dims, out rd),
            "<" => ZipRaw<Less<double>>(a.Re, a.Dims, b.Re, b.Dims, out rd),
            "<=" => ZipRaw<LessOrEqual<double>>(a.Re, a.Dims, b.Re, b.Dims, out rd),
            ">" => ZipRaw<Greater<double>>(a.Re, a.Dims, b.Re, b.Dims, out rd),
            _ => ZipRaw<GreaterOrEqual<double>>(a.Re, a.Dims, b.Re, b.Dims, out rd),
        };
        return new Mat(MClass.Logical, rd, re);
    }

    static Mat Logical(Mat a, Mat b, bool and)
    {
        int[] rd;
        double[] x = Truths(a), y = Truths(b);
        var re = and ? ZipRaw<Both>(x, a.Dims, y, b.Dims, out rd) : ZipRaw<Either>(x, a.Dims, y, b.Dims, out rd);
        return new Mat(MClass.Logical, rd, re);
    }

    /// <summary>Values that are zero exactly where the element is: a complex element is true when either part is not zero.</summary>
    internal static double[] Truths(Mat m) => m.Im is null ? m.Re : m.Re.Select((x, k) => x != 0 || m.Im[k] != 0 ? 1.0 : 0.0).ToArray();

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

