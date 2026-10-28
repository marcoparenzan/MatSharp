using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Cell arrays, structs, and the function-mapping family (cellfun, arrayfun, structfun).</summary>
public static class CellStructFns
{
    static MValue Elem(MValue v, int i)
    {
        switch (v)
        {
            case MCell c: return c.Data[i];
            case Mat m: return new Mat(m.Class, Mat.D11, new[] { m.Re[i] }, m.Im != null ? new[] { m.Im[i] } : null);
            default: return v.Gather(new[] { i }, Mat.D11);
        }
    }

    static (MValue[] data, bool uniform, MValue? handler) ParseMapArgs(MValue[] a, string fn)
    {
        bool uniform = true;
        MValue? handler = null;
        var data = new List<MValue>();
        for (int i = 1; i < a.Length; i++)
        {
            if (IsStr(a[i]) && i + 1 < a.Length)
            {
                string o = S(a[i]);
                if (o.Equals("UniformOutput", StringComparison.OrdinalIgnoreCase)) { uniform = Truth(a[i + 1]); i++; continue; }
                if (o.Equals("ErrorHandler", StringComparison.OrdinalIgnoreCase)) { handler = a[i + 1]; i++; continue; }
            }
            data.Add(a[i]);
        }
        if (data.Count == 0) throw new MatException("MATLAB:minrhs", $"Not enough input arguments for {fn}.");
        return (data.ToArray(), uniform, handler);
    }

    static MValue[] FunMap(Interp it, MValue[] a, int nout, bool isCell)
    {
        string fname = isCell ? "cellfun" : "arrayfun";
        MValue fn = a[0];
        var (data, uniform, handler) = ParseMapArgs(a, fname);
        if (isCell)
            foreach (var d in data)
                if (d is not MCell) throw new MatException("MATLAB:cellfun:NotACell", "cellfun: C must be a cell array.");
        int n = data[0].Numel;
        var dims = data[0].Dims;
        foreach (var d in data)
            if (d.Numel != n) throw new MatException("MATLAB:cellfun:SizeMismatch", $"{fname}: all the input arguments must have the same size and shape (arg 1 and arg 2).");

        int k = Math.Max(nout, 1);
        var results = new MValue[k][];
        for (int q = 0; q < k; q++) results[q] = new MValue[n];
        bool anyOutput = false;

        for (int i = 0; i < n; i++)
        {
            var args = data.Select(d => Elem(d, i)).ToArray();
            MValue[] res;
            try { res = it.Call(fn, args, nout); }
            catch (MatException ex) when (handler != null)
            {
                var es = new MStruct();
                es.Set("message", Mat.Str(ex.Message)); es.Set("identifier", Mat.Str(ex.Identifier)); es.Set("index", Num(i + 1));
                res = it.Call(handler, new MValue[] { es }.Concat(args).ToArray(), nout);
            }
            if (res.Length == 0 && nout == 0) continue;
            if (res.Length < k) throw new MatException("MATLAB:cellfun:NotEnoughOutputs", $"{fname}: function returned fewer than nargout values.");
            anyOutput = true;
            for (int q = 0; q < k; q++) results[q][i] = res[q];
        }
        if (nout == 0 && !anyOutput) return None;

        var outs = new MValue[k];
        for (int q = 0; q < k; q++)
        {
            if (!uniform)
            {
                foreach (var x in results[q]) MValue.Bind(x);
                outs[q] = new MCell(dims, results[q]);
                continue;
            }
            if (n == 0) { outs[q] = new Mat(MClass.Double, dims, Array.Empty<double>()); continue; }
            var re = new double[n];
            double[]? im = null;
            MClass cls = MClass.Double;
            for (int i = 0; i < n; i++)
            {
                if (results[q][i] is not Mat { Numel: 1 } m)
                    throw new MatException("MATLAB:cellfun:NotAScalar", $"{fname}: all values must be scalars when UniformOutput = true; use the 'UniformOutput', false option.");
                if (i == 0) cls = m.Class;
                re[i] = m.Re[0];
                if (m.Im != null) { im ??= new double[n]; im[i] = m.Im[0]; }
            }
            outs[q] = new Mat(cls, dims, re, im);
        }
        return outs;
    }

    static MValue[] StructFun(Interp it, MValue[] a, int nout)
    {
        var (data, uniform, _) = ParseMapArgs(a, "structfun");
        var s = (MStruct)data[0];
        var res = s.Names.Select(n => it.Call(a[0], new[] { s.Get(n) }, Math.Max(nout, 1))[0]).ToArray();
        if (uniform) return One(Mat.Col(res.Select(x => ((Mat)x).Re[0]).ToArray()));
        var o = new MStruct();
        for (int i = 0; i < res.Length; i++) o.Set(s.Names[i], res[i]);
        return One(o);
    }

    static MValue MakeStruct(MValue[] a)
    {
        if (a.Length == 0) return new MStruct();
        if (a.Length % 2 != 0) throw new MatException("MATLAB:struct:invalidArguments", "Additional arguments must occur as \"field\", VALUE pairs.");
        // size is set by the first non-scalar cell value
        int[]? dims = null;
        for (int i = 1; i < a.Length; i += 2)
            if (a[i] is MCell c && c.Numel != 1) { dims = c.Dims; break; }
        var s = new MStruct(dims ?? new[] { 1, 1 });
        for (int i = 0; i < a.Length; i += 2)
        {
            string name = S(a[i], "struct");
            s.AddField(name);
            for (int e = 0; e < s.Numel; e++)
            {
                MValue v = a[i + 1] is MCell c ? (c.Numel == 1 ? c.Data[0] : c.Data[e]) : a[i + 1];
                MValue.Bind(v);
                s.Vals[name][e] = v;
            }
        }
        return s;
    }

    public static void Register(Reg r)
    {
        r.N("cellfun", (it, a, n) => FunMap(it, a, n, true));
        r.N("arrayfun", (it, a, n) => FunMap(it, a, n, false));
        r.N("structfun", (it, a, n) => StructFun(it, a, n));
        r.F("struct", MakeStruct);
        r.F("fieldnames", a =>
        {
            if (a[0] is not MStruct s) throw new MatException("MATLAB:fieldnames:InvalidInput", "Argument must be a struct.");
            var items = s.Names.Select(n => (MValue)Mat.Str(n)).ToArray();
            foreach (var x in items) MValue.Bind(x);
            return new MCell(new[] { items.Length, 1 }, items);
        });
        r.F("numfields", a => Num(a[0] is MStruct s ? s.Names.Count : 0));
        r.F("isfield", a =>
        {
            if (a[0] is not MStruct s) return a[1] is MCell cc ? new Mat(MClass.Logical, cc.Dims, new double[cc.Numel]) : Bool(false);
            if (a[1] is MCell c) return new Mat(MClass.Logical, c.Dims, c.Data.Select(e => e is Mat { IsChar: true } m && s.Has(m.AsString()) ? 1.0 : 0.0).ToArray());
            return Bool(IsStr(a[1]) && s.Has(S(a[1])));
        });
        r.F("rmfield", a =>
        {
            var s = (MStruct)((MStruct)a[0]).Clone();
            foreach (var n in CellStrings(a[1], "rmfield"))
            {
                if (!s.Has(n)) throw new MatException("MATLAB:rmfield:InvalidFieldname", $"Invalid field name: '{n}'.");
                s.Remove(n);
            }
            return s;
        });
        r.F("setfield", a =>
        {
            var s = (MStruct)((MStruct)a[0]).Clone();
            s.Set(S(a[1]), a[2]);
            return s;
        });
        r.F("getfield", a => ((MStruct)a[0]).Get(S(a[1])));
        r.F("struct2cell", a =>
        {
            var s = (MStruct)a[0];
            var items = s.Names.Select(n => s.Get(n)).ToArray();
            foreach (var x in items) MValue.Bind(x);
            return new MCell(new[] { items.Length, 1 }, items);
        });
        r.F("cell2struct", a =>
        {
            var c = (MCell)a[0];
            var names = CellStrings(a[1], "cell2struct").ToArray();
            var s = new MStruct();
            for (int i = 0; i < names.Length; i++) s.Set(names[i], c.Data[i]);
            return s;
        });
        r.F("num2cell", a =>
        {
            var m = M(a[0]);
            var items = Enumerable.Range(0, m.Numel).Select(i => Elem(m, i)).ToArray();
            foreach (var x in items) MValue.Bind(x);
            return new MCell(m.Dims, items);
        });
        r.F("cell2mat", a =>
        {
            if (a[0] is not MCell c) throw new MatException("MATLAB:cell2mat:WrongInput", "cell2mat: C must be a cell array.");
            if (c.Numel == 0) return Mat.Empty();
            int rows = c.Rows, cols = c.Cols;
            var rowVals = new List<MValue>();
            for (int i = 0; i < rows; i++)
            {
                var items = new List<MValue>();
                for (int j = 0; j < cols; j++) items.Add(c.Data[j * rows + i]);
                rowVals.Add(Ops.HorzCat(items));
            }
            return Ops.VertCat(rowVals);
        });
        r.N("deal", (it, a, n) =>
        {
            int k = Math.Max(n, 1);
            if (a.Length == 1) return Enumerable.Repeat(a[0], k).ToArray();
            if (a.Length != k) throw new MatException("MATLAB:deal:narginNargoutMismatch", "deal: nargin > 1 and nargin != nargout");
            return a;
        });
    }
}

