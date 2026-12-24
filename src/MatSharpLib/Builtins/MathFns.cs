using System.Numerics;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Elementwise mathematics, rounding, number theory, operator function forms.</summary>
public static class MathFns
{
    static void U(Reg r, string name, Func<double, double> f, bool keepInt = false, Func<Complex, Complex>? cf = null, Func<double, bool>? leavesReals = null)
        => r.F(name, a => Unary(M(a[0], name), f, keepInt, cf, leavesReals));

    /// <summary>
    /// A function whose real argument can leave the real line (asin of 2, acosh of 0.5): a real input uses <paramref name="realCut"/>,
    /// which gives the value Octave gives on the branch cut, a complex input uses <paramref name="cf"/>.
    /// </summary>
    static void UC(Reg r, string name, Func<double, double> f, Func<double, Complex> realCut, Func<Complex, Complex> cf, Func<double, bool> leavesReals)
        => r.F(name, a =>
        {
            if (a.Length != 1) throw new MatException("Octave:invalid-fun-call", $"Invalid call to {name}: it takes one argument.");
            var m = M(a[0], name);
            if (m.Im == null && !m.Re.Any(leavesReals)) return Unary(m, f, false, cf, leavesReals);
            var re = new double[m.Re.Length]; var im = new double[m.Re.Length];
            for (int i = 0; i < re.Length; i++)
            {
                double x = m.Re[i];
                if (m.Im != null && m.Im[i] != 0) { var w = cf(new Complex(x, m.Im[i])); re[i] = w.Real; im[i] = w.Imaginary; continue; }
                // an element with a zero imaginary part is treated as real, as Octave does (no signed zeros)
                if (double.IsNaN(x) || !leavesReals(x)) { re[i] = f(x); continue; }
                var z = realCut(x); re[i] = z.Real; im[i] = z.Imaginary;
            }
            return Ops.Normalize(new Mat(m.Class == MClass.Single ? MClass.Single : MClass.Double, m.Dims, re, im));
        });

    // Values on the branch cuts for a real argument, as GNU Octave 11 gives them (checked against octave-cli).
    static Complex Deg(Complex z) => new(z.Real * 180 / Math.PI, z.Imaginary * 180 / Math.PI);   // part by part, so an infinite part leaves the other finite
    static double ArcoshAbs(double x) => Math.Log(Math.Abs(x) + Math.Sqrt(x * x - 1));
    static Complex AsinCut(double x) => new(Math.Sign(x) * Math.PI / 2, -Math.Sign(x) * ArcoshAbs(x));                 // |x| > 1
    static Complex AcosCut(double x) => Math.PI / 2 - AsinCut(x);                                                    // |x| > 1
    static Complex AcoshCut(double x) => x <= -1 ? new(ArcoshAbs(x), Math.PI) : x == 0 ? new(0, Math.PI / 2) : new(0, -Math.Acos(x)); // x < 1 (Octave's sign, +i pi/2 at 0)
    static Complex AtanhCut(double x) => new(0.5 * Math.Log(Math.Abs((1 + x) / (1 - x))), Math.PI / 2);              // |x| > 1

    public static Mat Unary(Mat m, Func<double, double> f, bool keepInt, Func<Complex, Complex>? cf, Func<double, bool>? leavesReals)
    {
        MClass rc = m.Class == MClass.Single ? MClass.Single : keepInt && m.IsInteger ? m.Class : MClass.Double;
        bool complex = m.Im != null || (leavesReals != null && cf != null && m.Re.Any(leavesReals));
        if (complex)
        {
            if (cf == null) throw new MatException("MATLAB:UndefinedFunction", "Function is not defined for complex values.");
            var re = new double[m.Re.Length]; var im = new double[m.Re.Length];
            for (int i = 0; i < re.Length; i++)
            {
                var z = cf(new Complex(m.Re[i], m.Im?[i] ?? 0));
                re[i] = z.Real; im[i] = z.Imaginary;
            }
            return Ops.Normalize(new Mat(rc, m.Dims, re, im));
        }
        var res = new double[m.Re.Length];
        for (int i = 0; i < res.Length; i++) res[i] = f(m.Re[i]);
        if (rc != MClass.Double) for (int i = 0; i < res.Length; i++) res[i] = Mat.Sat(rc, res[i]);
        return new Mat(rc, m.Dims, res);
    }

    internal static Mat Binary(MValue a, MValue b, Func<double, double, double> f, string fn)
    {
        var x = M(a, fn); var y = M(b, fn);
        return Ops.Zip(x, y, f, Ops.ResultClass(x, y, fn));
    }

    public static void Register(Reg r)
    {
        U(r, "sqrt", Math.Sqrt, false, Complex.Sqrt, x => x < 0);
        U(r, "exp", Math.Exp, false, Complex.Exp);
        U(r, "expm1", x => Math.Abs(x) < 1e-5 ? x + x * x / 2 + x * x * x / 6 : Math.Exp(x) - 1);
        U(r, "log", Math.Log, false, Complex.Log, x => x < 0);
        U(r, "log2", Math.Log2, false, z => Complex.Log(z) / Math.Log(2), x => x < 0);
        U(r, "log10", Math.Log10, false, Complex.Log10, x => x < 0);
        U(r, "log1p", x => Math.Abs(x) < 1e-5 ? x - x * x / 2 + x * x * x / 3 : Math.Log(1 + x));
        U(r, "sin", Math.Sin, false, Complex.Sin);
        U(r, "cos", Math.Cos, false, Complex.Cos);
        U(r, "tan", Math.Tan, false, Complex.Tan);
        UC(r, "asin", Math.Asin, AsinCut, Complex.Asin, x => Math.Abs(x) > 1);
        UC(r, "acos", Math.Acos, AcosCut, Complex.Acos, x => Math.Abs(x) > 1);
        U(r, "atan", Math.Atan, false, Complex.Atan);
        U(r, "sinh", Math.Sinh, false, Complex.Sinh);
        U(r, "cosh", Math.Cosh, false, Complex.Cosh);
        U(r, "tanh", Math.Tanh, false, Complex.Tanh);
        U(r, "asinh", Math.Asinh, false, ComplexAsinh);
        UC(r, "acosh", Math.Acosh, AcoshCut, ComplexAcosh, x => x < 1);
        UC(r, "atanh", Math.Atanh, AtanhCut, z => 0.5 * Complex.Log((1 + z) / (1 - z)), x => Math.Abs(x) > 1);
        U(r, "sec", x => 1 / Math.Cos(x));
        U(r, "csc", x => 1 / Math.Sin(x));
        U(r, "cot", x => 1 / Math.Tan(x));
        U(r, "sind", x => { double q = x % 360; return q % 180 == 0 ? 0 : Math.Sin(q * Math.PI / 180); });
        U(r, "cosd", x => { double q = Math.Abs(x % 360); return q == 90 || q == 270 ? 0 : Math.Cos(q * Math.PI / 180); });
        U(r, "tand", x => Math.Tan(x * Math.PI / 180));
        // Reciprocal and inverse trigonometric and hyperbolic functions, and the degree forms (found missing by the Electronics course, M-19).
        const double R2D = 180 / Math.PI;
        U(r, "secd", x => 1 / CosD(x));
        U(r, "cscd", x => 1 / SinD(x));
        U(r, "cotd", x => 1 / TanD(x));
        UC(r, "asind", x => Math.Asin(x) * R2D, x => Deg(AsinCut(x)), z => Complex.Asin(z) * R2D, x => Math.Abs(x) > 1);
        UC(r, "acosd", x => Math.Acos(x) * R2D, x => Deg(AcosCut(x)), z => Complex.Acos(z) * R2D, x => Math.Abs(x) > 1);
        U(r, "atand", x => Math.Atan(x) * R2D, false, z => Complex.Atan(z) * R2D);
        UC(r, "asecd", x => Math.Acos(1 / x) * R2D, x => Deg(AcosCut(1 / x)), z => Complex.Acos(1 / z) * R2D, x => Math.Abs(x) < 1);
        UC(r, "acscd", x => Math.Asin(1 / x) * R2D, x => Deg(AsinCut(1 / x)), z => Complex.Asin(1 / z) * R2D, x => Math.Abs(x) < 1);
        U(r, "acotd", x => Math.Atan(1 / x) * R2D, false, z => Complex.Atan(1 / z) * R2D);
        UC(r, "asec", x => Math.Acos(1 / x), x => AcosCut(1 / x), z => Complex.Acos(1 / z), x => Math.Abs(x) < 1);
        UC(r, "acsc", x => Math.Asin(1 / x), x => AsinCut(1 / x), z => Complex.Asin(1 / z), x => Math.Abs(x) < 1);
        U(r, "acot", x => Math.Atan(1 / x), false, z => Complex.Atan(1 / z));
        U(r, "sech", x => 1 / Math.Cosh(x), false, z => 1 / Complex.Cosh(z));
        U(r, "csch", x => 1 / Math.Sinh(x), false, z => 1 / Complex.Sinh(z));
        U(r, "coth", x => 1 / Math.Tanh(x), false, z => 1 / Complex.Tanh(z));
        UC(r, "asech", x => Math.Acosh(1 / x), x => AcoshCut(1 / x), z => ComplexAcosh(1 / z), x => x < 0 || x > 1);
        U(r, "acsch", x => Math.Asinh(1 / x), false, z => ComplexAsinh(1 / z));
        UC(r, "acoth", x => Math.Atanh(1 / x), x => x == 0 ? new Complex(0, Math.PI / 2) : AtanhCut(1 / x), z => 0.5 * Complex.Log((z + 1) / (z - 1)), x => Math.Abs(x) < 1);
        U(r, "deg2rad", x => x * Math.PI / 180);
        U(r, "rad2deg", x => x * 180 / Math.PI);
        U(r, "floor", Math.Floor, true);
        U(r, "ceil", Math.Ceiling, true);
        U(r, "fix", Math.Truncate, true);
        U(r, "round", x => Math.Round(x, MidpointRounding.AwayFromZero), true);
        U(r, "sign", x => double.IsNaN(x) ? double.NaN : Math.Sign(x), true);
        U(r, "gamma", Gamma);
        U(r, "lgamma", LogGamma);
        U(r, "gammaln", LogGamma);
        U(r, "factorial", x => { if (x < 0 || x != Math.Floor(x)) throw new MatException("MATLAB:factorial:negativeInput", "factorial: all N must be real non-negative integers."); return Math.Round(Gamma(x + 1)); });
        U(r, "erf", Erf);
        U(r, "erfc", x => 1 - Erf(x));
        U(r, "cbrt", Math.Cbrt);

        r.F("abs", a =>
        {
            var m = M(a[0], "abs");
            if (m.Im != null)
            {
                var res = new double[m.Re.Length];
                for (int i = 0; i < res.Length; i++) res[i] = Complex.Abs(new Complex(m.Re[i], m.Im[i]));
                return new Mat(m.Class == MClass.Single ? MClass.Single : MClass.Double, m.Dims, res);
            }
            return Unary(m, Math.Abs, true, null, null);
        });
        r.F("real", a => { var m = M(a[0]); return new Mat(m.IsFloat ? m.Class : MClass.Double, m.Dims, (double[])m.Re.Clone()); });
        r.F("imag", a => { var m = M(a[0]); return new Mat(m.IsFloat ? m.Class : MClass.Double, m.Dims, m.Im != null ? (double[])m.Im.Clone() : new double[m.Re.Length]); });
        r.F("conj", a => { var m = M(a[0]); return m.Im == null ? m : new Mat(m.Class, m.Dims, m.Re, m.Im.Select(x => -x).ToArray()); });
        r.F(new[] { "angle", "arg" }, a =>
        {
            var m = M(a[0]);
            var res = new double[m.Re.Length];
            for (int i = 0; i < res.Length; i++) res[i] = Math.Atan2(m.Im?[i] ?? 0, m.Re[i]);
            return new Mat(MClass.Double, m.Dims, res);
        });
        r.F("complex", a =>
        {
            var re = M(a[0]); var im = a.Length > 1 ? M(a[1]) : null;
            if (im == null) return re;
            var rr = Ops.Zip(re, im, (x, _) => x, MClass.Double);
            var ii = Ops.Zip(re, im, (_, y) => y, MClass.Double);
            return new Mat(MClass.Double, rr.Dims, rr.Re, ii.Re);
        });
        r.F("atan2", a => Binary(a[0], a[1], Math.Atan2, "atan2"));
        r.F("atan2d", a => Binary(a[0], a[1], (y, x) => Math.Atan2(y, x) * 180 / Math.PI, "atan2d"));
        r.F("besselj", a =>
        {
            if (a.Length < 2) throw new MatException("MATLAB:minrhs", "besselj: not enough input arguments (besselj(nu, x)).");
            return Binary(a[0], a[1], MathemaSharp.Core.SpecialFunctions.BesselJ, "besselj");
        });
        r.F(new[] { "merge", "ifelse" }, a => Merge(a));
        r.F("hypot", a => Binary(a[0], a[1], (x, y) => Math.Sqrt(x * x + y * y), "hypot"));
        r.F("mod", a => Binary(a[0], a[1], Mod, "mod"));
        r.F("rem", a => Binary(a[0], a[1], (x, y) => y == 0 ? x : x - Math.Truncate(x / y) * y, "rem"));
        r.F("idivide", a => Binary(a[0], a[1], (x, y) => Math.Truncate(x / y), "idivide"));
        r.F("nthroot", a => Binary(a[0], a[1], (x, n) => x < 0 && n % 2 != 0 ? -Math.Pow(-x, 1 / n) : Math.Pow(x, 1 / n), "nthroot"));
        r.F("gcd", a => Binary(a[0], a[1], Gcd, "gcd"));
        r.F("lcm", a => Binary(a[0], a[1], (x, y) => x == 0 || y == 0 ? 0 : Math.Abs(x / Gcd(x, y) * y), "lcm"));
        r.F("bitand", a => Binary(a[0], a[1], (x, y) => (double)((ulong)x & (ulong)y), "bitand"));
        r.F("bitor", a => Binary(a[0], a[1], (x, y) => (double)((ulong)x | (ulong)y), "bitor"));
        r.F("bitxor", a => Binary(a[0], a[1], (x, y) => (double)((ulong)x ^ (ulong)y), "bitxor"));
        r.F("bitshift", a => Binary(a[0], a[1], (x, n) => n >= 0 ? (double)((ulong)x << (int)n) : (double)((ulong)x >> (int)-n), "bitshift"));
        r.F("nchoosek", a =>
        {
            double n = D(a[0]), k = D(a[1]);
            double res = 1;
            k = Math.Min(k, n - k);
            for (int i = 1; i <= k; i++) res = res * (n - k + i) / i;
            return Num(Math.Round(res));
        });
        r.F("primes", a =>
        {
            int n = (int)D(a[0]);
            var sieve = new bool[Math.Max(n + 1, 2)];
            var list = new List<double>();
            for (int i = 2; i <= n; i++)
            {
                if (sieve[i]) continue;
                list.Add(i);
                for (long j = (long)i * i; j <= n; j += i) sieve[(int)j] = true;
            }
            return Mat.Row(list.ToArray());
        });
        r.F("isprime", a =>
        {
            var m = M(a[0]);
            return new Mat(MClass.Logical, m.Dims, m.Re.Select(x => IsPrime(x) ? 1.0 : 0.0).ToArray());
        });
        r.F("factor", a =>
        {
            double n = D(a[0]);
            var f = new List<double>();
            for (double p = 2; p * p <= n; p++) while (n % p == 0) { f.Add(p); n /= p; }
            if (n > 1 || f.Count == 0) f.Add(n);
            return Mat.Row(f.ToArray());
        });

        // ---- function forms of the operators
        void Op(string name, string op) => r.F(name, a =>
        {
            var v = a[0];
            for (int i = 1; i < a.Length; i++) v = Ops.Binary(op, v, a[i]);
            return v;
        });
        Op("plus", "+"); Op("minus", "-"); Op("times", ".*"); Op("rdivide", "./"); Op("ldivide", ".\\");
        Op("power", ".^"); Op("mtimes", "*"); Op("mrdivide", "/"); Op("mldivide", "\\"); Op("mpower", "^");
        Op("eq", "=="); Op("ne", "~="); Op("lt", "<"); Op("le", "<="); Op("gt", ">"); Op("ge", ">=");
        Op("and", "&"); Op("or", "|");
        r.F("not", a => Ops.Unary("~", a[0]));
        r.F("uminus", a => Ops.Unary("-", a[0]));
        r.F("uplus", a => Ops.Unary("+", a[0]));
        r.F("xor", a => Ops.Zip(M(a[0]), M(a[1]), (x, y) => (x != 0) != (y != 0) ? 1 : 0, MClass.Logical));
        r.F("transpose", a => Ops.Transpose(a[0], false));
        r.F("ctranspose", a => Ops.Transpose(a[0], true));
    }

    static double Mod(double x, double y)
    {
        if (y == 0) return x;
        double m = x - Math.Floor(x / y) * y;
        // guard against tiny rounding residues like mod(10, 0.1)
        if (Math.Abs(m - y) < 1e-14 * Math.Abs(y)) return 0;
        return m;
    }

    static double Gcd(double a, double b)
    {
        a = Math.Abs(a); b = Math.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    static bool IsPrime(double x)
    {
        if (x < 2 || x != Math.Floor(x)) return false;
        if (x < 4) return true;
        if (x % 2 == 0) return false;
        for (double p = 3; p * p <= x; p += 2) if (x % p == 0) return false;
        return true;
    }

    static readonly double[] LanczosC =
    {
        0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313,
        -176.61502916214059, 12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
    };

    static Complex ComplexAsinh(Complex z) => Complex.Log(z + Complex.Sqrt(z * z + 1));

    static Complex ComplexAcosh(Complex z) => Complex.Log(z + Complex.Sqrt(z + 1) * Complex.Sqrt(z - 1));

    static double SinD(double x) { double q = x % 360; return q % 180 == 0 ? 0 : Math.Sin(q * Math.PI / 180); }

    static double TanD(double x) { double q = x % 180; return q == 0 ? 0 : Math.Abs(q) == 90 ? double.PositiveInfinity : Math.Tan(q * Math.PI / 180); }

    static double CosD(double x) { double q = Math.Abs(x % 360); return q == 90 || q == 270 ? 0 : Math.Cos(q * Math.PI / 180); }

    /// <summary>Octave's <c>merge(mask, tval, fval)</c> (alias <c>ifelse</c>): a scalar mask picks one of the two values whole;
    /// an array mask picks element by element, each value being an array of the mask's size or a scalar.</summary>
    static MValue Merge(MValue[] a)
    {
        if (a.Length != 3) throw new MatException("Octave:invalid-fun-call", "merge: use merge(mask, tval, fval).");
        var mask = M(a[0], "merge");
        if (mask.Im != null) throw new MatException("Octave:merge:mask", "merge: MASK must be logical or real.");
        if (mask.Re.Length == 1) return mask.Re[0] != 0 ? a[1] : a[2];
        var t = M(a[1], "merge"); var f = M(a[2], "merge");
        int n = mask.Re.Length;
        foreach (var v in new[] { t, f })
            if (v.Re.Length != 1 && v.Re.Length != n) throw new MatException("Octave:merge:size", "merge: MASK, TVAL and FVAL must have the same size, or TVAL and FVAL must be scalars.");
        bool complex = t.Im != null || f.Im != null;
        var re = new double[n]; var im = complex ? new double[n] : null;
        for (int i = 0; i < n; i++)
        {
            var src = mask.Re[i] != 0 ? t : f;
            int k = src.Re.Length == 1 ? 0 : i;
            re[i] = src.Re[k];
            if (im != null) im[i] = src.Im?[k] ?? 0;
        }
        var rc = t.Class == f.Class ? t.Class : Ops.ResultClass(t, f, "merge");
        return complex ? Ops.Normalize(new Mat(rc, mask.Dims, re, im)) : new Mat(rc, mask.Dims, re);
    }

    public static double Gamma(double x)
    {
        if (x == Math.Floor(x))
        {
            if (x <= 0) return double.IsNegative(x) || x < 0 ? double.NaN : double.PositiveInfinity;
            if (x < 171) { double f = 1; for (int i = 2; i < x; i++) f *= i; return f; }
            return double.PositiveInfinity;
        }
        if (x < 0.5) return Math.PI / (Math.Sin(Math.PI * x) * Gamma(1 - x));
        x -= 1;
        double s = LanczosC[0];
        double t = x + 7.5;
        for (int i = 1; i < 9; i++) s += LanczosC[i] / (x + i);
        return Math.Sqrt(2 * Math.PI) * Math.Pow(t, x + 0.5) * Math.Exp(-t) * s;
    }

    public static double LogGamma(double x)
    {
        if (x <= 0 && x == Math.Floor(x)) return double.PositiveInfinity;
        if (x < 0.5) return Math.Log(Math.PI / Math.Abs(Math.Sin(Math.PI * x))) - LogGamma(1 - x);
        x -= 1;
        double s = LanczosC[0];
        double t = x + 7.5;
        for (int i = 1; i < 9; i++) s += LanczosC[i] / (x + i);
        return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(s);
    }

    public static double Erf(double x)
    {
        if (double.IsNaN(x)) return x;
        if (x < 0) return -Erf(-x);
        if (x < 2.5)
        {
            double term = x, sum = x, x2 = x * x;
            for (int n = 1; n < 100; n++)
            {
                term *= -x2 / n;
                double add = term / (2 * n + 1);
                sum += add;
                if (Math.Abs(add) < 1e-17 * Math.Abs(sum)) break;
            }
            return 2 / Math.Sqrt(Math.PI) * sum;
        }
        if (x > 6) return 1;
        // continued fraction for erfc
        double f = 0;
        for (int k = 60; k >= 1; k--) f = k / 2.0 / (x + f);
        double erfc = Math.Exp(-x * x) / Math.Sqrt(Math.PI) / (x + f);
        return 1 - erfc;
    }
}

