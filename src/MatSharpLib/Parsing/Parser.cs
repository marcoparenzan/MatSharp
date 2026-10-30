using MatSharpLib.Lexing;

namespace MatSharpLib.Parsing;

/// <summary>Recursive-descent MATLAB parser. Precedence (low→high): || && | &amp; comparison, ':' , + -, * / \ .* ./ .\, unary + - ~, ^ .^ ' .'</summary>
public sealed class Parser
{
    readonly List<Token> t;
    int i;
    readonly string name;

    Parser(List<Token> toks, string name) { t = toks; this.name = name; }

    public static Program Parse(string source, string name = "<input>")
    {
        var p = new Parser(Lexer.Tokenize(source), name);
        var prog = new Program { SourceName = name };
        p.ParseStatements(prog.Body, static _ => false);
        return prog;
    }

    // ---- token helpers ----
    Token Cur => t[i];
    Token PeekTok(int n = 1) => t[Math.Min(i + n, t.Count - 1)];
    bool IsOp(string s) => Cur.Kind == TK.Op && Cur.Text == s;
    bool IsOpAt(int n, string s) => PeekTok(n) is { Kind: TK.Op } k && k.Text == s;
    bool IsKw(string s) => Cur.Kind == TK.Keyword && Cur.Text == s;
    bool IsEnd => Cur.Kind == TK.Keyword && Cur.Text is "end" or "endif" or "endwhile" or "endfor" or "endparfor" or "endswitch" or "endfunction" or "end_try_catch" or "end_unwind_protect";

    MatSyntaxError Err(string msg) => new($"parse error in {name}, line {Cur.Line}: {msg}", Cur.Line);

    void ExpectOp(string s)
    {
        if (!IsOp(s)) throw Err($"expected '{s}' but found '{Describe(Cur)}'");
        i++;
    }

    static string Describe(Token k) => k.Kind switch { TK.Newline => "end of line", TK.Eof => "end of input", _ => k.Text };

    T At<T>(T node, int line) where T : Node => node with { Line = line };

    // ---- statements ----
    void SkipSeparators()
    {
        while (Cur.Kind == TK.Newline || IsOp(";") || IsOp(",")) i++;
    }

    void ParseStatements(List<Stmt> into, Func<Parser, bool> stop)
    {
        while (true)
        {
            SkipSeparators();
            if (Cur.Kind == TK.Eof || stop(this)) return;
            into.Add(ParseStatement());
        }
    }

    List<Stmt> ParseBlock(Func<Parser, bool> stop)
    {
        var body = new List<Stmt>();
        ParseStatements(body, stop);
        return body;
    }

    // statement terminator: ';' suppresses printing
    bool EndOfStatement()
    {
        if (IsOp(";")) { i++; return false; }
        if (IsOp(",")) { i++; return true; }
        if (Cur.Kind == TK.Newline) { i++; return true; }
        if (Cur.Kind == TK.Eof) return true;
        // a following keyword (e.g. "if x disp(1) end") is tolerated for block bodies
        if (Cur.Kind == TK.Keyword) return true;
        throw Err($"unexpected '{Describe(Cur)}'");
    }

    Stmt ParseStatement()
    {
        int line = Cur.Line;
        if (Cur.Kind == TK.Command)
        {
            var c = Cur; i++;
            return At(new CommandStmt(c.Text, c.Args ?? new()), line);
        }
        if (Cur.Kind == TK.Keyword)
        {
            switch (Cur.Text)
            {
                case "if": return ParseIf();
                case "while": return ParseWhile();
                case "do": return ParseDo();
                case "for": case "parfor": return ParseFor();
                case "switch": return ParseSwitch();
                case "try": return ParseTry();
                case "unwind_protect": return ParseUnwind();
                case "function": return ParseFunction();
                case "global": return ParseGlobal();
                case "persistent": return ParsePersistent();
                case "break": i++; EndOfStatement(); return At(new Break(), line);
                case "continue": i++; EndOfStatement(); return At(new Continue(), line);
                case "return": i++; EndOfStatement(); return At(new Return(), line);
                default: throw Err($"unexpected keyword '{Cur.Text}'");
            }
        }
        return ParseSimple();
    }

    Stmt ParseSimple()
    {
        int line = Cur.Line;
        var e = ParseExpr();

        if (IsOp("="))
        {
            i++;
            var targets = ToTargets(e);
            var rhs = ParseExpr();
            if (IsOp("=") && targets.Count == 1 && IsLValue(rhs))
            {
                // chained assignment (Octave): a = b = expr  is  b = expr; a = b
                var parts = new List<Expr> { e, rhs };
                while (IsOp("=")) { i++; parts.Add(ParseExpr()); }
                bool printChain = EndOfStatement();
                var seq = new List<Stmt>();
                for (int k = parts.Count - 2; k >= 0; k--)
                {
                    if (!IsLValue(parts[k])) throw Err("invalid assignment target");
                    seq.Add(At(new Assign(ToTargets(parts[k]), parts[k + 1], k == 0 && printChain), line));
                }
                return At(new Block(seq), line);
            }
            bool print = EndOfStatement();
            return At(new Assign(targets, rhs, print), line);
        }
        if (Cur.Kind == TK.Op && Cur.Text is "+=" or "-=" or "*=" or "/=" or "^=")
        {
            string op = Cur.Text[..1];
            i++;
            if (!IsLValue(e)) throw Err("invalid compound assignment target");
            var rhs = ParseExpr();
            bool print = EndOfStatement();
            return At(new OpAssign(e, op, rhs, print), line);
        }
        bool pr = EndOfStatement();
        return At(new ExprStmt(e, pr), line);
    }

    static bool IsLValue(Expr e) => e is Id or IndexExpr or CellIndex or Field or DynField;

    List<Expr?> ToTargets(Expr e)
    {
        if (e is MatrixLit m && m.Rows.Count == 1)
        {
            var list = new List<Expr?>();
            foreach (var x in m.Rows[0])
            {
                if (x is Tilde) list.Add(null);
                else if (IsLValue(x)) list.Add(x);
                else throw Err("invalid assignment target");
            }
            return list;
        }
        if (!IsLValue(e)) throw Err("invalid assignment target");
        return new List<Expr?> { e };
    }

    Stmt ParseIf()
    {
        int line = Cur.Line;
        i++;
        var clauses = new List<(Expr, List<Stmt>)>();
        List<Stmt>? els = null;
        var cond = ParseExpr();
        var body = ParseBlock(p => p.IsEnd || p.IsKw("elseif") || p.IsKw("else"));
        clauses.Add((cond, body));
        while (true)
        {
            if (IsKw("elseif"))
            {
                i++;
                var c = ParseExpr();
                clauses.Add((c, ParseBlock(p => p.IsEnd || p.IsKw("elseif") || p.IsKw("else"))));
            }
            else if (IsKw("else"))
            {
                i++;
                els = ParseBlock(p => p.IsEnd);
            }
            else break;
        }
        if (!IsEnd) throw Err("'if' without matching 'end'");
        i++;
        return At(new If(clauses, els), line);
    }

    Stmt ParseWhile()
    {
        int line = Cur.Line;
        i++;
        var cond = ParseExpr();
        var body = ParseBlock(p => p.IsEnd);
        if (!IsEnd) throw Err("'while' without matching 'end'");
        i++;
        return At(new While(cond, body), line);
    }

    Stmt ParseDo()
    {
        int line = Cur.Line;
        i++;
        var body = ParseBlock(p => p.IsKw("until"));
        if (!IsKw("until")) throw Err("'do' without matching 'until'");
        i++;
        var cond = ParseExpr();
        return At(new DoUntil(body, cond), line);
    }

    Stmt ParseFor()
    {
        int line = Cur.Line;
        i++;
        bool paren = false;
        if (IsOp("(")) { paren = true; i++; }
        var v = ParsePower();
        if (!IsLValue(v)) throw Err("invalid 'for' loop variable");
        ExpectOp("=");
        var iter = ParseExpr();
        if (paren) ExpectOp(")");
        var body = ParseBlock(p => p.IsEnd);
        if (!IsEnd) throw Err("'for' without matching 'end'");
        i++;
        return At(new For(v, iter, body), line);
    }

    Stmt ParseSwitch()
    {
        int line = Cur.Line;
        i++;
        var subject = ParseExpr();
        var cases = new List<(Expr, List<Stmt>)>();
        List<Stmt>? otherwise = null;
        SkipSeparators();
        while (true)
        {
            SkipSeparators();
            if (IsKw("case"))
            {
                i++;
                var m = ParseExpr();
                cases.Add((m, ParseBlock(p => p.IsEnd || p.IsKw("case") || p.IsKw("otherwise"))));
            }
            else if (IsKw("otherwise"))
            {
                i++;
                otherwise = ParseBlock(p => p.IsEnd || p.IsKw("case") || p.IsKw("otherwise"));
            }
            else break;
        }
        if (!IsEnd) throw Err("'switch' without matching 'end'");
        i++;
        return At(new Switch(subject, cases, otherwise), line);
    }

    Stmt ParseTry()
    {
        int line = Cur.Line;
        i++;
        if (IsOp(",")) i++;
        var body = ParseBlock(p => p.IsEnd || p.IsKw("catch"));
        string? ident = null;
        List<Stmt> handler = new();
        if (IsKw("catch"))
        {
            int catchLine = Cur.Line;
            i++;
            if (Cur.Kind == TK.Ident && Cur.Line == catchLine && (PeekTok().Kind == TK.Newline || IsOpAt(1, ";") || IsOpAt(1, ",")))
            {
                ident = Cur.Text; i++;
            }
            handler = ParseBlock(p => p.IsEnd);
        }
        if (!IsEnd) throw Err("'try' without matching 'end'");
        i++;
        return At(new Try(body, ident, handler), line);
    }

    Stmt ParseUnwind()
    {
        int line = Cur.Line;
        i++;
        var body = ParseBlock(p => p.IsKw("unwind_protect_cleanup"));
        if (!IsKw("unwind_protect_cleanup")) throw Err("'unwind_protect' without 'unwind_protect_cleanup'");
        i++;
        var cleanup = ParseBlock(p => p.IsEnd);
        if (!IsEnd) throw Err("'unwind_protect' without matching 'end_unwind_protect'");
        i++;
        return At(new Unwind(body, cleanup), line);
    }

    Stmt ParseGlobal()
    {
        int line = Cur.Line;
        i++;
        var names = new List<string>();
        while (Cur.Kind == TK.Ident) { names.Add(Cur.Text); i++; }
        EndOfStatement();
        return At(new GlobalDecl(names), line);
    }

    Stmt ParsePersistent()
    {
        int line = Cur.Line;
        i++;
        var vars = new List<(string, Expr?)>();
        while (Cur.Kind == TK.Ident)
        {
            string n = Cur.Text; i++;
            Expr? init = null;
            if (IsOp("=")) { i++; init = ParseExpr(); }
            vars.Add((n, init));
        }
        EndOfStatement();
        return At(new PersistentDecl(vars), line);
    }

    Stmt ParseFunction()
    {
        int line = Cur.Line;
        i++;
        var outs = new List<string>();
        string fname;

        if (IsOp("["))
        {
            i++;
            while (!IsOp("]"))
            {
                if (IsOp(",")) { i++; continue; }
                if (Cur.Kind != TK.Ident) throw Err("invalid function output list");
                outs.Add(Cur.Text); i++;
            }
            i++;
            ExpectOp("=");
            fname = ReadFunctionName();
        }
        else
        {
            string first = ReadFunctionName();
            if (IsOp("=")) { i++; outs.Add(first); fname = ReadFunctionName(); }
            else fname = first;
        }

        var ps = new List<string>();
        if (IsOp("("))
        {
            i++;
            while (!IsOp(")"))
            {
                if (IsOp(",")) { i++; continue; }
                if (Cur.Kind == TK.Ident) { ps.Add(Cur.Text); i++; }
                else if (IsOp("~")) { ps.Add("~"); i++; }
                else throw Err("invalid function parameter list");
                if (IsOp("=")) { i++; ParseExpr(); } // default values are not MATLAB; skipped for tolerance
            }
            i++;
        }

        var body = ParseBlock(p => p.IsEnd || p.IsKw("function"));
        if (IsEnd) i++; // function files may omit the terminator
        return At(new FuncDef(fname, ps, outs, body), line);
    }

    string ReadFunctionName()
    {
        if (Cur.Kind != TK.Ident) throw Err("function name expected");
        string n = Cur.Text; i++;
        while (IsOp(".") && PeekTok().Kind == TK.Ident) { n += "." + PeekTok().Text; i += 2; }
        return n;
    }

    // ---- expressions ----
    public Expr ParseExpr() => ParseOrOr();

    Expr ParseOrOr()
    {
        var l = ParseAndAnd();
        while (IsOp("||")) { int ln = Cur.Line; i++; l = At(new Binary("||", l, ParseAndAnd()), ln); }
        return l;
    }

    Expr ParseAndAnd()
    {
        var l = ParseOr();
        while (IsOp("&&")) { int ln = Cur.Line; i++; l = At(new Binary("&&", l, ParseOr()), ln); }
        return l;
    }

    Expr ParseOr()
    {
        var l = ParseAnd();
        while (IsOp("|")) { int ln = Cur.Line; i++; l = At(new Binary("|", l, ParseAnd()), ln); }
        return l;
    }

    Expr ParseAnd()
    {
        var l = ParseCmp();
        while (IsOp("&")) { int ln = Cur.Line; i++; l = At(new Binary("&", l, ParseCmp()), ln); }
        return l;
    }

    Expr ParseCmp()
    {
        var l = ParseRange();
        while (Cur.Kind == TK.Op && Cur.Text is "==" or "~=" or "<" or "<=" or ">" or ">=")
        {
            string op = Cur.Text; int ln = Cur.Line; i++;
            l = At(new Binary(op, l, ParseRange()), ln);
        }
        return l;
    }

    Expr ParseRange()
    {
        var a = ParseAdd();
        if (IsOp(":") && !RangeEndsHere(1))
        {
            int ln = Cur.Line; i++;
            var b = ParseAdd();
            if (IsOp(":") && !RangeEndsHere(1))
            {
                i++;
                var c = ParseAdd();
                return At(new ColonRange(a, b, c), ln);
            }
            return At(new ColonRange(a, null, b), ln);
        }
        return a;
    }

    bool RangeEndsHere(int n) => PeekTok(n) is { Kind: TK.Op } k && (k.Text is ")" or "," or "}" or "]" or ";") || PeekTok(n).Kind is TK.Newline or TK.Eof;

    Expr ParseAdd()
    {
        var l = ParseMul();
        while (Cur.Kind == TK.Op && Cur.Text is "+" or "-")
        {
            string op = Cur.Text; int ln = Cur.Line; i++;
            l = At(new Binary(op, l, ParseMul()), ln);
        }
        return l;
    }

    Expr ParseMul()
    {
        var l = ParseUnary();
        while (Cur.Kind == TK.Op && Cur.Text is "*" or "/" or "\\" or ".*" or "./" or ".\\")
        {
            string op = Cur.Text; int ln = Cur.Line; i++;
            l = At(new Binary(op, l, ParseUnary()), ln);
        }
        return l;
    }

    Expr ParseUnary()
    {
        if (Cur.Kind == TK.Op && Cur.Text is "+" or "-" or "~")
        {
            if (Cur.Text == "~" && (IsOpAt(1, ",") || IsOpAt(1, "]")))
            {
                int l0 = Cur.Line; i++;
                return At(new Tilde(), l0);
            }
            string op = Cur.Text; int ln = Cur.Line; i++;
            return At(new Unary(op, ParseUnary()), ln);
        }
        return ParsePower();
    }

    Expr ParsePower()
    {
        var l = ParsePostfix();
        while (true)
        {
            if (IsOp("^") || IsOp(".^"))
            {
                string op = Cur.Text; int ln = Cur.Line; i++;
                l = At(new Binary(op, l, ParsePowerOperand()), ln);
            }
            else if (IsOp("'") || IsOp(".'"))
            {
                string op = Cur.Text; int ln = Cur.Line; i++;
                l = At(new Postfix(op, l), ln);
            }
            else return l;
        }
    }

    // exponent: allows prefix + - ~ (2^-1), binds tighter than the surrounding binary operators
    Expr ParsePowerOperand()
    {
        if (Cur.Kind == TK.Op && Cur.Text is "+" or "-" or "~")
        {
            string op = Cur.Text; int ln = Cur.Line; i++;
            return At(new Unary(op, ParsePowerOperand()), ln);
        }
        return ParsePostfix();
    }

    Expr ParsePostfix()
    {
        var e = ParsePrimary();
        while (true)
        {
            int ln = Cur.Line;
            if (IsOp("("))
            {
                i++;
                var args = ParseArgs(")");
                e = At(new IndexExpr(e, args), ln);
            }
            else if (IsOp("{"))
            {
                i++;
                var args = ParseArgs("}");
                e = At(new CellIndex(e, args), ln);
            }
            else if (IsOp(".") && !Cur.SpaceBefore)
            {
                if (PeekTok().Kind == TK.Ident || PeekTok().Kind == TK.Keyword)
                {
                    string n = PeekTok().Text; i += 2;
                    e = At(new Field(e, n), ln);
                }
                else if (IsOpAt(1, "("))
                {
                    i += 2;
                    var ne = ParseExpr();
                    ExpectOp(")");
                    e = At(new DynField(e, ne), ln);
                }
                else break;
            }
            else break;
        }
        return e;
    }

    List<Expr> ParseArgs(string close)
    {
        var args = new List<Expr>();
        while (true)
        {
            while (Cur.Kind == TK.Newline) i++;
            if (IsOp(close)) { i++; return args; }
            if (IsOp(",")) { i++; continue; }
            if (IsOp(":") && (IsOpAt(1, ",") || IsOpAt(1, close)))
            {
                int ln = Cur.Line; i++;
                args.Add(At(new ColonAll(), ln));
            }
            else args.Add(ParseExpr());
            if (!IsOp(",") && !IsOp(close)) throw Err($"expected ',' or '{close}' but found '{Describe(Cur)}'");
        }
    }

    Expr ParsePrimary()
    {
        var tk = Cur;
        int line = tk.Line;
        switch (tk.Kind)
        {
            case TK.Num: i++; return At(new NumLit(tk.Num, tk.Imag), line);
            case TK.Str: i++; return At(new StrLit(tk.Text, tk.Dq), line);
            case TK.Ident: i++; return At(new Id(tk.Text), line);
            case TK.EndIdx: i++; return At(new EndKw(), line);
        }
        if (tk.Kind == TK.Op)
        {
            switch (tk.Text)
            {
                case "(":
                {
                    i++;
                    var e = ParseExpr();
                    ExpectOp(")");
                    // parenthesised expression is a value, never an lvalue / cs-list
                    return At(new Postfix("()", e), line);
                }
                case "[": i++; return At(new MatrixLit(ParseRows("]")), line);
                case "{": i++; return At(new CellLit(ParseRows("}")), line);
                case "@": return ParseHandle();
                case ":": i++; return At(new ColonAll(), line);
            }
        }
        throw Err($"unexpected '{Describe(tk)}'");
    }

    Expr ParseHandle()
    {
        int line = Cur.Line;
        i++; // @
        if (IsOp("("))
        {
            i++;
            var ps = new List<string>();
            while (!IsOp(")"))
            {
                if (IsOp(",")) { i++; continue; }
                if (Cur.Kind == TK.Ident) ps.Add(Cur.Text);
                else if (IsOp("~")) ps.Add("~");
                else throw Err("invalid anonymous function parameter list");
                i++;
            }
            i++;
            var body = ParseExpr();
            return At(new AnonFunc(ps, body), line);
        }
        if (Cur.Kind != TK.Ident) throw Err("invalid function handle");
        string n = Cur.Text; i++;
        while (IsOp(".") && PeekTok().Kind == TK.Ident) { n += "." + PeekTok().Text; i += 2; }
        return At(new FuncHandle(n), line);
    }

    List<List<Expr>> ParseRows(string close)
    {
        var rows = new List<List<Expr>>();
        var row = new List<Expr>();
        while (true)
        {
            if (Cur.Kind == TK.Eof) throw Err($"missing '{close}'");
            if (Cur.Kind == TK.Newline) { i++; continue; }
            if (IsOp(close)) { i++; if (row.Count > 0) rows.Add(row); return rows; }
            if (IsOp(";")) { i++; if (row.Count > 0) { rows.Add(row); row = new(); } continue; }
            if (IsOp(",")) { i++; continue; }
            row.Add(ParseExpr());
        }
    }
}



