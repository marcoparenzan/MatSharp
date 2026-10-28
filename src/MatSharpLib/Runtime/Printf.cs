using System.Globalization;
using System.Text;

namespace MatSharpLib.Runtime;

/// <summary>C-style number formatting and the MATLAB sprintf engine (format recycling over all arguments).</summary>
public static class Printf
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Unescape(string f)
    {
        if (f.IndexOf('\\') < 0) return f;
        var sb = new StringBuilder(f.Length);
        for (int i = 0; i < f.Length; i++)
        {
            char c = f[i];
            if (c != '\\' || i + 1 >= f.Length) { sb.Append(c); continue; }
            char e = f[++i];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case 'a': sb.Append('\a'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'v': sb.Append('\v'); break;
                case '\\': sb.Append('\\'); break;
                case '"': sb.Append('"'); break;
                case '\'': sb.Append('\''); break;
                case 'x':
                {
                    int j = i + 1, v = 0, n = 0;
                    while (j < f.Length && n < 2 && Uri.IsHexDigit(f[j])) { v = v * 16 + Convert.ToInt32(f[j].ToString(), 16); j++; n++; }
                    if (n == 0) sb.Append("\\x"); else { sb.Append((char)v); i = j - 1; }
                    break;
                }
                default:
                    if (e >= '0' && e <= '7')
                    {
                        int j = i, v = 0, n = 0;
                        while (j < f.Length && n < 3 && f[j] >= '0' && f[j] <= '7') { v = v * 8 + (f[j] - '0'); j++; n++; }
                        sb.Append((char)v); i = j - 1;
                    }
                    else sb.Append('\\').Append(e);
                    break;
            }
        }
        return sb.ToString();
    }

    // ---- number → text, C semantics ----
    public static string FormatE(double v, int prec, bool upper = false)
    {
        string f = "0." + new string('0', prec) + "e+00";
        if (prec == 0) f = "0e+00";
        string s = v.ToString(f, Inv);
        return upper ? s.ToUpperInvariant() : s;
    }

    public static string FormatG(double v, int prec, bool alt = false, bool upper = false)
    {
        if (prec == 0) prec = 1;
        if (v == 0) return alt ? "0." + new string('0', prec - 1) : "0";
        string e = v.ToString("e" + (prec - 1), Inv);
        int idx = e.IndexOf('e');
        int x = int.Parse(e[(idx + 1)..], Inv);
        string r;
        if (x < -4 || x >= prec)
        {
            string mant = e[..idx];
            if (!alt && mant.Contains('.')) mant = mant.TrimEnd('0').TrimEnd('.');
            r = mant + "e" + (x < 0 ? "-" : "+") + Math.Abs(x).ToString("00", Inv);
        }
        else
        {
            r = v.ToString("F" + Math.Max(0, prec - 1 - x), Inv);
            if (!alt && r.Contains('.')) r = r.TrimEnd('0').TrimEnd('.');
        }
        return upper ? r.ToUpperInvariant() : r;
    }

    static string NonFinite(double v) => double.IsNaN(v) ? "NaN" : v > 0 ? "Inf" : "-Inf";

    sealed class Spec
    {
        public bool Minus, Plus, Space, Zero, Alt;
        public int Width = -1, Prec = -1;
        public char Conv;
        public bool StarWidth, StarPrec;
    }

    static string Pad(string s, Spec sp, bool numeric)
    {
        if (sp.Width < 0 || s.Length >= sp.Width) return s;
        if (sp.Minus) return s.PadRight(sp.Width);
        if (sp.Zero && numeric && !s.Contains("Inf") && !s.Contains("NaN"))
        {
            int signLen = s.Length > 0 && (s[0] == '-' || s[0] == '+' || s[0] == ' ') ? 1 : 0;
            return s[..signLen] + new string('0', sp.Width - s.Length) + s[signLen..];
        }
        return s.PadLeft(sp.Width);
    }

    static string Sign(string s, double v, Spec sp)
    {
        if (v >= 0 || double.IsNaN(v)) { if (sp.Plus) return "+" + s; if (sp.Space) return " " + s; }
        return s;
    }

    static string FormatNum(Spec sp, double v)
    {
        char c = sp.Conv;
        if (double.IsNaN(v) || double.IsInfinity(v))
        {
            var sp2 = new Spec { Minus = sp.Minus, Width = sp.Width, Conv = 's', Plus = sp.Plus };
            string t = NonFinite(v);
            if (sp.Plus && v > 0) t = "+" + t;
            return Pad(t, sp2, false);
        }
        string s;
        switch (c)
        {
            case 'd': case 'i': case 'u':
                if (v == Math.Floor(v))
                {
                    s = Math.Abs(v) < 1e15 ? ((long)v).ToString(Inv) : v.ToString("F0", Inv);
                    if (sp.Prec >= 0)
                    {
                        bool neg = s.StartsWith('-');
                        string digits = neg ? s[1..] : s;
                        digits = digits.PadLeft(sp.Prec, '0');
                        s = (neg ? "-" : "") + digits;
                    }
                    break;
                }
                // a non-integer value under an integer conversion switches to a floating conversion
                s = sp.Prec >= 0 ? FormatG(v, sp.Prec) : FormatShortest(v);
                break;
            case 'f': case 'F': s = v.ToString("F" + (sp.Prec < 0 ? 6 : sp.Prec), Inv); if (sp.Alt && sp.Prec == 0) s += "."; break;
            case 'e': case 'E': s = FormatE(v, sp.Prec < 0 ? 6 : sp.Prec, c == 'E'); break;
            case 'g': case 'G': s = FormatG(v, sp.Prec < 0 ? 6 : sp.Prec, sp.Alt, c == 'G'); break;
            case 'x': s = ((long)v).ToString("x", Inv); if (sp.Alt) s = "0x" + s; break;
            case 'X': s = ((long)v).ToString("X", Inv); if (sp.Alt) s = "0X" + s; break;
            case 'o': s = Convert.ToString((long)v, 8); if (sp.Alt) s = "0" + s; break;
            default: s = FormatG(v, 6); break;
        }
        if (s.Length > 0 && s[0] != '-') s = Sign(s, v, sp);
        return Pad(s, sp, true);
    }

    /// <summary>Shortest representation used when %d meets a non-integer: MATLAB prints e.g. 1.5 as 1.5, 1e10+0.5 in exponent form.</summary>
    static string FormatShortest(double v)
    {
        string s = FormatE(v, 6);
        // MATLAB switches %d to %f/%e: use %f when it is exact enough, otherwise %e
        string g = FormatG(v, 17);
        double back;
        if (double.TryParse(FormatG(v, 6), NumberStyles.Float, Inv, out back) && back == v) return FormatG(v, 6);
        return g.Length < s.Length ? g : s;
    }

    sealed class Atom
    {
        public double Num;
        public string? Str;
    }

    static List<Atom> Flatten(IReadOnlyList<MValue> args)
    {
        var list = new List<Atom>();
        foreach (var a in args)
        {
            if (a is Mat m)
            {
                if (m.IsChar) list.Add(new Atom { Str = m.AsString() });
                else foreach (var x in m.Re) list.Add(new Atom { Num = x });
            }
            else if (a is MCell c)
            {
                foreach (var e in c.Data)
                    if (e is Mat em)
                    {
                        if (em.IsChar) list.Add(new Atom { Str = em.AsString() });
                        else foreach (var x in em.Re) list.Add(new Atom { Num = x });
                    }
                    else throw new MatException("MATLAB:sprintf:invalidInputType", "Wrong type argument 'cell array'.");
            }
            else if (a is MFunc || a is MStruct)
                throw new MatException("MATLAB:sprintf:invalidInputType", $"Wrong type argument '{(a is MStruct ? "struct" : "function handle")}'.");
        }
        return list;
    }

    public static string Format(string fmt, IReadOnlyList<MValue> args)
    {
        fmt = Unescape(fmt);
        var atoms = Flatten(args);
        var q = new LinkedList<Atom>(atoms);
        var sb = new StringBuilder();
        bool hasArgs = args.Count > 0;

        // parse the format once into literal / directive pieces
        var pieces = new List<(string? lit, Spec? spec)>();
        var lit = new StringBuilder();
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c != '%') { lit.Append(c); continue; }
            if (i + 1 < fmt.Length && fmt[i + 1] == '%') { lit.Append('%'); i++; continue; }
            int j = i + 1;
            var sp = new Spec();
            for (; j < fmt.Length; j++)
            {
                char f = fmt[j];
                if (f == '-') sp.Minus = true; else if (f == '+') sp.Plus = true; else if (f == ' ') sp.Space = true;
                else if (f == '0') sp.Zero = true; else if (f == '#') sp.Alt = true; else break;
            }
            if (j < fmt.Length && fmt[j] == '*') { sp.StarWidth = true; j++; }
            else { int st = j; while (j < fmt.Length && char.IsDigit(fmt[j])) j++; if (j > st) sp.Width = int.Parse(fmt[st..j], Inv); }
            if (j < fmt.Length && fmt[j] == '.')
            {
                j++;
                if (j < fmt.Length && fmt[j] == '*') { sp.StarPrec = true; j++; }
                else { int st = j; while (j < fmt.Length && char.IsDigit(fmt[j])) j++; sp.Prec = j > st ? int.Parse(fmt[st..j], Inv) : 0; }
            }
            while (j < fmt.Length && (fmt[j] == 'l' || fmt[j] == 'h')) j++;
            if (j >= fmt.Length) { lit.Append(fmt[i..]); i = fmt.Length; break; }
            sp.Conv = fmt[j];
            if (lit.Length > 0) { pieces.Add((lit.ToString(), null)); lit.Clear(); }
            pieces.Add((null, sp));
            i = j;
        }
        if (lit.Length > 0) pieces.Add((lit.ToString(), null));

        int directives = pieces.Count(p => p.spec != null);
        if (directives == 0) return string.Concat(pieces.Select(p => p.lit));

        while (true)
        {
            foreach (var (l, spec) in pieces)
            {
                if (l != null) { sb.Append(l); continue; }
                var sp = spec!;
                if (hasArgs && q.Count == 0)
                {
                    return sb.ToString();
                }
                if (sp.StarWidth) { if (q.Count > 0) { sp.Width = (int)q.First!.Value.Num; q.RemoveFirst(); } }
                if (sp.StarPrec) { if (q.Count > 0) { sp.Prec = (int)q.First!.Value.Num; q.RemoveFirst(); } }
                if (q.Count == 0) { sb.Append(Pad("", sp, false)); continue; }   // no data at all: empty conversion
                var at = q.First!.Value;
                char conv = sp.Conv;

                if (conv is 's' or 'c')
                {
                    q.RemoveFirst();
                    string text;
                    if (at.Str != null)
                    {
                        text = conv == 'c' && at.Str.Length > 1 ? at.Str : at.Str;
                        if (conv == 'c' && at.Str.Length > 1)
                        {
                            // %c consumes one character at a time
                            q.AddFirst(new Atom { Str = at.Str[1..] });
                            text = at.Str[..1];
                        }
                        if (sp.Prec >= 0 && conv == 's' && text.Length > sp.Prec) text = text[..sp.Prec];
                    }
                    else if (at.Num == Math.Floor(at.Num) && at.Num >= 0 && at.Num < 0x110000 && !(conv == 's' && at.Num > 0xFFFF))
                        text = ((char)(int)at.Num).ToString();
                    else
                        text = sp.Prec >= 0 ? FormatG(at.Num, sp.Prec) : FormatShortest(at.Num);
                    sb.Append(Pad(text, sp, false));
                    continue;
                }

                if (at.Str != null)
                {
                    // a string meeting a numeric conversion is consumed character by character
                    q.RemoveFirst();
                    for (int k = at.Str.Length - 1; k >= 0; k--) q.AddFirst(new Atom { Num = at.Str[k] });
                    if (at.Str.Length == 0) { sb.Append(Pad("", sp, false)); continue; }
                    at = q.First!.Value;
                }
                q.RemoveFirst();
                sb.Append(FormatNum(sp, at.Num));
            }
            if (q.Count == 0) break;
        }
        return sb.ToString();
    }
}
