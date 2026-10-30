using System.Globalization;
using System.Text;

namespace MatSharpLib.Lexing;

public enum TK { Num, Str, Ident, Keyword, Op, Newline, EndIdx, Command, Eof }

public sealed class Token
{
    public TK Kind;
    public string Text = "";
    public double Num;
    public bool Imag;
    public bool Dq;
    public int Line;
    public bool SpaceBefore;
    public bool NoValue;
    public List<string>? Args; // Command words
    public override string ToString() => $"{Kind}:{Text}";
}

public sealed class MatSyntaxError : Exception
{
    public int Line { get; }
    public MatSyntaxError(string msg, int line) : base(msg) { Line = line; }
}

/// <summary>
/// MATLAB lexer. The context-sensitive parts are handled here so the parser sees a clean stream:
/// <list type="bullet">
/// <item>apostrophe: transpose after a value, string start otherwise;</item>
/// <item>inside <c>[ ]</c> / <c>{ }</c> whitespace separates elements: a synthetic <c>,</c> is inserted, newlines become <c>;</c>;</item>
/// <item><c>end</c> inside parentheses/braces is <see cref="TK.EndIdx"/> (last index), otherwise a block keyword;</item>
/// <item>command syntax (<c>hold on</c>, <c>format long</c>, <c>close all</c>…) is folded into a single <see cref="TK.Command"/> token.</item>
/// </list>
/// </summary>
public sealed class Lexer
{
    static readonly HashSet<string> Keywords = new()
    {
        "if","elseif","else","end","endif","while","endwhile","for","endfor","parfor","endparfor","switch","case","otherwise","endswitch",
        "function","endfunction","return","break","continue","try","catch","end_try_catch","unwind_protect","unwind_protect_cleanup",
        "end_unwind_protect","global","persistent","do","until",
    };

    static readonly HashSet<string> CommandWords = new()
    {
        "hold","format","close","clear","clearvars","clc","pkg","more","warning","clf","axis","grid","box","colormap","shading","colorbar","figure",
    };

    readonly string s;
    int p;
    int line = 1;
    readonly List<Token> toks = new();
    readonly List<char> br = new();
    readonly List<bool> brAnon = new();

    public Lexer(string source) { s = source.Replace("\r\n", "\n").Replace('\r', '\n'); }

    public static List<Token> Tokenize(string source) => new Lexer(source).Run();

    bool InMatrix => br.Count > 0 && (br[^1] == '[' || br[^1] == '{');
    bool InIndex => br.Contains('(') || br.Contains('{');
    Token? Prev => toks.Count > 0 ? toks[^1] : null;

    bool PrevIsValueEnd()
    {
        var t = Prev;
        if (t == null || t.NoValue) return false;
        switch (t.Kind)
        {
            case TK.Num: case TK.Str: case TK.Ident: case TK.EndIdx: return true;
            case TK.Op: return t.Text is ")" or "]" or "}" or "'" or ".'";
            default: return false;
        }
    }

    bool AtStatementStart()
    {
        if (br.Count > 0) return false;
        var t = Prev;
        return t == null || t.Kind == TK.Newline || (t.Kind == TK.Op && (t.Text == ";" || t.Text == ","));
    }

    void Add(TK k, string text, bool space, double num = 0, bool imag = false, bool dq = false)
        => toks.Add(new Token { Kind = k, Text = text, Line = line, SpaceBefore = space, Num = num, Imag = imag, Dq = dq });

    char Cur => p < s.Length ? s[p] : '\0';
    char At(int i) => p + i < s.Length ? s[p + i] : '\0';

    static bool IsIdStart(char c) => char.IsLetter(c) || c == '_';
    static bool IsIdPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    public List<Token> Run()
    {
        bool space = false;
        while (p < s.Length)
        {
            char c = s[p];
            if (c == ' ' || c == '\t') { p++; space = true; continue; }

            // continuation: "..." to end of line, swallows the newline
            if (c == '.' && At(1) == '.' && At(2) == '.')
            {
                while (p < s.Length && s[p] != '\n') p++;
                if (p < s.Length) { p++; line++; }
                space = true;
                continue;
            }

            // comments
            if (c == '%' || c == '#')
            {
                if (IsBlockCommentStart()) { SkipBlockComment(); continue; }
                while (p < s.Length && s[p] != '\n') p++;
                continue;
            }

            if (c == '\n')
            {
                p++;
                if (br.Count > 0 && br[^1] == '(') { line++; space = true; continue; } // lenient: newline inside ( ) is whitespace
                if (InMatrix) Add(TK.Op, ";", space); // synthetic row separator
                else Add(TK.Newline, "\n", space);
                line++;
                space = false;
                continue;
            }

            // inside [ ] / { }: whitespace between two values separates elements
            if (InMatrix && space && PrevIsValueEnd() && StartsValue(c))
                Add(TK.Op, ",", true);

            LexToken(c, space);
            space = false;
        }
        Add(TK.Newline, "\n", false);
        Add(TK.Eof, "", false);
        return toks;
    }

    bool StartsValue(char c)
    {
        if (IsIdStart(c) || char.IsDigit(c)) return true;
        switch (c)
        {
            case '(': case '[': case '{': case '\'': case '"': case '@': return true;
            case '.': return char.IsDigit(At(1));
            case '~': case '!': return At(1) != '=';
            case '+': case '-': return At(1) != ' ' && At(1) != '\t' && At(1) != '=' && At(1) != '\n';
        }
        return false;
    }

    bool IsBlockCommentStart()
    {
        if (!(s[p] == '%' || s[p] == '#') || At(1) != '{') return false;
        // must be alone on its line
        int a = p - 1;
        while (a >= 0 && s[a] != '\n') { if (s[a] != ' ' && s[a] != '\t') return false; a--; }
        int b = p + 2;
        while (b < s.Length && s[b] != '\n') { if (s[b] != ' ' && s[b] != '\t') return false; b++; }
        return true;
    }

    void SkipBlockComment()
    {
        int depth = 0;
        while (p < s.Length)
        {
            int e = s.IndexOf('\n', p);
            string ln = (e < 0 ? s[p..] : s[p..e]).Trim();
            if (ln is "%{" or "#{") depth++;
            else if (ln is "%}" or "#}") depth--;
            p = e < 0 ? s.Length : e;
            if (depth == 0) return;
            if (p < s.Length) { p++; line++; }
        }
    }

    void LexToken(char c, bool space)
    {
        if (IsIdStart(c)) { LexWord(space); return; }
        if (char.IsDigit(c) || (c == '.' && char.IsDigit(At(1)))) { LexNumber(space); return; }
        if (c == '"') { LexDq(space); return; }
        if (c == '\'')
        {
            bool transpose = PrevIsValueEnd() && !(InMatrix && space);
            if (transpose) { p++; Add(TK.Op, "'", space); }
            else LexSq(space);
            return;
        }

        string two = p + 1 < s.Length ? s.Substring(p, 2) : "";
        switch (two)
        {
            case "==": case "<=": case ">=": case "&&": case "||": case ".*": case "./": case ".\\": case ".^": case ".'":
            case "+=": case "-=": case "*=": case "/=": case "^=":
                // "+=" / "-=" are compound assignments only at depth 0; elsewhere (e.g. [a -=…]) never valid anyway
                if ((two[1] == '=' && two[0] is '+' or '-' or '*' or '/' or '^') && br.Count > 0) break;
                p += 2; Add(TK.Op, two, space); return;
            case "~=": case "!=": p += 2; Add(TK.Op, "~=", space); return;
        }

        switch (c)
        {
            case '(': case '[': case '{':
                br.Add(c); brAnon.Add(c == '(' && Prev is { Kind: TK.Op, Text: "@" });
                p++; Add(TK.Op, c.ToString(), space); return;
            case ')': case ']': case '}':
            {
                bool anon = false;
                if (br.Count > 0) { br.RemoveAt(br.Count - 1); anon = brAnon[^1]; brAnon.RemoveAt(brAnon.Count - 1); }
                p++; Add(TK.Op, c.ToString(), space);
                toks[^1].NoValue = anon; // ')' closing "@(x)": the body follows, it is not an element boundary
                return;
            }
            case '+': case '-': case '*': case '/': case '\\': case '^': case '<': case '>': case '=': case '&': case '|':
            case ':': case ',': case ';': case '.': case '@':
                p++; Add(TK.Op, c.ToString(), space); return;
            case '~': case '!': p++; Add(TK.Op, "~", space); return;
        }
        throw new MatSyntaxError($"parse error: invalid character '{c}'", line);
    }

    void LexWord(bool space)
    {
        int st = p;
        while (p < s.Length && IsIdPart(s[p])) p++;
        string w = s[st..p];

        bool afterDot = Prev is { Kind: TK.Op, Text: "." } && !Prev.SpaceBefore; // s.end, s.if: field names
        if (!afterDot && Keywords.Contains(w))
        {
            if (w == "end" && InIndex) { Add(TK.EndIdx, w, space); return; }
            Add(TK.Keyword, w, space);
            return;
        }

        if (!afterDot && CommandWords.Contains(w) && AtStatementStart() && TryCommand(w, space)) return;
        Add(TK.Ident, w, space);
    }

    // "hold on", "close all", "format long g": identifier + space + word that cannot be an expression continuation
    bool TryCommand(string w, bool space)
    {
        int q = p;
        if (q >= s.Length || (s[q] != ' ' && s[q] != '\t'))
            return false;
        while (q < s.Length && (s[q] == ' ' || s[q] == '\t')) q++;
        if (q >= s.Length) return false;
        char c = s[q];
        if (!(char.IsLetter(c) || c == '-' )) return false;
        // "x =..." or "x (1)" style statements are not commands; a following '=' (but not '==') means assignment
        int e = q;
        while (e < s.Length && s[e] != '\n' && s[e] != ';' && s[e] != ',' && s[e] != '%' && s[e] != '#') e++;
        string rest = s[q..e].Trim();
        var words = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0) return false;
        if (words.Count > 1 && (words[1] == "=" || words[1].StartsWith('(') )) return false;
        if (rest.Contains('=') && !rest.Contains("==")) return false;
        if (words.Any(x => x.StartsWith('(') || x.StartsWith('['))) return false;
        toks.Add(new Token { Kind = TK.Command, Text = w, Line = line, SpaceBefore = space, Args = words });
        p = e;
        return true;
    }

    void LexNumber(bool space)
    {
        int st = p;
        if (Cur == '0' && (At(1) == 'x' || At(1) == 'X') && Uri.IsHexDigit(At(2)))
        {
            p += 2; int h = p;
            while (p < s.Length && Uri.IsHexDigit(s[p])) p++;
            Add(TK.Num, s[st..p], space, (double)Convert.ToUInt64(s[h..p], 16));
            return;
        }
        while (char.IsDigit(Cur) || (Cur == '_' && char.IsDigit(At(1)) && p > st && char.IsDigit(s[p - 1]))) p++;
        if (Cur == '.' && !(At(1) is '*' or '/' or '\\' or '^' or '\'') && !(At(1) == '.' && At(2) == '.'))
        {
            p++;
            while (char.IsDigit(Cur) || (Cur == '_' && char.IsDigit(At(1)) && char.IsDigit(s[p - 1]))) p++;
        }
        if ((Cur == 'e' || Cur == 'E' || Cur == 'd' || Cur == 'D') &&
            (char.IsDigit(At(1)) || ((At(1) == '+' || At(1) == '-') && char.IsDigit(At(2)))))
        {
            p += 2;
            while (char.IsDigit(Cur)) p++;
        }
        string txt = s[st..p].Replace("_", "").Replace('d', 'e').Replace('D', 'e');
        double v = double.Parse(txt, CultureInfo.InvariantCulture);
        bool imag = false;
        if ((Cur == 'i' || Cur == 'j') && !IsIdPart(At(1))) { imag = true; p++; }
        Add(TK.Num, txt, space, v, imag);
    }

    void LexSq(bool space)
    {
        p++;
        var sb = new StringBuilder();
        while (true)
        {
            if (p >= s.Length || s[p] == '\n') throw new MatSyntaxError("unterminated character string constant", line);
            if (s[p] == '\'')
            {
                if (At(1) == '\'') { sb.Append('\''); p += 2; continue; }
                p++; break;
            }
            sb.Append(s[p++]);
        }
        Add(TK.Str, sb.ToString(), space);
    }

    void LexDq(bool space)
    {
        p++;
        var sb = new StringBuilder();
        while (true)
        {
            if (p >= s.Length || s[p] == '\n') throw new MatSyntaxError("unterminated character string constant", line);
            char c = s[p];
            if (c == '"')
            {
                if (At(1) == '"') { sb.Append('"'); p += 2; continue; }
                p++; break;
            }
            if (c == '\\' && p + 1 < s.Length)
            {
                p++;
                char e = s[p++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'a': sb.Append('\a'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'v': sb.Append('\v'); break;
                    case '0': sb.Append('\0'); break;
                    case '\\': sb.Append('\\'); break;
                    case '"': sb.Append('"'); break;
                    case '\'': sb.Append('\''); break;
                    default: sb.Append('\\').Append(e); break;
                }
                continue;
            }
            sb.Append(c); p++;
        }
        Add(TK.Str, sb.ToString(), space, dq: true);
    }
}
