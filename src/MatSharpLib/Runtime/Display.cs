using System.Globalization;
using System.Text;

namespace MatSharpLib.Runtime;

/// <summary>Renders values the way the command window does (<c>x = …</c> for unterminated statements, and <c>disp</c>).</summary>
public static class Display
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"format long" switches this to 15 decimals.</summary>
    public static bool LongFormat;
    [ThreadStatic]
    internal static Func<bool>? FormatProvider;
    static bool CurrentLongFormat => FormatProvider?.Invoke() ?? LongFormat;
    static int Dec => CurrentLongFormat ? 15 : 4;

    public static string Show(string name, MValue v)
    {
        var sb = new StringBuilder();
        switch (v)
        {
            case Mat m: ShowMat(sb, name, m); break;
            case MCell c:
                if (c.Numel == 0) { sb.Append($"{name} =\n\n  {Dm.Str(c.Dims)} empty cell array\n\n"); break; }
                sb.Append($"{name} =\n\n  {Dm.Str(c.Dims)} cell array\n\n");
                CellBody(sb, c, "    ");
                sb.Append('\n');
                break;
            case MStruct s:
                if (s.Numel == 1)
                {
                    sb.Append($"{name} = \n\n  struct with fields:\n\n");
                    StructFields(sb, s, "    ");
                    sb.Append('\n');
                }
                else
                {
                    sb.Append($"{name} = \n\n  {Dm.Str(s.Dims)} struct array with fields:\n\n");
                    foreach (var n in s.Names) sb.Append("    ").Append(n).Append('\n');
                    sb.Append('\n');
                }
                break;
            case MFunc f: sb.Append($"{name} =\n\n  function_handle with value:\n\n    {FuncText(f)}\n\n"); break;
            default: sb.Append($"{name} = <{v.ClassName}>\n"); break;
        }
        return sb.ToString();
    }

    public static string FuncText(MFunc f) => f.Anon != null ? (f.Text ?? "@(...) ...") : "@" + f.Name;

    static void ShowMat(StringBuilder sb, string name, Mat m)
    {
        if (m.Numel == 0)
        {
            if (m.Dims.Length == 2 && m.Dims[0] == 0 && m.Dims[1] == 0 && !m.IsChar) sb.Append($"{name} =\n\n     []\n\n");
            else if (m.IsChar && m.Dims[0] == 0 && m.Dims[1] == 0) sb.Append($"{name} = ''\n");
            else sb.Append($"{name} =\n\n  {Dm.Str(m.Dims)} empty {m.ClassName} {(m.IsChar ? "array" : "matrix")}\n\n");
            return;
        }
        if (m.IsChar)
        {
            if (m.Dims.Length == 2 && m.Dims[0] == 1) { sb.Append($"{name} = '{m.AsString()}'\n"); return; }
            sb.Append($"{name} =\n\n  {Dm.Str(m.Dims)} char array\n");
            foreach (var r in m.CharRowsList()) sb.Append("    '").Append(r).Append("'\n");
            sb.Append('\n');
            return;
        }
        if (m.Numel == 1) { sb.Append($"{name} = {ScalarText(m)}\n"); return; }
        sb.Append($"{name} =\n\n");
        if (m.Dims.Length > 2) NdSlices(sb, m); else Rows(sb, m);
        sb.Append('\n');
    }

    static void NdSlices(StringBuilder sb, Mat m)
    {
        int r = m.Dims[0], c = m.Dims[1], page = r * c;
        int pages = m.Numel / page;
        var sub = new int[m.Dims.Length - 2];
        for (int p = 0; p < pages; p++)
        {
            sb.Append("(:,:,").Append(string.Join(",", sub.Select(x => x + 1))).Append(") =\n\n");
            var offs = Enumerable.Range(p * page, page).ToArray();
            Rows(sb, (Mat)m.Gather(offs, new[] { r, c }));
            sb.Append('\n');
            for (int d = 0; d < sub.Length; d++) { if (++sub[d] < m.Dims[d + 2]) break; sub[d] = 0; }
        }
    }

    public static string ScalarText(Mat m)
    {
        double re = m.Re[0];
        if (m.Im != null)
        {
            double im = m.Im[0];
            string a = m.IsInteger ? Num(re, m.Class) : FixedOrE(re);
            string b = m.IsInteger ? Num(Math.Abs(im), m.Class) : FixedOrE(Math.Abs(im));
            return $"{a} {(im < 0 || (im == 0 && double.IsNegative(im)) ? "-" : "+")} {b}i";
        }
        return Num(re, m.Class);
    }

    static string Num(double v, MClass c)
    {
        if (double.IsNaN(v)) return "NaN";
        if (double.IsInfinity(v)) return v > 0 ? "Inf" : "-Inf";
        if (c is MClass.Logical or MClass.Char || (c >= MClass.Int8 && c <= MClass.UInt64)) return v.ToString("0", Inv);
        if (v == Math.Floor(v) && Math.Abs(v) < 1e10) return v.ToString("0", Inv);
        return FixedOrE(v);
    }

    static string FixedOrE(double v)
    {
        if (double.IsNaN(v)) return "NaN";
        if (double.IsInfinity(v)) return v > 0 ? "Inf" : "-Inf";
        double a = Math.Abs(v);
        if (CurrentLongFormat) return a >= 1e5 || (a < 1e-4 && a > 0) ? Printf.FormatE(v, 15) : v.ToString("F" + (a >= 10 ? 14 - (int)Math.Floor(Math.Log10(a)) : 15), Inv);
        if (a >= 1e5 || (a < 1e-3 && a > 0)) return Printf.FormatE(v, 4);
        if (a >= 1000) return Printf.FormatE(v, 4);
        return v.ToString("F4", Inv);
    }

    static void Rows(StringBuilder sb, Mat m)
    {
        int r = m.Rows, c = m.Cols;
        bool cx = m.Im != null;
        bool allInt = !cx && m.Re.All(x => double.IsNaN(x) || double.IsInfinity(x) || x == Math.Floor(x)) || m.IsInteger || m.IsLogical;
        string[] cells = new string[m.Numel];
        int width;
        string? header = null;

        if (cx)
        {
            var parts = new string[m.Numel];
            bool ints = m.IsInteger;
            for (int i = 0; i < parts.Length; i++)
            {
                string a = ints ? m.Re[i].ToString("0", Inv) : FixedNum(m.Re[i], 1);
                string b = ints ? Math.Abs(m.Im![i]).ToString("0", Inv) : FixedNum(Math.Abs(m.Im![i]), 1);
                parts[i] = $"{a} {(m.Im[i] < 0 ? "-" : "+")} {b}i";
            }
            width = parts.Max(p => p.Length) + 3;
            cells = parts;
        }
        else if (allInt)
        {
            int digits = 1;
            bool neg = false;
            foreach (var x in m.Re)
            {
                if (double.IsNaN(x) || double.IsInfinity(x)) { digits = Math.Max(digits, 3); neg |= x < 0; continue; }
                digits = Math.Max(digits, Math.Abs(x).ToString("0", Inv).Length);
                if (x < 0) neg = true;
            }
            width = Math.Max(6, digits + 3 + (neg ? 1 : 0));
            if (m.IsInteger || m.IsLogical) width = digits + (neg ? 1 : 0) + 2;
            for (int i = 0; i < cells.Length; i++) cells[i] = Num(m.Re[i], MClass.Logical);
            if (!(m.IsInteger || m.IsLogical)) for (int i = 0; i < cells.Length; i++) cells[i] = double.IsNaN(m.Re[i]) ? "NaN" : double.IsInfinity(m.Re[i]) ? (m.Re[i] > 0 ? "Inf" : "-Inf") : m.Re[i].ToString("0", Inv);
        }
        else
        {
            double max = 0, minNz = double.MaxValue;
            foreach (var x in m.Re)
            {
                if (double.IsNaN(x) || double.IsInfinity(x)) continue;
                double a = Math.Abs(x);
                if (a > max) max = a;
                if (a > 0 && a < minNz) minNz = a;
            }
            double scale = 1;
            if (!CurrentLongFormat && max >= 1000 || (max > 0 && max < 0.001 && !CurrentLongFormat))
            {
                scale = Math.Pow(10, Math.Floor(Math.Log10(max)));
                header = $"   {Printf.FormatE(scale, 1)} *\n\n";
            }
            int dec = Dec;
            for (int i = 0; i < cells.Length; i++)
            {
                double x = m.Re[i] / scale;
                cells[i] = double.IsNaN(x) ? "NaN" : double.IsInfinity(x) ? (x > 0 ? "Inf" : "-Inf") : x.ToString("F" + dec, Inv);
            }
            width = CurrentLongFormat ? cells.Max(s => s.Length) + 3 : 10;
            width = Math.Max(width, cells.Max(s => s.Length) + 2);
        }

        if (header != null) sb.Append(header);
        int perChunk = Math.Max(1, 80 / width);
        for (int c0 = 0; c0 < c; c0 += perChunk)
        {
            int c1 = Math.Min(c, c0 + perChunk);
            if (c > perChunk)
                sb.Append(c1 - c0 == 1 ? $" Column {c0 + 1}\n\n" : $" Columns {c0 + 1} through {c1}\n\n");
            for (int i = 0; i < r; i++)
            {
                for (int j = c0; j < c1; j++) sb.Append(cells[j * r + i].PadLeft(width));
                sb.Append('\n');
            }
            if (c1 < c) sb.Append('\n');
        }
    }

    static string FixedNum(double v, int _) => double.IsNaN(v) ? "NaN" : double.IsInfinity(v) ? (v > 0 ? "Inf" : "-Inf") : v.ToString("F4", Inv);

    // ---- cell / struct bodies ----
    static void CellBody(StringBuilder sb, MCell c, string indent)
    {
        int r = c.Rows, cols = c.Cols;
        for (int i = 0; i < r; i++)
        {
            for (int j = 0; j < cols; j++)
            {
                var e = c.Data[j * r + i];
                sb.Append(indent).Append('{').Append(i + 1).Append(',').Append(j + 1).Append("} = ");
                sb.Append(Inline(e));
                sb.Append('\n');
            }
        }
    }

    /// <summary>One-line summary of a value (used inside cells and structs).</summary>
    public static string Inline(MValue e)
    {
        switch (e)
        {
            case Mat m when m.IsChar && m.Dims[0] <= 1: return "'" + m.AsString() + "'";
            case Mat m when m.Numel == 0: return $"[{Dm.Str(m.Dims)} {m.ClassName}]";
            case Mat m when m.Numel == 1: return ScalarText(m);
            case Mat m when m.Dims.Length == 2 && m.Dims[0] == 1 && m.Numel <= 10 && m.Im == null:
                return "[" + string.Join(" ", m.Re.Select(x => Num(x, m.Class))) + "]";
            case Mat m: return $"[{Dm.Str(m.Dims)} {m.ClassName}]";
            case MCell c: return $"{{{Dm.Str(c.Dims)} cell}}";
            case MStruct s: return $"[{Dm.Str(s.Dims)} struct]";
            case MFunc f: return FuncText(f);
        }
        return "<" + e.ClassName + ">";
    }

    static void StructFields(StringBuilder sb, MStruct s, string indent)
    {
        foreach (var n in s.Names)
        {
            var v = s.Vals[n][0];
            if (v is MStruct inner && inner.Numel == 1)
            {
                sb.Append(indent).Append(n).Append(":\n\n");
                sb.Append(indent).Append("  struct with fields:\n\n");
                StructFields(sb, inner, indent + "    ");
                sb.Append('\n');
            }
            else sb.Append(indent).Append(n).Append(": ").Append(Inline(v)).Append('\n');
        }
    }

    // ---- disp ----
    public static string Disp(MValue v)
    {
        var sb = new StringBuilder();
        switch (v)
        {
            case Mat m when m.IsChar:
                if (m.Dims[0] <= 1 && m.Dims.Length == 2) sb.Append(m.AsString()).Append('\n');
                else foreach (var r in m.CharRowsList()) sb.Append(r).Append('\n');
                break;
            case Mat m when m.Numel == 0:
                if (m.Dims[0] == 0 && m.Dims[1] == 0 && m.Dims.Length == 2) sb.Append("");
                else sb.Append($"  {Dm.Str(m.Dims)} empty {m.ClassName} matrix\n");
                break;
            case Mat m when m.Numel == 1: sb.Append(ScalarText(m)).Append('\n'); break;
            case Mat m: if (m.Dims.Length > 2) NdSlices(sb, m); else Rows(sb, m); break;
            case MCell c:
                if (c.Numel == 0) sb.Append($"  {{}}({Dm.Str(c.Dims)})\n");
                else { sb.Append("  {\n"); CellBody(sb, c, "    "); sb.Append("  }\n"); }
                break;
            case MStruct s:
                if (s.Numel == 1) StructFields(sb, s, "    ");
                else { sb.Append($"  {Dm.Str(s.Dims)} struct array with fields:\n\n"); foreach (var n in s.Names) sb.Append("    ").Append(n).Append('\n'); }
                break;
            case MFunc f: sb.Append(FuncText(f)).Append('\n'); break;
        }
        return sb.ToString();
    }
}

