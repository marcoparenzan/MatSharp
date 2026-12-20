using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>Text output, string manipulation, number/string conversion, regular expressions.</summary>
public static class StringFns
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static MValue CellOf(IEnumerable<string> items, bool column = false)
    {
        var a = items.Select(s => (MValue)Mat.Str(s)).ToArray();
        foreach (var x in a) MValue.Bind(x);
        return new MCell(column ? new[] { a.Length, 1 } : new[] { 1, a.Length }, a);
    }

    /// <summary>Applies f to a string, or to every string of a cell array (keeping the shape).</summary>
    static MValue MapStr(MValue v, Func<string, string> f, string fn)
    {
        if (v is MCell c)
        {
            var d = c.Data.Select(e => (MValue)Mat.Str(f(S(e, fn)))).ToArray();
            foreach (var x in d) MValue.Bind(x);
            return new MCell(c.Dims, d);
        }
        if (v is Mat { IsChar: true } m && m.Dims[0] > 1) return Mat.CharRows(m.CharRowsList().Select(f).ToList());
        return Mat.Str(f(S(v, fn)));
    }

    static string ComplexText(Mat m, int k, int digits) =>
        $"{Printf.FormatG(m.Re[k], digits)}{(m.Im![k] < 0 ? "-" : "+")}{Printf.FormatG(Math.Abs(m.Im[k]), digits)}i";

    public static string NumToStr(Mat m, MValue[] a)
    {
        if (m.IsChar) return m.AsString();
        if (a.Length > 1 && IsStr(a[1])) return Printf.Format(S(a[1]), new[] { (MValue)m });
        if (m.Numel == 1 && m.Im == null)
        {
            double x = m.Re[0];
            if (a.Length > 1) return Printf.FormatG(x, I(a[1]));
            if (double.IsNaN(x)) return "NaN";
            if (double.IsInfinity(x)) return x > 0 ? "Inf" : "-Inf";
            if (x == Math.Floor(x) && Math.Abs(x) < 1e15) return ((long)x).ToString(Inv);
            int digits = Math.Max((int)Math.Floor(Math.Log10(Math.Abs(x))) + 5, 5);
            return Printf.FormatG(x, Math.Min(digits, 16));
        }
        if (m.Im != null && m.Numel == 1)
        {
            return ComplexText(m, 0, a.Length > 1 ? I(a[1]) : 5);
        }
        if (m.Im != null)
        {
            int height = m.Dims[0], digits = a.Length > 1 ? I(a[1]) : 5;
            var texts = Enumerable.Range(0, m.Numel).Select(k => ComplexText(m, k, digits)).ToArray();
            int width = texts.Max(t => t.Length) + 3;
            var rowsOfText = Enumerable.Range(0, height).Select(i => string.Concat(Enumerable.Range(0, m.Numel / height).Select(j => texts[j * height + i].PadLeft(width)))).ToArray();
            int leading = rowsOfText.Min(t => t.Length - t.TrimStart().Length);
            return string.Join("\n", rowsOfText.Select(t => t[leading..]));
        }
        // matrices: columns padded to a common width, then the common left margin removed
        int rows = m.Dims[0], cols = m.Numel / Math.Max(rows, 1);
        bool allInt = m.Re.All(x => x == Math.Floor(x) || double.IsNaN(x) || double.IsInfinity(x));
        string[] cells = new string[m.Numel];
        int w;
        if (allInt)
        {
            for (int i = 0; i < cells.Length; i++) cells[i] = double.IsNaN(m.Re[i]) ? "NaN" : double.IsInfinity(m.Re[i]) ? (m.Re[i] > 0 ? "Inf" : "-Inf") : ((long)m.Re[i]).ToString(Inv);
            w = cells.Max(s => s.Length) + 2;
        }
        else
        {
            int prec = a.Length > 1 && !IsStr(a[1]) ? I(a[1]) : Math.Max((int)Math.Floor(Math.Log10(Math.Max(m.Re.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(1).Max(), 1e-300))) + 5, 5);
            for (int i = 0; i < cells.Length; i++) cells[i] = Printf.FormatG(m.Re[i], Math.Min(prec, 16));
            w = Math.Min(prec, 16) + 7 + (m.Re.Any(x => x < 0) ? 1 : 0);   // Octave/MATLAB: %{p+7}.{p}g
        }
        var lines = new List<string>();
        for (int i = 0; i < rows; i++)
        {
            var sb = new StringBuilder();
            for (int j = 0; j < cols; j++) sb.Append(cells[j * rows + i].PadLeft(w));
            lines.Add(sb.ToString());
        }
        int margin = lines.Min(l => l.Length - l.TrimStart().Length);
        lines = lines.Select(l => l[margin..].TrimEnd()).ToList();
        return string.Join("\n", lines);
    }

    static string Mat2Str(MValue v, int prec)
    {
        if (v is not Mat m) throw new MatException("MATLAB:mat2str:invalidType", "Input matrix must be 2-D numeric, char or logical.");
        string One(int i)
        {
            if (m.IsLogical) return m.Re[i] != 0 ? "true" : "false";
            string re = double.IsNaN(m.Re[i]) ? "NaN" : double.IsInfinity(m.Re[i]) ? (m.Re[i] > 0 ? "Inf" : "-Inf") : Printf.FormatG(m.Re[i], prec);
            if (m.Im == null) return re;
            string im = Printf.FormatG(Math.Abs(m.Im[i]), prec);
            return re + (m.Im[i] < 0 ? "-" : "+") + im + "i";
        }
        if (m.IsChar) return "\"" + m.AsString() + "\"";
        if (m.Numel == 1) return One(0);
        if (m.Numel == 0) return "zeros(" + m.Dims[0] + "," + m.Dims[1] + ")";
        int rows = m.Dims[0], cols = m.Dims[1];
        var sb = new StringBuilder("[");
        for (int i = 0; i < rows; i++)
        {
            if (i > 0) sb.Append(';');
            for (int j = 0; j < cols; j++) { if (j > 0) sb.Append(' '); sb.Append(One(j * rows + i)); }
        }
        return sb.Append(']').ToString();
    }

    public static string DispText(MValue v) => Display.Disp(v);

    public static void Register(Reg r)
    {
        r.V("disp", (it, a) => it.Out.Write(Display.Disp(a[0])));
        r.V("display", (it, a) => it.Out.Write(Display.Show("ans", a[0])));
        r.V("fdisp", (it, a) => (A.I(a[0]) == 2 ? it.Err : it.Out).Write(Display.Disp(a[1])));
        r.V("puts", (it, a) => it.Out.Write(S(a[0])));
        r.V("fputs", (it, a) => (A.I(a[0]) == 2 ? it.Err : it.Out).Write(S(a[1])));
        r.V("fprintf", (it, a) =>
        {
            int skip = 0;
            TextWriter w = it.Out;
            if (a.Length > 0 && a[0] is Mat { IsChar: false, Numel: 1 } fid) { w = fid.Re[0] == 2 ? it.Err : it.Out; skip = 1; }
            if (a.Length <= skip) return;
            w.Write(Printf.Format(S(a[skip], "fprintf"), a.Skip(skip + 1).ToArray()));
        });
        r.V("printf", (it, a) => it.Out.Write(Printf.Format(S(a[0], "printf"), a.Skip(1).ToArray())));
        r.F("sprintf", a => Mat.Str(Printf.Format(S(a[0], "sprintf"), a.Skip(1).ToArray())));
        r.F("num2str", a =>
        {
            var m = M(a[0], "num2str");
            string s = NumToStr(m, a);
            if (s.Contains('\n')) return Mat.CharRows(s.Split('\n'));
            return Mat.Str(s);
        });
        r.F("int2str", a => Mat.Str(NumToStr(CoreFns.Map(M(a[0]), x => Math.Round(x, MidpointRounding.AwayFromZero)), new[] { a[0] })));
        r.F("mat2str", a => Mat.Str(Mat2Str(a[0], a.Length > 1 ? I(a[1]) : 15)));
        r.F("str2double", a =>
        {
            if (a[0] is MCell c)
                return new Mat(c.Dims, c.Data.Select(e => e is Mat { IsChar: true } em ? ParseDouble(em.AsString()) : double.NaN).ToArray());
            return a[0] is Mat { IsChar: true } m ? Num(ParseDouble(m.AsString())) : Num(double.NaN);
        });
        r.FI("str2num", (it, a) =>
        {
            var prog = Parsing.Parser.Parse("__str2num__ = [" + S(a[0]) + "];");
            it.Run(prog);
            var v = it.GetVar("__str2num__") ?? Mat.Empty();
            it.ClearVar("__str2num__");
            return v;
        });
        r.F("upper", a => MapStr(a[0], s => s.ToUpperInvariant(), "upper"));
        r.F("toupper", a => MapStr(a[0], s => s.ToUpperInvariant(), "toupper"));
        r.F("lower", a => MapStr(a[0], s => s.ToLowerInvariant(), "lower"));
        r.F("tolower", a => MapStr(a[0], s => s.ToLowerInvariant(), "tolower"));
        r.F("strtrim", a => MapStr(a[0], s => s.Trim(' ', '\t', '\n', '\r', '\v', '\f', '\0'), "strtrim"));
        r.F("deblank", a => MapStr(a[0], s => s.TrimEnd(' ', '\t', '\n', '\r', '\v', '\f', '\0'), "deblank"));
        r.F("blanks", a => Mat.Str(new string(' ', I(a[0]))));
        r.F("strrep", a =>
        {
            string from = S(a[1]), to = S(a[2]);
            return MapStr(a[0], s => from.Length == 0 ? s : s.Replace(from, to), "strrep");
        });
        r.F("strcat", a =>
        {
            if (a.Any(x => x is MCell))
            {
                int n = a.OfType<MCell>().Max(c => c.Numel);
                var first = a.OfType<MCell>().First();
                var res = new MValue[n];
                for (int i = 0; i < n; i++)
                {
                    var sb = new StringBuilder();
                    foreach (var x in a) sb.Append(x is MCell c ? S(c.Data[c.Numel == 1 ? 0 : i]) : S(x));
                    res[i] = Mat.Str(sb.ToString()); MValue.Bind(res[i]);
                }
                return new MCell(first.Numel == n ? first.Dims : new[] { 1, n }, res);
            }
            var sb2 = new StringBuilder();
            foreach (var x in a) sb2.Append(S(x, "strcat").TrimEnd(' ', '\t', '\n', '\0'));
            return Mat.Str(sb2.ToString());
        });
        r.F("strvcat", a => Mat.CharRows(a.SelectMany(x => x is MCell c ? c.Data.Select(e => S(e)) : new[] { S(x) }).ToList()));
        r.F("strsplit", a =>
        {
            string s = S(a[0], "strsplit");
            var delims = a.Length > 1 ? CellStrings(a[1], "strsplit").Select(Printf.Unescape).ToArray() : new[] { " " };
            bool collapse = true;
            for (int i = 2; i + 1 < a.Length; i += 2)
                if (S(a[i]).Equals("CollapseDelimiters", StringComparison.OrdinalIgnoreCase)) collapse = Truth(a[i + 1]);
            var parts = new List<string>();
            int pos = 0, last = 0;
            bool lastWasDelim = false;
            while (pos < s.Length)
            {
                string? hit = delims.Where(d => d.Length > 0 && string.CompareOrdinal(s, pos, d, 0, d.Length) == 0).OrderByDescending(d => d.Length).FirstOrDefault();
                if (hit != null)
                {
                    if (!(collapse && lastWasDelim && pos == last)) parts.Add(s[last..pos]);
                    pos += hit.Length; last = pos; lastWasDelim = true;
                }
                else { pos++; lastWasDelim = false; }
            }
            parts.Add(s[last..]);
            return CellOf(parts);
        });
        r.F("strjoin", a =>
        {
            var parts = CellStrings(a[0], "strjoin");
            string d = a.Length > 1 ? Printf.Unescape(S(a[1])) : " ";
            return Mat.Str(string.Join(d, parts));
        });
        r.F("strfind", a =>
        {
            string pat = S(a[1]);
            Mat Find(string s)
            {
                var hits = new List<double>();
                if (pat.Length > 0) for (int i = s.IndexOf(pat, StringComparison.Ordinal); i >= 0; i = s.IndexOf(pat, i + 1, StringComparison.Ordinal)) hits.Add(i + 1);
                return hits.Count == 0 ? new Mat(MClass.Double, new[] { 1, 0 }, Array.Empty<double>()) : Mat.Row(hits.ToArray());
            }
            if (a[0] is MCell c) { var d = c.Data.Select(e => (MValue)Find(S(e))).ToArray(); foreach (var x in d) MValue.Bind(x); return new MCell(c.Dims, d); }
            return Find(S(a[0]));
        });
        r.F("index", a => Num(S(a[0]).IndexOf(S(a[1]), StringComparison.Ordinal) + 1));
        r.F("substr", a => Mat.Str(S(a[0]).Substring(I(a[1]) - 1, I(a[2]))));
        r.F("strcmp", a => StrCmp(a[0], a[1], (x, y) => x == y));
        r.F("strcmpi", a => StrCmp(a[0], a[1], (x, y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase)));
        r.F("strncmp", a => { int n = I(a[2]); return StrCmp(a[0], a[1], (x, y) => x.Length >= n && y.Length >= n && string.CompareOrdinal(x, 0, y, 0, n) == 0); });
        r.F("strncmpi", a => { int n = I(a[2]); return StrCmp(a[0], a[1], (x, y) => x.Length >= n && y.Length >= n && string.Compare(x, 0, y, 0, n, StringComparison.OrdinalIgnoreCase) == 0); });
        r.F("startsWith", a => PatCmp(a[0], a[1], (s, p) => s.StartsWith(p, StringComparison.Ordinal)));
        r.F("endsWith", a => PatCmp(a[0], a[1], (s, p) => s.EndsWith(p, StringComparison.Ordinal)));
        r.F("contains", a => PatCmp(a[0], a[1], (s, p) => s.Contains(p, StringComparison.Ordinal)));
        r.F("isspace", a => CharPred(a[0], char.IsWhiteSpace));
        r.F("isdigit", a => CharPred(a[0], c => c >= '0' && c <= '9'));
        r.F(new[] { "isletter", "isalpha" }, a => CharPred(a[0], char.IsLetter));
        r.F("isupper", a => CharPred(a[0], char.IsUpper));
        r.F("islower", a => CharPred(a[0], char.IsLower));
        r.F("isalnum", a => CharPred(a[0], char.IsLetterOrDigit));
        r.F("ispunct", a => CharPred(a[0], char.IsPunctuation));
        r.F("char", a =>
        {
            if (a.Length == 1 && a[0] is Mat m) return m.IsChar ? m : new Mat(MClass.Char, m.Dims, (double[])m.Re.Clone());
            var rows = new List<string>();
            foreach (var x in a)
            {
                if (x is MCell c) rows.AddRange(c.Data.Select(e => S(e)));
                else if (x is Mat { IsChar: false } nm) rows.Add(new string(nm.Re.Select(d => (char)(int)d).ToArray()));
                else rows.AddRange(((Mat)x).CharRowsList());
            }
            return Mat.CharRows(rows);
        });
        r.F("cellstr", a =>
        {
            if (a[0] is MCell) return a[0];
            var m = M(a[0]);
            return CellOf(m.Numel == 0 ? new[] { "" } : m.CharRowsList().Select(s => s.TrimEnd()), true);
        });
        r.F("dec2bin", a =>
        {
            string s = Convert.ToString((long)D(a[0]), 2);
            if (a.Length > 1) s = s.PadLeft(I(a[1]), '0');
            return Mat.Str(s);
        });
        r.F("bin2dec", a => Num(Convert.ToInt64(S(a[0]), 2)));
        r.F("dec2hex", a =>
        {
            string s = ((long)D(a[0])).ToString("X");
            if (a.Length > 1) s = s.PadLeft(I(a[1]), '0');
            return Mat.Str(s);
        });
        r.F("hex2dec", a => Num(Convert.ToInt64(S(a[0]), 16)));
        r.N("regexp", (it, a, n) => Regexp(a, n, false));
        r.N("regexpi", (it, a, n) => Regexp(a, n, true));
        r.F("regexprep", a =>
        {
            string pat = ToNetPattern(S(a[1]));
            string rep = Regex.Replace(S(a[2]), @"\$(\d)", "$${$1}");
            var opts = RegexOptions.None;
            bool once = false;
            for (int i = 3; i < a.Length; i++)
            {
                string o = S(a[i]);
                if (o == "ignorecase") opts |= RegexOptions.IgnoreCase;
                else if (o == "once") once = true;
            }
            var re = new Regex(pat, opts);
            string Do(string s) => once ? re.Replace(s, rep, 1) : re.Replace(s, rep);
            return MapStr(a[0], Do, "regexprep");
        });
        r.F("ostrsplit", a => CellOf(S(a[0]).Split(S(a[1]).ToCharArray())));
        r.F("datestr", a => Mat.Str(DateTime.Now.ToString("dd-MMM-yyyy HH:mm:ss", Inv)));
    }

    static double ParseDouble(string s)
    {
        s = s.Trim();
        if (s.Equals("inf", StringComparison.OrdinalIgnoreCase) || s.Equals("+inf", StringComparison.OrdinalIgnoreCase)) return double.PositiveInfinity;
        if (s.Equals("-inf", StringComparison.OrdinalIgnoreCase)) return double.NegativeInfinity;
        if (s.Equals("nan", StringComparison.OrdinalIgnoreCase)) return double.NaN;
        s = s.Replace(",", "");
        return double.TryParse(s, NumberStyles.Float, Inv, out var d) ? d : double.NaN;
    }

    static MValue StrCmp(MValue x, MValue y, Func<string, string, bool> eq)
    {
        static string? Str(MValue v) => v is Mat { IsChar: true } m && (m.Dims[0] <= 1 && m.Dims.Length == 2) ? m.AsString() : null;
        if (x is MCell cx && y is MCell cy)
        {
            if (cx.Numel == 1) (cx, cy) = (cy, cx);
            var res = new double[cx.Numel];
            for (int i = 0; i < res.Length; i++)
            {
                var sa = Str(cx.Data[i]); var sb = Str(cy.Data[cy.Numel == 1 ? 0 : i]);
                res[i] = sa != null && sb != null && eq(sa, sb) ? 1 : 0;
            }
            return new Mat(MClass.Logical, cx.Dims, res);
        }
        if (x is MCell || y is MCell)
        {
            var c = (MCell)(x is MCell ? x : y);
            var other = Str(x is MCell ? y : x);
            return new Mat(MClass.Logical, c.Dims, c.Data.Select(e => { var s = Str(e); return s != null && other != null && eq(s, other) ? 1.0 : 0.0; }).ToArray());
        }
        var a = Str(x); var b = Str(y);
        if (a == null || b == null)
        {
            if (x is Mat { IsChar: true } mx && y is Mat { IsChar: true } my) return Bool(Dm.Eq(mx.Dims, my.Dims) && mx.Re.SequenceEqual(my.Re));
            return Bool(false);
        }
        return Bool(eq(a, b));
    }

    static MValue PatCmp(MValue s, MValue p, Func<string, string, bool> f)
    {
        var pats = CellStrings(p, "pattern").ToArray();
        bool Test(string str) => pats.Any(pt => f(str, pt));
        if (s is MCell c) return new Mat(MClass.Logical, c.Dims, c.Data.Select(e => Test(S(e)) ? 1.0 : 0.0).ToArray());
        return Bool(Test(S(s)));
    }

    static MValue CharPred(MValue v, Func<char, bool> f)
    {
        if (v is not Mat m) return Bool(false);
        if (!m.IsChar) return new Mat(MClass.Logical, m.Dims, new double[m.Numel]);
        return new Mat(MClass.Logical, m.Dims, m.Re.Select(x => f((char)(int)x) ? 1.0 : 0.0).ToArray());
    }

    // MATLAB (?<name>…) and most constructs are .NET compatible; only a few escapes differ
    static string ToNetPattern(string p) => p.Replace("(?<!", "(?<!").Replace("[[:alpha:]]", "[a-zA-Z]").Replace("[[:digit:]]", "[0-9]").Replace("[[:space:]]", @"\s");

    static MValue[] Regexp(MValue[] a, int nout, bool ci)
    {
        string str = S(a[0], "regexp");
        string pat = ToNetPattern(S(a[1], "regexp"));
        var opts = ci ? RegexOptions.IgnoreCase : RegexOptions.None;
        bool once = false;
        var order = new List<string>();
        for (int i = 2; i < a.Length; i++)
        {
            string o = S(a[i]);
            switch (o)
            {
                case "once": once = true; break;
                case "ignorecase": opts |= RegexOptions.IgnoreCase; break;
                case "match": case "tokens": case "names": case "start": case "end": case "split": case "tokenExtents": order.Add(o); break;
                case "lineanchors": opts |= RegexOptions.Multiline; break;
                case "dotexceptnewline": break;
            }
        }
        var re = new Regex(pat, opts | RegexOptions.CultureInvariant);
        var matches = re.Matches(str).Cast<Match>().ToList();
        if (once) matches = matches.Take(1).ToList();

        MValue TokensOf(Match m)
        {
            var groups = new List<string>();
            for (int g = 1; g < m.Groups.Count; g++) if (m.Groups[g].Success) groups.Add(m.Groups[g].Value);
            if (m.Groups.Count == 1) groups.Add(m.Value);
            return CellOf(groups);
        }

        MValue Get(string what)
        {
            switch (what)
            {
                case "match":
                    if (once) return matches.Count > 0 ? Mat.Str(matches[0].Value) : Mat.Str("");
                    return CellOf(matches.Select(m => m.Value));
                case "tokens":
                {
                    if (once) return matches.Count > 0 ? TokensOf(matches[0]) : new MCell(new[] { 0, 0 }, Array.Empty<MValue>());
                    var items = matches.Select(TokensOf).ToArray();
                    foreach (var x in items) MValue.Bind(x);
                    return new MCell(new[] { 1, items.Length }, items);
                }
                case "start":
                    if (once) return matches.Count > 0 ? Num(matches[0].Index + 1) : Mat.Empty();
                    return matches.Count == 0 ? new Mat(MClass.Double, new[] { 1, 0 }, Array.Empty<double>()) : Mat.Row(matches.Select(m => m.Index + 1.0).ToArray());
                case "end":
                    if (once) return matches.Count > 0 ? Num(matches[0].Index + matches[0].Length) : Mat.Empty();
                    return matches.Count == 0 ? new Mat(MClass.Double, new[] { 1, 0 }, Array.Empty<double>()) : Mat.Row(matches.Select(m => m.Index + m.Length + 0.0).ToArray());
                case "names":
                {
                    var s = new MStruct();
                    foreach (var gn in re.GetGroupNames().Where(g => !int.TryParse(g, out _)))
                        s.Set(gn, Mat.Str(matches.Count > 0 ? matches[0].Groups[gn].Value : ""));
                    return s;
                }
                case "split":
                {
                    var parts = new List<string>();
                    int last = 0;
                    foreach (var m in matches) { parts.Add(str[last..m.Index]); last = m.Index + m.Length; }
                    parts.Add(str[last..]);
                    return CellOf(parts);
                }
                case "tokenExtents":
                {
                    var items = matches.Select(m => (MValue)Mat.Row(new double[] { m.Index + 1, m.Index + m.Length })).ToArray();
                    foreach (var x in items) MValue.Bind(x);
                    return new MCell(new[] { 1, items.Length }, items);
                }
            }
            throw new InvalidOperationException();
        }

        var defaults = new[] { "start", "end", "tokenExtents", "match", "tokens", "names", "split" };
        var seq = order.Concat(defaults.Where(d => !order.Contains(d))).ToList();
        int want = Math.Max(nout, 1);
        return seq.Take(want).Select(Get).ToArray();
    }
}

