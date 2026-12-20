using System.Numerics;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Constants, constructors, shape/size queries, type predicates and conversions.</summary>
public static class CoreFns
{
    public static void Register(Reg r)
    {
        // ---- constants (callable with dims: pi(2,2) rarely used; Inf(2,3), NaN(3), true(2,2) are common)
        r.F("pi", a => Filled(a, Math.PI, "pi"));
        r.F("e", a => Filled(a, Math.E, "e"));
        r.F(new[] { "Inf", "inf" }, a => Filled(a, double.PositiveInfinity, "Inf"));
        r.F(new[] { "NaN", "nan", "NA" }, a => Filled(a, double.NaN, "NaN"));
        // eps(x) is the distance to the next number in the precision of x; eps("single") and eps(2, 3, "single") that of 1 in the class named
        r.F("eps", a =>
        {
            if (a.Length == 1 && a[0] is Mat { IsChar: false } m)
                return Map(m, m.Class == MClass.Single ? x => Spacing((float)x) : x => Spacing(x));
            bool single = a.Length > 0 && a[^1] is Mat { IsChar: true } name && name.AsString() == "single";
            var filled = Filled(a, single ? Spacing(1f) : Spacing(1.0), "eps");
            if (single) filled.Class = MClass.Single;
            return filled;
        });
        r.F(new[] { "i", "j", "I", "J" }, _ => Mat.Cplx(0, 1));
        r.F("true", a => { var m = Filled(a, 1, "true"); m.Class = MClass.Logical; return m; });
        r.F("false", a => { var m = Filled(a, 0, "false"); m.Class = MClass.Logical; return m; });
        r.F("realmax", _ => Num(double.MaxValue));
        r.F("realmin", _ => Num(2.2250738585072014e-308));
        r.F("flintmax", _ => Num(9007199254740992));
        r.F("intmax", a => { var c = a.Length > 0 ? Mat.ParseClass(S(a[0])) : MClass.Int32; return Mat.Of(c, Mat.Range(c).hi); });
        r.F("intmin", a => { var c = a.Length > 0 ? Mat.ParseClass(S(a[0])) : MClass.Int32; return Mat.Of(c, Mat.Range(c).lo); });

        // ---- constructors
        r.F("zeros", a => FilledCls(a, 0, "zeros"));
        r.F("ones", a => FilledCls(a, 1, "ones"));
        r.F("cell", a => MCell.Create(DimsFrom(a, 0, "cell")));
        r.F("eye", a =>
        {
            var d = DimsFrom(a, 0, "eye");
            return LinAlg.Identity(d[0], d[1]);
        });
        r.FI("rand", (it, a) => Random(it, a, "rand", false));
        r.FI("randn", (it, a) => Random(it, a, "randn", true));
        r.FI("randi", (it, a) =>
        {
            var lim = M(a[0], "randi");
            double lo = 1, hi = lim.Re[0];
            if (lim.Numel >= 2) { lo = lim.Re[0]; hi = lim.Re[1]; }
            var d = DimsFrom(a, 1, "randi");
            var res = new double[Dm.Numel(d)];
            for (int i = 0; i < res.Length; i++) res[i] = lo + Math.Floor(it.Rng.NextDouble() * (hi - lo + 1));
            return new Mat(MClass.Double, d, res);
        });
        r.FI("randperm", (it, a) =>
        {
            int n = I(a[0]);
            var p = Enumerable.Range(1, n).Select(x => (double)x).ToArray();
            for (int i = n - 1; i > 0; i--) { int j = it.Rng.Next(i + 1); (p[i], p[j]) = (p[j], p[i]); }
            return Mat.Row(p);
        });
        r.V("rng", (it, a) =>
        {
            if (a.Length > 0 && a[0] is Mat { IsChar: false } m) it.Rng = new Random((int)m.Re[0]);
            else it.Rng = new Random(42);
        });
        r.F("linspace", a =>
        {
            double lo = D(a[0]), hi = D(a[1]);
            int n = a.Length > 2 ? I(a[2]) : 100;
            var v = new double[Math.Max(n, 0)];
            for (int i = 0; i < v.Length; i++) v[i] = n == 1 ? hi : lo + (hi - lo) * i / (n - 1);
            if (v.Length > 0) v[^1] = hi;
            return Mat.Row(v);
        });
        r.F("logspace", a =>
        {
            double lo = D(a[0]), hi = D(a[1]);
            int n = a.Length > 2 ? I(a[2]) : 50;
            var v = new double[n];
            for (int i = 0; i < n; i++) v[i] = Math.Pow(10, n == 1 ? hi : lo + (hi - lo) * i / (n - 1));
            return Mat.Row(v);
        });
        r.F("colon", a => a.Length == 2 ? Ops.MakeRange(D(a[0]), 1, D(a[1])) : Ops.MakeRange(D(a[0]), D(a[1]), D(a[2])));
        r.F("repmat", a => RepMat(a));
        r.F("cat", a => Ops.Cat(I(a[0]) - 1, a.Skip(1).ToList()));
        r.F("horzcat", a => Ops.HorzCat(a));
        r.F("vertcat", a => Ops.VertCat(a));
        r.N("meshgrid", (it, a, n) =>
        {
            var x = M(a[0]); var y = a.Length > 1 ? M(a[1]) : x;
            int nx = x.Numel, ny = y.Numel;
            var X = new double[nx * ny]; var Y = new double[nx * ny];
            for (int j = 0; j < nx; j++) for (int i = 0; i < ny; i++) { X[j * ny + i] = x.Re[j]; Y[j * ny + i] = y.Re[i]; }
            return new MValue[] { new Mat(new[] { ny, nx }, X), new Mat(new[] { ny, nx }, Y) };
        });
        r.N("ndgrid", (it, a, n) =>
        {
            var x = M(a[0]); var y = a.Length > 1 ? M(a[1]) : x;
            int nx = x.Numel, ny = y.Numel;
            var X = new double[nx * ny]; var Y = new double[nx * ny];
            for (int j = 0; j < ny; j++) for (int i = 0; i < nx; i++) { X[j * nx + i] = x.Re[i]; Y[j * nx + i] = y.Re[j]; }
            return new MValue[] { new Mat(new[] { nx, ny }, X), new Mat(new[] { nx, ny }, Y) };
        });
        r.F("magic", a => Magic(I(a[0])));
        r.F("diag", a => Diag(M(a[0]), a.Length > 1 ? I(a[1]) : 0));
        r.F("tril", a => Tri(M(a[0]), a.Length > 1 ? I(a[1]) : 0, true));
        r.F("triu", a => Tri(M(a[0]), a.Length > 1 ? I(a[1]) : 0, false));

        // ---- shape queries
        r.N("size", (it, a, nout) =>
        {
            var v = a[0];
            if (a.Length > 1)
            {
                var dm = M(a[1]);
                var res = dm.Re.Select(d => d >= 1 && d <= v.Dims.Length ? (double)v.Dims[(int)d - 1] : 1).ToArray();
                if (nout <= 1) return One(res.Length == 1 ? Num(res[0]) : Mat.Row(res));
                return res.Select(x => (MValue)Num(x)).ToArray();
            }
            if (nout <= 1) return One(Mat.Row(v.Dims.Select(d => (double)d).ToArray()));
            var outs = new MValue[nout];
            for (int i = 0; i < nout; i++)
            {
                double d = i < v.Dims.Length ? v.Dims[i] : 1;
                if (i == nout - 1) for (int k = i + 1; k < v.Dims.Length; k++) d *= v.Dims[k];
                outs[i] = Num(d);
            }
            return outs;
        });
        r.F("numel", a => Num(a[0].Numel));
        r.F("length", a => Num(a[0].Numel == 0 ? 0 : a[0].Dims.Max()));
        r.F("ndims", a => Num(a[0].Dims.Length));
        r.F(new[] { "rows" }, a => Num(a[0].Dims[0]));
        r.F(new[] { "columns" }, a => Num(a[0].Dims[1]));
        r.F("isempty", a => Bool(a[0].Numel == 0));
        r.F("isscalar", a => Bool(a[0].Numel == 1));
        r.F("isvector", a => Bool(a[0].Dims.Length == 2 && (a[0].Dims[0] == 1 || a[0].Dims[1] == 1) && a[0].Numel >= 1));
        r.F("isrow", a => Bool(a[0].Dims.Length == 2 && a[0].Dims[0] == 1));
        r.F("iscolumn", a => Bool(a[0].Dims.Length == 2 && a[0].Dims[1] == 1));
        r.F("ismatrix", a => Bool(a[0].Dims.Length == 2));
        r.F("issquare", a => Bool(a[0].Dims.Length == 2 && a[0].Dims[0] == a[0].Dims[1]));
        r.F("reshape", a => Reshape(a));
        r.F("squeeze", a =>
        {
            var d = a[0].Dims;
            if (d.Length <= 2) return a[0];
            var nd = d.Where(x => x != 1).ToList();
            while (nd.Count < 2) nd.Add(1);
            return a[0].Reshape(nd.ToArray());
        });
        r.F("permute", a => Permute(a[0], M(a[1]).Re.Select(x => (int)x - 1).ToArray()));
        r.F("fliplr", a => Flip(a[0], 1));
        r.F("flipud", a => Flip(a[0], 0));
        r.F("flip", a => Flip(a[0], a.Length > 1 ? I(a[1]) - 1 : FirstNonSingleton(a[0])));
        r.F("rot90", a =>
        {
            int k = a.Length > 1 ? ((I(a[1]) % 4) + 4) % 4 : 1;
            MValue v = a[0];
            for (int q = 0; q < k; q++) v = Flip(Ops.Transpose(v, false), 0);
            return v;
        });
        r.F("circshift", a =>
        {
            var v = a[0];
            var sh = M(a[1]);
            int dim = a.Length > 2 ? I(a[2]) - 1 : (sh.Numel == 1 ? FirstNonSingleton(v) : -1);
            int[] shifts = new int[Math.Max(v.Dims.Length, 2)];
            if (dim >= 0) shifts[dim] = (int)sh.Re[0];
            else for (int q = 0; q < sh.Numel && q < shifts.Length; q++) shifts[q] = (int)sh.Re[q];
            return CircShift(v, shifts);
        });
        r.F("kron", a =>
        {
            var x = M(a[0]); var y = M(a[1]);
            int m1 = x.Dims[0], n1 = x.Dims[1], m2 = y.Dims[0], n2 = y.Dims[1];
            var res = new double[m1 * m2 * n1 * n2];
            var imaginary = x.Im is null && y.Im is null ? null : new double[res.Length];
            int rows = m1 * m2;
            for (int i = 0; i < m1; i++) for (int j = 0; j < n1; j++)
                for (int p = 0; p < m2; p++) for (int q = 0; q < n2; q++)
                {
                    int at = (j * n2 + q) * rows + i * m2 + p, k = j * m1 + i, l = q * m2 + p;
                    double xi = x.Im?[k] ?? 0, yi = y.Im?[l] ?? 0;
                    res[at] = x.Re[k] * y.Re[l];
                    if (imaginary is null) continue;
                    res[at] -= xi * yi;
                    imaginary[at] = x.Re[k] * yi + xi * y.Re[l];
                }
            return Ops.Normalize(new Mat(MClass.Double, new[] { rows, n1 * n2 }, res, imaginary));
        });
        r.F("sub2ind", a =>
        {
            var dims = M(a[0]).Re.Select(x => (int)x).ToArray();
            var subs = a.Skip(1).Select(x => M(x)).ToArray();
            var res = new double[subs[0].Numel];
            for (int i = 0; i < res.Length; i++)
            {
                int off = 0, stride = 1;
                for (int d = 0; d < subs.Length; d++)
                {
                    int s = (int)subs[d].Re[i];
                    if (s < 1 || s > (d < dims.Length ? dims[d] : 1)) throw new MatException("MATLAB:sub2ind:IndexOutOfRange", "Out of range subscript.");
                    off += (s - 1) * stride; stride *= d < dims.Length ? dims[d] : 1;
                }
                res[i] = off + 1;
            }
            return new Mat(subs[0].Dims, res);
        });
        r.N("ind2sub", (it, a, nout) =>
        {
            var dims = M(a[0]).Re.Select(x => (int)x).ToArray();
            var idx = M(a[1]);
            int k = Math.Max(nout, 1);
            var outs = Enumerable.Range(0, k).Select(_ => new double[idx.Numel]).ToArray();
            for (int i = 0; i < idx.Numel; i++)
            {
                int rem = (int)idx.Re[i] - 1;
                for (int d = 0; d < k; d++)
                {
                    int len = d == k - 1 ? int.MaxValue : (d < dims.Length ? dims[d] : 1);
                    outs[d][i] = rem % len + 1; rem /= len == int.MaxValue ? 1 : len;
                }
            }
            return outs.Select(o => (MValue)new Mat(idx.Dims, o)).ToArray();
        });

        // ---- type queries and conversions
        r.F("class", a => Str(a[0].ClassName));
        r.F("isnumeric", a => Bool(a[0] is Mat m && m.IsNumeric));
        r.F("isreal", a => Bool(a[0] is Mat { Im: null }));
        r.F("iscomplex", a => Bool(a[0] is Mat { Im: not null }));
        r.F("ischar", a => Bool(a[0] is Mat { IsChar: true }));
        r.F("iscell", a => Bool(a[0] is MCell));
        r.F("isstruct", a => Bool(a[0] is MStruct { TypeName: null }));
        r.F("islogical", a => Bool(a[0] is Mat { IsLogical: true }));
        r.F("isbool", a => Bool(a[0] is Mat { IsLogical: true }));
        r.F("isfloat", a => Bool(a[0] is Mat { IsFloat: true }));
        r.F("isinteger", a => Bool(a[0] is Mat { IsInteger: true }));
        r.F("is_function_handle", a => Bool(a[0] is MFunc));
        r.F("iscellstr", a => Bool(a[0] is MCell c && c.Data.All(x => x is Mat { IsChar: true })));
        r.F("isa", a =>
        {
            string c = S(a[1]);
            var v = a[0];
            bool ok = v.ClassName == c
                || (c == "numeric" && v is Mat { IsNumeric: true })
                || (c == "float" && v is Mat { IsFloat: true })
                || (c == "integer" && v is Mat { IsInteger: true });
            return Bool(ok);
        });
        foreach (var cn in new[] { "double", "single", "int8", "int16", "int32", "int64", "uint8", "uint16", "uint32", "uint64" })
        {
            var cls = Mat.ParseClass(cn);
            r.F(cn, a => ConvertTo(a[0], cls));
        }
        r.F("logical", a =>
        {
            var m = M(a[0], "logical");
            if (m.Re.Any(double.IsNaN)) throw new MatException("MATLAB:logical:nanConversion", "Conversion to logical from NaN is not possible.");
            return m.ConvertTo(MClass.Logical);
        });
        r.F("cast", a => ConvertTo(a[0], Mat.ParseClass(S(a[1]))));
        r.F("isequal", a =>
        {
            for (int i = 1; i < a.Length; i++) if (!Equal(a[0], a[i])) return Bool(false);
            return Bool(true);
        });
        r.F("nnz", a => Num(M(a[0]).Re.Count(x => x != 0)));
        r.F("isnan", a => Pred(a[0], double.IsNaN, true));
        r.F("isinf", a => Pred(a[0], double.IsInfinity, true));
        r.F("isfinite", a => Pred(a[0], double.IsFinite, false));
    }

    // ---------------------------------------------------------------- helpers
    public static Mat Map(Mat m, Func<double, double> f)
    {
        var res = new double[m.Re.Length];
        for (int i = 0; i < res.Length; i++) res[i] = f(m.Re[i]);
        return new Mat(m.Class == MClass.Single ? MClass.Single : MClass.Double, m.Dims, res);
    }

    static Mat Pred(MValue v, Func<double, bool> f, bool any)
    {
        if (v is not Mat m) return Bool(false);
        var res = new double[m.Re.Length];
        for (int i = 0; i < res.Length; i++)
        {
            bool re = f(m.Re[i]);
            res[i] = (m.Im == null ? re : any ? re || f(m.Im[i]) : re && f(m.Im[i])) ? 1 : 0;
        }
        return new Mat(MClass.Logical, m.Dims, res);
    }
    static double Spacing<T>(T x) where T : IFloatingPointIeee754<T>
    {
        x = T.Abs(x);
        return !T.IsFinite(x) ? double.NaN : double.CreateTruncating(x == T.Zero ? T.Epsilon : T.BitIncrement(x) - x);
    }

    static Mat Filled(MValue[] a, double v, string fn)
    {
        var d = DimsFrom(a.Where(x => !(x is Mat { IsChar: true })).ToArray(), 0, fn);
        var data = new double[Dm.Numel(d)];
        if (v != 0) Array.Fill(data, v);
        return new Mat(MClass.Double, d, data);
    }

    static Mat FilledCls(MValue[] a, double v, string fn)
    {
        var (args, cls) = SplitClass(a);
        if (args.Length >= 2 && args[^2] is Mat { IsChar: true }) args = args[..^2];
        var d = DimsFrom(args, 0, fn);
        var data = new double[Dm.Numel(d)];
        if (v != 0) Array.Fill(data, v);
        return new Mat(cls, d, data);
    }

    static Mat Random(Interp it, MValue[] a, string fn, bool normal)
    {
        var rng = it.Rng;
        a = a.Where(x => !(x is Mat { IsChar: true })).ToArray();
        var d = DimsFrom(a, 0, fn);
        var data = new double[Dm.Numel(d)];
        for (int i = 0; i < data.Length; i++)
        {
            if (!normal) data[i] = rng.NextDouble();
            else
            {
                double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
                data[i] = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }
        }
        return new Mat(MClass.Double, d, data);
    }

    static MValue ConvertTo(MValue v, MClass c)
    {
        if (v is Mat m)
        {
            if (m.Class == c) return m;
            if (c == MClass.Logical) return m.ConvertTo(c);
            return m.ConvertTo(c);
        }
        throw new MatException("MATLAB:invalidType", $"Conversion to {c.ToString().ToLowerInvariant()} from {v.ClassName} is not possible.");
    }

    public static int FirstNonSingleton(MValue v)
    {
        for (int i = 0; i < v.Dims.Length; i++) if (v.Dims[i] != 1) return i;
        return 0;
    }

    static MValue RepMat(MValue[] a)
    {
        var v = a[0];
        int[] reps;
        if (a.Length == 2)
        {
            var m = M(a[1]);
            reps = m.Numel == 1 ? new[] { (int)m.Re[0], (int)m.Re[0] } : m.Re.Select(x => (int)x).ToArray();
        }
        else reps = a.Skip(1).Select(x => I(x)).ToArray();
        reps = reps.Select(x => Math.Max(0, x)).ToArray();
        int k = Math.Max(v.Dims.Length, reps.Length);
        var sd = new int[k]; var rp = new int[k]; var nd = new int[k];
        for (int i = 0; i < k; i++)
        {
            sd[i] = i < v.Dims.Length ? v.Dims[i] : 1;
            rp[i] = i < reps.Length ? reps[i] : 1;
            nd[i] = sd[i] * rp[i];
        }
        int total = Dm.Numel(nd);
        var offs = new int[total];
        var stride = new int[k];
        int s = 1;
        for (int i = 0; i < k; i++) { stride[i] = s; s *= sd[i]; }
        var ctr = new int[k];
        for (int n = 0; n < total; n++)
        {
            int o = 0;
            for (int i = 0; i < k; i++) o += (ctr[i] % sd[i]) * stride[i];
            offs[n] = o;
            for (int i = 0; i < k; i++) { if (++ctr[i] < nd[i]) break; ctr[i] = 0; }
        }
        return v.Gather(offs, nd);
    }

    static MValue Reshape(MValue[] a)
    {
        var v = a[0];
        int n = v.Numel;
        int[] nd;
        if (a.Length == 2) nd = M(a[1]).Re.Select(x => (int)x).ToArray();
        else
        {
            nd = new int[a.Length - 1];
            int blank = -1, prod = 1;
            for (int i = 1; i < a.Length; i++)
            {
                if (a[i].Numel == 0) { if (blank >= 0) throw A.Err("reshape", "only one dimension can be []."); blank = i - 1; }
                else { nd[i - 1] = I(a[i]); prod *= nd[i - 1]; }
            }
            if (blank >= 0)
            {
                if (prod == 0 || n % prod != 0) throw new MatException("MATLAB:getReshapeDims:notDivisible", "Product of known dimensions, " + prod + ", must divide evenly into the number of elements in the array.");
                nd[blank] = n / prod;
            }
        }
        if (Dm.Numel(nd) != n)
            throw new MatException("MATLAB:getReshapeDims:notSameNumel", "Number of elements must not change. Use [] as one of the size inputs to automatically calculate the appropriate size for that dimension.");
        return v.Reshape(nd);
    }

    static MValue Permute(MValue v, int[] perm)
    {
        int k = Math.Max(perm.Length, v.Dims.Length);
        if (perm.Length < v.Dims.Length || perm.Distinct().Count() != perm.Length || perm.Any(p => p < 0 || p >= k))
            throw new MatException("MATLAB:permute:InvalidPermutation", "Permutation vector must be a valid permutation of the dimensions.");
        var sd = Enumerable.Range(0, k).Select(i => i < v.Dims.Length ? v.Dims[i] : 1).ToArray();
        var nd = perm.Select(p => sd[p]).ToArray();
        var sstride = new int[k];
        int s = 1;
        for (int i = 0; i < k; i++) { sstride[i] = s; s *= sd[i]; }
        int total = Dm.Numel(nd);
        var offs = new int[total];
        var ctr = new int[k];
        for (int n = 0; n < total; n++)
        {
            int o = 0;
            for (int i = 0; i < k; i++) o += ctr[i] * sstride[perm[i]];
            offs[n] = o;
            for (int i = 0; i < k; i++) { if (++ctr[i] < nd[i]) break; ctr[i] = 0; }
        }
        return v.Gather(offs, nd);
    }

    static MValue Flip(MValue v, int dim)
    {
        int k = Math.Max(v.Dims.Length, dim + 1);
        var d = Enumerable.Range(0, k).Select(i => i < v.Dims.Length ? v.Dims[i] : 1).ToArray();
        int total = v.Numel;
        var offs = new int[total];
        var stride = new int[k];
        int s = 1;
        for (int i = 0; i < k; i++) { stride[i] = s; s *= d[i]; }
        var ctr = new int[k];
        for (int n = 0; n < total; n++)
        {
            int o = 0;
            for (int i = 0; i < k; i++) o += (i == dim ? d[i] - 1 - ctr[i] : ctr[i]) * stride[i];
            offs[n] = o;
            for (int i = 0; i < k; i++) { if (++ctr[i] < d[i]) break; ctr[i] = 0; }
        }
        return v.Gather(offs, v.Dims);
    }

    static MValue CircShift(MValue v, int[] shifts)
    {
        int k = shifts.Length;
        var d = Enumerable.Range(0, k).Select(i => i < v.Dims.Length ? v.Dims[i] : 1).ToArray();
        int total = v.Numel;
        var offs = new int[total];
        var stride = new int[k];
        int s = 1;
        for (int i = 0; i < k; i++) { stride[i] = s; s *= d[i]; }
        var ctr = new int[k];
        for (int n = 0; n < total; n++)
        {
            int o = 0;
            for (int i = 0; i < k; i++) o += ((((ctr[i] - shifts[i]) % d[i]) + d[i]) % d[i]) * stride[i];
            offs[n] = o;
            for (int i = 0; i < k; i++) { if (++ctr[i] < d[i]) break; ctr[i] = 0; }
        }
        return v.Gather(offs, v.Dims);
    }

    static Mat Magic(int n)
    {
        if (n < 1) return Mat.Empty();
        if (n == 1) return Num(1);
        if (n == 2) return Mat.Matrix(2, 2, new double[] { 4, 3, 1, 2 });
        var M2 = new double[n, n];
        if (n % 2 == 1)
        {
            int i = 0, j = n / 2;
            for (int k = 1; k <= n * n; k++)
            {
                M2[i, j] = k;
                int ni = (i - 1 + n) % n, nj = (j + 1) % n;
                if (M2[ni, nj] != 0) { ni = (i + 1) % n; nj = j; }
                i = ni; j = nj;
            }
        }
        else if (n % 4 == 0)
        {
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double v = i * n + j + 1;
                    bool keep = ((i % 4 == 0 || i % 4 == 3) && (j % 4 == 0 || j % 4 == 3)) || ((i % 4 == 1 || i % 4 == 2) && (j % 4 == 1 || j % 4 == 2));
                    M2[i, j] = keep ? n * n + 1 - v : v;
                }
        }
        else
        {
            int h = n / 2;
            var sub = Magic(h);
            int kk = (n - 2) / 4;
            for (int i = 0; i < h; i++)
                for (int j = 0; j < h; j++)
                {
                    double v = sub.Re[j * h + i];
                    M2[i, j] = v; M2[i + h, j + h] = v + h * h; M2[i, j + h] = v + 2 * h * h; M2[i + h, j] = v + 3 * h * h;
                }
            for (int i = 0; i < h; i++)
            {
                var cols = new List<int>();
                for (int j = 0; j < kk; j++) cols.Add(j);
                for (int j = n - kk + 1; j < n; j++) cols.Add(j);
                if (i == h / 2) { cols.Remove(0); cols.Add(kk); }
                foreach (int j in cols) (M2[i, j], M2[i + h, j]) = (M2[i + h, j], M2[i, j]);
            }
        }
        var d = new double[n * n];
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) d[j * n + i] = M2[i, j];
        return Mat.Matrix(n, n, d);
    }

    static Mat Diag(Mat m, int k)
    {
        if (m.Dims.Length == 2 && (m.Dims[0] == 1 || m.Dims[1] == 1))
        {
            int n = m.Numel + Math.Abs(k);
            var d = new double[n * n];
            for (int i = 0; i < m.Numel; i++)
            {
                int r = k >= 0 ? i : i - k, c = k >= 0 ? i + k : i;
                d[c * n + r] = m.Re[i];
            }
            return Mat.Matrix(n, n, d);
        }
        int rows = m.Dims[0], cols = m.Dims[1];
        var list = new List<double>();
        for (int i = 0; i < rows; i++)
        {
            int c = i + k;
            if (c >= 0 && c < cols) list.Add(m.Re[c * rows + i]);
        }
        return Mat.Col(list.ToArray());
    }

    static Mat Tri(Mat m, int k, bool lower)
    {
        int rows = m.Dims[0], cols = m.Dims[1];
        var d = new double[m.Re.Length];
        for (int j = 0; j < cols; j++)
            for (int i = 0; i < rows; i++)
                if (lower ? j - i <= k : j - i >= k) d[j * rows + i] = m.Re[j * rows + i];
        return new Mat(m.Class, m.Dims, d);
    }

    public static bool Equal(MValue a, MValue b)
    {
        if (a is Mat x && b is Mat y)
        {
            if (!Dm.Eq(x.Dims, y.Dims)) return false;
            for (int i = 0; i < x.Re.Length; i++)
            {
                if (x.Re[i] != y.Re[i]) return false;
                double xi = x.Im?[i] ?? 0, yi = y.Im?[i] ?? 0;
                if (xi != yi) return false;
            }
            return true;
        }
        if (a is MCell c && b is MCell d)
            return Dm.Eq(c.Dims, d.Dims) && c.Data.Zip(d.Data).All(p => Equal(p.First, p.Second));
        if (a is MStruct s && b is MStruct t)
        {
            if (!Dm.Eq(s.Dims, t.Dims) || s.Names.Count != t.Names.Count) return false;
            foreach (var n in s.Names)
            {
                if (!t.Has(n)) return false;
                for (int i = 0; i < s.Vals[n].Length; i++) if (!Equal(s.Vals[n][i], t.Vals[n][i])) return false;
            }
            return true;
        }
        if (a is MFunc f && b is MFunc g) return ReferenceEquals(f, g) || (f.Name != null && f.Name == g.Name);
        return false;
    }
}


