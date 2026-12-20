using System.Numerics;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>
/// Complex arguments for the functions whose kernels are real, and a few signal functions that are complex from the start. A function that
/// cannot take complex values says so: none may drop the imaginary part without a word. Checked against GNU Octave by ops/OctaveDiff.cs.
/// </summary>
public static class ComplexFns
{
    /// <summary>Real-only functions that read just the real part: a complex argument is an error.</summary>
    const string RealOnly =
        "atan2 bitand bitor bitshift bitxor complex cummax cummin dec2bin dec2hex eps erfinv factor gcd histc idivide ind2sub int8 int16 int32 int64 " +
        "intersect ismember isprime lcm mod mode nchoosek nthroot primes range rem setdiff sortrows sub2ind uint8 uint16 uint32 uint64 union";

    static bool IsComplex(MValue v) => v is Mat { Im: not null };

    /// <summary>Replaces the function only for calls with at least one complex argument: the real path stays as it was.</summary>
    static void WhenComplex(Interp it, string name, Func<BuiltinFn, Interp, MValue[], int, MValue[]> complex)
    {
        var real = it.Builtins[name];
        it.Builtins[name] = (i, a, n) => a.Any(IsComplex) ? complex(real, i, a, n) : real(i, a, n);
    }

    static Mat Part(Mat m, bool imaginary) =>
        new(m.Class, (int[])m.Dims.Clone(), imaginary ? (double[]?)m.Im?.Clone() ?? new double[m.Re.Length] : (double[])m.Re.Clone());

    static Mat Conjugate(Mat m) => m.Im is null ? m : new(m.Class, (int[])m.Dims.Clone(), m.Re, m.Im.Select(x => -x).ToArray());

    static Mat TimesI(Mat m) => Ops.Normalize(new(m.Class, (int[])m.Dims.Clone(), m.Im is null ? new double[m.Re.Length] : m.Im.Select(x => -x).ToArray(), (double[])m.Re.Clone()));

    static Complex[] Values(Mat m) => m.Re.Select((x, k) => new Complex(x, m.Im?[k] ?? 0)).ToArray();

    static Mat From(Complex[] z, int[] dims, MClass cls = MClass.Double) =>
        Ops.Normalize(new Mat(cls, dims, z.Select(x => x.Real).ToArray(), z.Select(x => x.Imaginary).ToArray()));

    static int[] Shape(Mat like, int count) => like.Dims[1] == 1 && like.Numel > 1 ? [count, 1] : [1, count];

    static MClass Floating(params Mat[] m) => m.Any(x => x.Class == MClass.Single) ? MClass.Single : MClass.Double;

    static MatException Unsupported(string name) => new("MATLAB:UndefinedFunction", $"{name}: complex arguments are not supported.");

    /// <summary>f is linear in each of the given arguments: f(u + iv) = f(u) + i f(v), one argument after the other.</summary>
    static void Multilinear(Interp it, string name, Func<MValue[], int[]> arguments) => WhenComplex(it, name, (real, i, a, n) =>
    {
        if (n > 1) throw Unsupported(name + " with more than one output");
        var linear = arguments(a);
        if (Enumerable.Range(0, a.Length).Any(k => IsComplex(a[k]) && !linear.Contains(k))) throw Unsupported(name);
        return [Expand(a)];

        Mat Expand(MValue[] args)
        {
            int at = Array.FindIndex(args, IsComplex);
            if (at < 0) return (Mat)real(i, args, 1)[0];
            var m = (Mat)args[at];
            MValue[] u = [.. args], v = [.. args];
            (u[at], v[at]) = (Part(m, false), Part(m, true));
            return (Mat)Ops.Binary("+", Expand(u), TimesI(Expand(v)));
        }
    });

    /// <summary>f takes its values from several arguments without multiplying them: every part on its own, all together.</summary>
    static void PartByPart(Interp it, string name, Func<MValue[], int[]> arguments) => WhenComplex(it, name, (real, i, a, n) =>
    {
        var linear = arguments(a);
        if (Enumerable.Range(0, a.Length).Any(k => IsComplex(a[k]) && !linear.Contains(k))) throw Unsupported(name);
        MValue[] Of(bool imaginary) => real(i, a.Select((v, k) => linear.Contains(k) && v is Mat m ? Part(m, imaginary) : v).ToArray(), n);
        return Of(false).Zip(Of(true), (x, y) =>
        {
            var (re, im) = ((Mat)x, (Mat)y);
            return (MValue)Ops.Normalize(new Mat(re.Class, re.Dims, re.Re, im.Re));
        }).ToArray();
    });

    static int[] First(MValue[] a) => [0];
    static int[] FirstTwo(MValue[] a) => [0, 1];
    static int[] All(MValue[] a) => Enumerable.Range(0, a.Length).ToArray();

    public static void Register(Reg r)
    {
        var it = r.Interp;
        r.F("blkdiag", BlockDiagonal);
        r.F("vander", Vandermonde);
        r.N("filter", (_, a, n) => Filter(a, n));
        r.F("ishermitian", a =>
        {
            var m = M(a[0], "ishermitian");
            if (m.Dims.Length != 2 || m.Dims[0] != m.Dims[1] || m.IsChar) return Bool(false);
            int n = m.Dims[0]; var z = Values(m);
            for (int i = 0; i < n; i++) for (int j = 0; j <= i; j++) if (z[j * n + i] != Complex.Conjugate(z[i * n + j])) return Bool(false);
            return Bool(true);
        });
        r.N("nthargout", (i, a, _) =>
        {
            int k = I(a[0], "nthargout"); bool counted = a.Length > 1 && a[1] is Mat { IsChar: false };
            int count = counted ? I(a[1], "nthargout") : k;
            var outputs = i.Call(a[counted ? 2 : 1], a[(counted ? 3 : 2)..], count);
            if (k < 1 || k > outputs.Length) throw Err("nthargout", "N must be a valid output number");
            return [outputs[k - 1]];
        });

        Multilinear(it, "dot", FirstTwo);
        WhenComplex(it, "dot", (bilinear, i, a, n) => bilinear(i, [a[0] is Mat x ? Conjugate(x) : a[0], .. a[1..]], n));   // xᴴ·y
        Multilinear(it, "cross", FirstTwo);
        Multilinear(it, "conv", FirstTwo);
        Multilinear(it, "trapz", a => a.Length == 1 ? [0] : [0, 1]);
        Multilinear(it, "cumtrapz", a => a.Length == 1 ? [0] : [0, 1]);
        Multilinear(it, "interp1", a => a.Length == 2 || (a.Length > 2 && IsStr(a[2])) ? [0] : [1]);
        PartByPart(it, "polyint", FirstTwo);
        PartByPart(it, "diag", First);
        PartByPart(it, "triu", First);
        PartByPart(it, "tril", First);
        PartByPart(it, "linspace", FirstTwo);
        PartByPart(it, "meshgrid", All);
        PartByPart(it, "ndgrid", All);
        PartByPart(it, "gradient", First);
        foreach (var name in new[] { "round", "fix", "floor", "ceil" }) PartByPart(it, name, First);
        PartByPart(it, "accumarray", a => a.Length == 2 ? [1] : []);   // the plain sum; not a function handle
        WhenComplex(it, "toeplitz", (real, i, a, n) =>
        {
            // toeplitz (r) is Hermitian: r is the first row, its conjugate the first column
            var c = M(a[0], "toeplitz"); var row = a.Length > 1 ? M(a[1], "toeplitz") : c;
            Complex[] down = Values(a.Length > 1 ? c : Conjugate(c)), right = Values(row);
            if (a.Length < 2 && right.Length > 0) down[0] = right[0];
            int m = down.Length, columns = right.Length;
            var z = new Complex[m * columns];
            for (int j = 0; j < columns; j++) for (int k = 0; k < m; k++) z[j * m + k] = k >= j ? down[k - j] : right[j - k];
            return [From(z, [m, columns], Floating(c, row))];
        });
        WhenComplex(it, "hypot", (real, i, a, n) => real(i, a.Select(v => v is Mat { Im: not null } m ? Modulus(m) : v).ToArray(), n));
        WhenComplex(it, "nnz", (_, _, a, _) => [Num(Values(M(a[0])).Count(z => z != Complex.Zero))]);
        WhenComplex(it, "nzmax", (_, _, a, _) => [Num(Values(M(a[0])).Count(z => z != Complex.Zero))]);
        WhenComplex(it, "sign", (_, _, a, _) =>
        {
            var m = M(a[0], "sign");
            return [From(Values(m).Select(z => z == Complex.Zero ? z : z / Complex.Abs(z)).ToArray(), m.Dims, Floating(m))];
        });
        WhenComplex(it, "polyval", (_, _, a, n) =>
        {
            if (n > 1 || a.Length > 2) throw Unsupported("polyval with scaling or an error estimate");
            var p = Values(M(a[0], "polyval")); var x = M(a[1], "polyval");
            return [From(Values(x).Select(z => p.Aggregate(Complex.Zero, (sum, c) => sum * z + c)).ToArray(), x.Dims, Floating(x, M(a[0])))];
        });
        WhenComplex(it, "polyfit", (_, _, a, n) =>
        {
            if (n > 1) throw Unsupported("polyfit with more than one output");
            Mat x = M(a[0], "polyfit"), y = M(a[1], "polyfit"); int degree = I(a[2], "polyfit"), m = x.Numel;
            var z = Values(x); var powers = new Complex[m * (degree + 1)];
            for (int k = 0; k < m; k++)
            {
                var power = Complex.One;
                for (int j = degree; j >= 0; j--, power *= z[k]) powers[j * m + k] = power;
            }
            return [Ops.Transpose(LinAlg.LDivide(From(powers, [m, degree + 1]), From(Values(y), [y.Numel, 1])), false)];
        });
        WhenComplex(it, "polyder", (_, _, a, n) =>
        {
            if (a.Length > 1 || n > 1) throw Unsupported("polyder of a product or a quotient");
            var p = Values(M(a[0], "polyder"));
            if (p.Length <= 1) return [Num(0)];
            var d = p[..^1].Select((c, k) => c * (p.Length - 1 - k)).SkipWhile(c => c == Complex.Zero).ToArray();
            return [d.Length == 0 ? Num(0) : From(d, [1, d.Length])];
        });
        WhenComplex(it, "deconv", (_, _, a, n) =>
        {
            Mat y = M(a[0], "deconv"), by = M(a[1], "deconv");
            Complex[] rest = Values(y), d = Values(by);
            if (d.Length == 0 || d[0] == Complex.Zero) throw new MatException("Octave:invalid-input-arg", "deconv: divisor cannot be zero");
            if (rest.Length < d.Length) return new MValue[] { Num(0), y }[..Math.Clamp(n, 1, 2)];
            var q = new Complex[rest.Length - d.Length + 1];
            for (int k = 0; k < q.Length; k++)
            {
                q[k] = rest[k] / d[0];
                for (int j = 1; j < d.Length; j++) rest[k + j] -= q[k] * d[j];
                rest[k] = Complex.Zero;
            }
            return new MValue[] { From(q, Shape(y, q.Length)), From(rest, y.Dims) }[..Math.Clamp(n, 1, 2)];
        });
        foreach (var name in new[] { "logical", "xor", "spones" })
            WhenComplex(it, name, (real, i, a, n) => real(i, a.Select(v => v is Mat { Im: not null } m ? new Mat(m.Class, m.Dims, Ops.Truths(m)) : v).ToArray(), n));
        foreach (var name in new[] { "max", "min" })
        {
            bool larger = name == "max";
            WhenComplex(it, name, (real, i, a, n) => a.Length == 2 ? [Extreme(M(a[0], name), M(a[1], name), larger)] : real(i, a, n).Select(v => v is Mat m ? Ops.Normalize(m) : v).ToArray());
        }
        WhenComplex(it, "logspace", (_, i, a, _) => [Ops.Binary(".^", Num(10), i.Builtins["linspace"](i, [.. a[..2], a.Length > 2 ? a[2] : Num(50)], 1)[0])]);
        WhenComplex(it, "unique", (_, _, a, n) => Unique(a, n));

        foreach (var name in RealOnly.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (it.Builtins.ContainsKey(name)) WhenComplex(it, name, (_, _, _, _) => throw Unsupported(name));
    }

    /// <summary>max and min of two arrays compare moduli when either is complex, and the arguments of equal moduli.</summary>
    static MValue Extreme(Mat a, Mat b, bool larger)
    {
        MValue x = Modulus(a), y = Modulus(b);
        MValue beyond = Ops.Binary(larger ? ">" : "<", y, x), tie = Ops.Binary("==", y, x), turned = Ops.Binary(larger ? ">" : "<", Argument(b), Argument(a));
        var second = Ops.Binary("|", Ops.Binary("|", beyond, Ops.Binary("&", tie, turned)), Ops.Binary("~=", x, x));
        var first = Ops.Unary("~", second);
        return Ops.Normalize((Mat)Ops.Binary("+", Keep(a, first), Keep(b, second)));
        static Mat Argument(Mat m) => new((int[])m.Dims.Clone(), Values(m).Select(z => z.Phase).ToArray());
        static MValue Keep(Mat m, MValue where) => Ops.Binary(".*", new Mat(m.Class, m.Dims, m.Re.Select(v => double.IsNaN(v) ? 0 : v).ToArray(), m.Im), where);
    }

    static Mat Modulus(Mat m) => new(Floating(m), (int[])m.Dims.Clone(), Values(m).Select(Complex.Abs).ToArray());

    /// <summary>Distinct values by modulus and then by argument, the order of sort for complex numbers.</summary>
    static MValue[] Unique(MValue[] a, int n)
    {
        if (a.Length > 1 && !(a.Length == 2 && IsStr(a[1]) && S(a[1]) is "first" or "last" or "stable")) throw Unsupported("unique with \"rows\"");
        string order = a.Length > 1 ? S(a[1]) : "last";
        var m = M(a[0], "unique"); var z = Values(m);
        var distinct = z.Distinct();
        var u = (order == "stable" ? distinct : distinct.OrderBy(Complex.Abs).ThenBy(x => x.Phase)).ToArray();
        int[] dims = m.Dims.Length == 2 && m.Dims[0] == 1 ? [1, u.Length] : [u.Length, 1];
        var position = u.Select((x, k) => (x, k)).ToDictionary(p => p.x, p => p.k);
        var from = u.Select(x => 1.0 + (order == "last" ? Array.LastIndexOf(z, x) : Array.IndexOf(z, x))).ToArray();
        int[] all = dims[0] == 1 && m.Dims[0] == 1 ? [1, z.Length] : [z.Length, 1];
        return new MValue[] { From(u, dims, m.Class), new Mat(dims, from), new Mat(all, z.Select(x => position[x] + 1.0).ToArray()) }[..Math.Clamp(n, 1, 3)];
    }

    static MValue BlockDiagonal(MValue[] a)
    {
        if (a.Length == 0) throw new MatException("Octave:invalid-fun-call", "Invalid call to blkdiag");
        var blocks = a.Select(v => M(v, "blkdiag")).ToArray();
        if (blocks.Any(b => b.Dims.Length != 2)) throw Err("blkdiag", "all arguments must be 2-D matrices");
        int rows = blocks.Sum(b => b.Dims[0]), columns = blocks.Sum(b => b.Dims[1]), top = 0, left = 0;
        var z = new Complex[rows * columns];
        foreach (var b in blocks)
        {
            var values = Values(b); int m = b.Dims[0], n = b.Dims[1];
            for (int j = 0; j < n; j++) Array.Copy(values, j * m, z, (left + j) * rows + top, m);
            top += m; left += n;
        }
        return From(z, [rows, columns], Floating(blocks));
    }

    static MValue Vandermonde(MValue[] a)
    {
        var c = M(a[0], "vander"); var x = Values(c);
        int m = x.Length, n = a.Length > 1 ? I(a[1], "vander") : m;
        var z = new Complex[m * n];
        for (int k = 0; k < m; k++)
        {
            var power = Complex.One;
            for (int j = n - 1; j >= 0; j--, power *= x[k]) z[j * m + k] = power;
        }
        return From(z, [m, n], Floating(c));
    }

    /// <summary>
    /// [y, zf] = filter (b, a, x, zi): the difference equation a(1) y[n] = Σ b(k) x[n−k] − Σ a(k) y[n−k], along the first dimension that is
    /// not 1, in the transposed direct form II whose state is what zi and zf carry.
    /// </summary>
    static MValue[] Filter(MValue[] args, int nargout)
    {
        if (args.Length is < 3 or > 5) throw new MatException("Octave:invalid-fun-call", "Invalid call to filter");
        Mat mb = M(args[0], "filter"), ma = M(args[1], "filter"), x = M(args[2], "filter");
        Complex[] b = Values(mb), a = Values(ma), input = Values(x);
        if (a.Length == 0 || a[0] == Complex.Zero) throw Err("filter", "a_0 cannot be zero");
        int order = Math.Max(a.Length, b.Length);
        Complex a0 = a[0];
        Array.Resize(ref a, order); Array.Resize(ref b, order);
        for (int k = 0; k < order; k++) if (a0 != Complex.One) { a[k] /= a0; b[k] /= a0; }

        int dim = args.Length > 4 ? I(args[4], "filter") - 1 : Math.Max(0, Array.FindIndex(x.Dims, d => d != 1));
        if (dim < 0 || dim >= x.Dims.Length) throw Err("filter", "DIM must be a valid dimension");
        int length = x.Dims[dim], inner = Dm.Numel(x.Dims[..dim]), outer = Dm.Numel(x.Dims[(dim + 1)..]), channels = inner * outer;
        var initial = args.Length > 3 ? M(args[3], "filter") : null;
        var start = initial is null || initial.Numel == 0 ? new Complex[(order - 1) * channels] : Values(initial);
        if (start.Length != (order - 1) * channels) throw Err("filter", "first dimension of SI must be of length max (length (a), length (b)) - 1");

        bool real = mb.Im is null && ma.Im is null && x.Im is null && initial?.Im is null;
        var output = new Complex[input.Length];
        for (int c = 0; c < channels; c++)
        {
            int first = c / inner * inner * length + c % inner;
            var state = new Span<Complex>(start, c * (order - 1), order - 1);
            for (int t = 0; t < length; t++)
            {
                int at = first + t * inner;
                Complex u = input[at], y = b[0] * u + (order > 1 ? state[0] : Complex.Zero);
                for (int k = 1; k < order; k++) state[k - 1] = (k < order - 1 ? state[k] : Complex.Zero) + b[k] * u - a[k] * y;
                output[at] = y;
            }
        }
        var cls = Floating(mb, ma, x);
        Mat Result(Complex[] z, int[] dims) => real ? new Mat(cls, dims, z.Select(v => cls == MClass.Single ? (float)v.Real : v.Real).ToArray()) : From(z, dims, cls);
        var filtered = Result(output, (int[])x.Dims.Clone());
        return nargout < 2 ? [filtered] : [filtered, Result(start, [order - 1, channels])];
    }
}
