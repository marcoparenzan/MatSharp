using MatSharpLib.Lexing;
using MatSharpLib.Parsing;
using MatSharpLib.Runtime;

namespace MatSharpLib.Interpretation;

public delegate MValue[] BuiltinFn(Interp it, MValue[] args, int nargout);

public enum Flow { Next, Break, Continue, Return }

public sealed class Scope
{
    public readonly Dictionary<string, MValue> Vars = new();
    /// <summary>Names redirected to shared storage (global / persistent): name → the dictionary that holds the value.</summary>
    public Dictionary<string, Dictionary<string, MValue>>? Linked;
    public FuncDef? Func;
    public string Name = "";
    public int Nargin, Nargout;
}

/// <summary>Tree-walking evaluator. Values follow MATLAB semantics (copy-on-write through <see cref="MValue.Bind"/>).</summary>
public sealed partial class Interp
{
    public TextWriter Out { get; set; } = Console.Out;
    public TextWriter Err { get; set; } = Console.Error;

    public readonly Dictionary<string, BuiltinFn> Builtins = new();
    public readonly Dictionary<string, FuncDef> Functions = new();
    public readonly Dictionary<string, MValue> Globals = new();
    public List<string> SearchPaths { get; } = new();
    public Random Rng { get; set; } = new(42);

    readonly Scope baseScope = new() { Name = "base" };
    Scope scope;
    int depth;
    public const int MaxDepth = 256;
    readonly Dictionary<string, Program?> fileCache = new();
    public string? LastError;
    readonly Action<string> warningSink;
    internal double LastTic;
    internal bool LongFormat;
    readonly Func<bool> formatProvider;

    struct EndCtx { public MValue Base; public int Pos, N; }
    readonly List<EndCtx> endStack = new();

    public Interp()
    {
        scope = baseScope;
        warningSink = msg => Err.Write("Warning: " + msg + "\n");
        formatProvider = () => LongFormat;
        BuiltinRegistry.RegisterAll(this);
    }

    public Scope CurrentScope => scope;
    public Scope BaseScope => baseScope;

    // ---------------------------------------------------------------- variables
    public bool TryGetVar(string name, out MValue v)
    {
        var s = scope;
        if (s.Linked != null && s.Linked.TryGetValue(name, out var store)) return store.TryGetValue(name, out v!);
        return s.Vars.TryGetValue(name, out v!);
    }

    public MValue? GetVar(string name) => TryGetVar(name, out var v) ? v : null;

    public void SetVar(string name, MValue v)
    {
        var s = scope;
        Dictionary<string, MValue> store = s.Linked != null && s.Linked.TryGetValue(name, out var st) ? st : s.Vars;
        if (store.TryGetValue(name, out var old) && ReferenceEquals(old, v)) return;
        MValue.Bind(v);
        store[name] = v;
    }

    public void ClearVar(string name)
    {
        scope.Vars.Remove(name);
        scope.Linked?.Remove(name);
    }

    // ---------------------------------------------------------------- running
    public void Run(Program prog)
    {
        var previous = Ops.ScopedWarning;
        var previousFormat = Display.FormatProvider;
        Ops.ScopedWarning = warningSink;
        Display.FormatProvider = formatProvider;
        EnterCall();
        try
        {
            CheckDeadline();
            Hoist(prog.Body);
            Exec(prog.Body);
        }
        finally
        {
            LeaveCall();
            Display.FormatProvider = previousFormat;
            Ops.ScopedWarning = previous;
        }
    }

    void Hoist(List<Stmt> body)
    {
        foreach (var s in body) if (s is FuncDef f) Functions[f.Name] = f;
    }

    public Flow Exec(List<Stmt> body)
    {
        for (int i = 0; i < body.Count; i++)
        {
            var f = ExecStmt(body[i]);
            if (f != Flow.Next) return f;
        }
        return Flow.Next;
    }

    static bool TagLine(MatException ex, int line)
    {
        if (ex.Data["line"] == null) ex.Data["line"] = line;
        return false;
    }

    Flow ExecStmt(Stmt st)
    {
        CheckDeadline();
        try
        {
            return ExecStmtCore(st);
        }
        catch (MatException ex) when (TagLine(ex, st.Line)) { throw; }
    }

    Flow ExecStmtCore(Stmt st)
    {
        switch (st)
        {
            case ExprStmt es: ExecExprStmt(es); return Flow.Next;
            case Assign a: ExecAssign(a); return Flow.Next;
            case OpAssign oa:
            {
                var rhs = new Binary(oa.Op, oa.Target, oa.Rhs) { Line = oa.Line };
                ExecAssign(new Assign(new List<Expr?> { oa.Target }, rhs, oa.Print) { Line = oa.Line });
                return Flow.Next;
            }
            case If s:
            {
                foreach (var (cond, body) in s.Clauses)
                    if (Truth(Eval(cond))) return Exec(body);
                return s.Else != null ? Exec(s.Else) : Flow.Next;
            }
            case While w:
            {
                while (Truth(Eval(w.Cond)))
                {
                    CheckDeadline();
                    var f = Exec(w.Body);
                    if (f == Flow.Break) break;
                    if (f == Flow.Return) return f;
                }
                return Flow.Next;
            }
            case DoUntil d:
            {
                do
                {
                    CheckDeadline();
                    var f = Exec(d.Body);
                    if (f == Flow.Break) break;
                    if (f == Flow.Return) return f;
                } while (!Truth(Eval(d.Cond)));
                return Flow.Next;
            }
            case Block blk: return Exec(blk.Body);
            case For fr: return ExecFor(fr);
            case Switch sw: return ExecSwitch(sw);
            case Try t: return ExecTry(t);
            case Unwind u:
            {
                Flow f;
                try { f = Exec(u.Body); }
                finally { Exec(u.Cleanup); }
                return f;
            }
            case GlobalDecl g:
                foreach (var n in g.Names)
                {
                    if (!Globals.ContainsKey(n)) { var e = Mat.Empty(); MValue.Bind(e); Globals[n] = e; }
                    (scope.Linked ??= new())[n] = Globals;
                    scope.Vars.Remove(n);
                }
                return Flow.Next;
            case PersistentDecl p:
            {
                var store = scope.Func?.Persist ?? scope.Vars;
                foreach (var (n, init) in p.Vars)
                {
                    if (!store.ContainsKey(n))
                    {
                        var v = init != null ? Eval(init) : Mat.Empty();
                        MValue.Bind(v);
                        store[n] = v;
                    }
                    (scope.Linked ??= new())[n] = store;
                }
                return Flow.Next;
            }
            case Break: return Flow.Break;
            case Continue: return Flow.Continue;
            case Return: return Flow.Return;
            case FuncDef fd: Functions[fd.Name] = fd; return Flow.Next;
            case CommandStmt c:
            {
                var args = c.Args.Select(x => (MValue)Mat.Str(x)).ToArray();
                CallNamed(c.Name, args, 0);
                return Flow.Next;
            }
        }
        throw new MatException($"Unsupported statement {st.GetType().Name}");
    }

    public static bool Truth(MValue v)
    {
        if (v is Mat m) return m.IsTrue();
        throw new MatException("MATLAB:nonLogicalConversion", $"Conversion to logical from {v.ClassName} is not possible.");
    }

    void ExecExprStmt(ExprStmt es)
    {
        if (es.E is Id id && TryGetVar(id.Name, out var v))
        {
            if (es.Print) Out.Write(Display.Show(id.Name, v));
            return;
        }
        var vals = EvalMulti(es.E, 0);
        bool isCs = es.E is CellIndex or Field or DynField;
        foreach (var x in vals)
        {
            SetVar("ans", x);
            if (es.Print) Out.Write(Display.Show("ans", x));
            if (!isCs) break;
        }
    }

    // ---------------------------------------------------------------- assignment
    void ExecAssign(Assign a)
    {
        int nt = a.Targets.Count;
        if (nt == 1 && a.Targets[0] is { } t0)
        {
            // x(idx) = []  deletes
            if (a.Rhs is MatrixLit { Rows.Count: 0 } && t0 is IndexExpr)
            {
                AssignPath(t0, Mat.Empty(), deleting: true);
            }
            else
            {
                AssignPath(t0, Eval(a.Rhs), false);
            }
            if (a.Print) PrintTarget(t0);
            return;
        }

        var results = EvalMulti(a.Rhs, nt);
        if (results.Count < CountNeeded(a.Targets))
        {
            if (results.Count == 0) throw new MatException("MATLAB:UndefinedFunction", "Value on the right hand side of the assignment not defined.");
            throw new MatException("MATLAB:nargoutchk:tooManyOutputs", "Too many output arguments requested; the right-hand side returned fewer values than the number of targets.");
        }
        for (int i = 0; i < nt; i++)
        {
            if (a.Targets[i] is not { } t) continue;
            AssignPath(t, results[i], false);
            if (a.Print) PrintTarget(t);
        }
    }

    static int CountNeeded(List<Expr?> ts)
    {
        int last = -1;
        for (int i = 0; i < ts.Count; i++) if (ts[i] != null) last = i;
        return last + 1;
    }

    void PrintTarget(Expr t)
    {
        var root = RootName(t);
        if (root != null && TryGetVar(root, out var v)) Out.Write(Display.Show(root, v));
    }

    static string? RootName(Expr e) => e switch
    {
        Id i => i.Name,
        IndexExpr x => RootName(x.Target),
        CellIndex x => RootName(x.Target),
        Field x => RootName(x.Target),
        DynField x => RootName(x.Target),
        _ => null,
    };

    abstract record Acc;
    sealed record ParenAcc(List<Expr> Args) : Acc;
    sealed record BraceAcc(List<Expr> Args) : Acc;
    sealed record FieldAcc(string? Name, Expr? Dyn) : Acc;

    void AssignPath(Expr target, MValue rhs, bool deleting)
    {
        if (target is Id id) { SetVar(id.Name, rhs); return; }

        // A(idx) = rhs on a plain variable: no accessor chain needed, and scalar stores into an unshared matrix are done in place
        if (target is IndexExpr { Target: Id rid } fix && !deleting)
        {
            var cur0 = GetVar(rid.Name);
            var cc = cur0 ?? Mat.Empty();
            var idx = IndexArgs(fix.Args, cc);
            if (cur0 is Mat { Shared: false, Im: null } cm && rhs is Mat { Re.Length: 1, Im: null } rs
                && (cm.Class == rs.Class || (cm.Class == MClass.Double && rs.Class is MClass.Logical or MClass.Char)))
            {
                int off = ScalarOffset(cm, idx);
                if (off >= 0) { cm.Re[off] = rs.Re[0]; return; }
            }
            SetVar(rid.Name, deleting ? Indexer.Delete(cc, idx) : Indexer.Assign(Excl(cc), idx, rhs));
            return;
        }
        var chain = new List<Acc>();
        var root = Flatten(target, chain);
        TryGetVar(root, out var cur);
        var res = AssignInto(cur, chain, 0, rhs, deleting);
        SetVar(root, res);
    }

    // linear offset for A(i) / A(i,j) with in-range positive integer scalars, or -1
    static int ScalarOffset(Mat m, MValue[] idx)
    {
        if (idx.Length == 1)
        {
            if (idx[0] is Mat { Re.Length: 1, Class: MClass.Double } a)
            {
                double d = a.Re[0]; int k = (int)d;
                if (k == d && k >= 1 && k <= m.Re.Length) return k - 1;
            }
        }
        else if (idx.Length == 2 && m.Dims.Length == 2)
        {
            if (idx[0] is Mat { Re.Length: 1, Class: MClass.Double } a && idx[1] is Mat { Re.Length: 1, Class: MClass.Double } b)
            {
                double d1 = a.Re[0], d2 = b.Re[0]; int r = (int)d1, c = (int)d2;
                if (r == d1 && c == d2 && r >= 1 && c >= 1 && r <= m.Dims[0] && c <= m.Dims[1]) return (c - 1) * m.Dims[0] + r - 1;
            }
        }
        return -1;
    }
    static string Flatten(Expr e, List<Acc> chain)
    {
        switch (e)
        {
            case Id i: return i.Name;
            case IndexExpr x: { var r = Flatten(x.Target, chain); chain.Add(new ParenAcc(x.Args)); return r; }
            case CellIndex x: { var r = Flatten(x.Target, chain); chain.Add(new BraceAcc(x.Args)); return r; }
            case Field x: { var r = Flatten(x.Target, chain); chain.Add(new FieldAcc(x.Name, null)); return r; }
            case DynField x: { var r = Flatten(x.Target, chain); chain.Add(new FieldAcc(null, x.Name)); return r; }
        }
        throw new MatException("Invalid assignment target.");
    }

    static MValue Excl(MValue v) => v.Shared ? v.Clone() : v;

    MValue[] IndexArgs(List<Expr> args, MValue cur) => EvalArgs(args, cur, forIndexing: true).ToArray();

    MValue AssignInto(MValue? cur, List<Acc> chain, int k, MValue rhs, bool deleting)
    {
        if (k == chain.Count) return rhs;
        bool last = k == chain.Count - 1;
        var acc = chain[k];

        switch (acc)
        {
            case FieldAcc fa:
            {
                string name = fa.Name ?? FieldName(Eval(fa.Dyn!));
                if (cur is MObject handle)
                {
                    if (last) handle.SetMember(name, rhs);
                    else
                    {
                        var inner = handle.GetMember(name);
                        var changed = AssignInto(inner, chain, k + 1, rhs, deleting);
                        if (!ReferenceEquals(inner, changed)) handle.SetMember(name, changed);
                    }
                    return handle;
                }
                MStruct s;
                if (cur == null || (cur is Mat { Numel: 0 })) s = new MStruct();
                else if (cur is MStruct cs) s = (MStruct)Excl(cs);
                else throw new MatException("MATLAB:Struct:NonStructAssignment", "Scalar structure required for this assignment.");
                if (s.Numel != 1) throw new MatException("MATLAB:Struct:ArrayFieldAssignment", "Incorrect number of right hand side elements in dot name assignment. Missing [] around left hand side.");
                MValue? child = s.Has(name) ? s.Get(name) : null;
                var nc = AssignInto(child, chain, k + 1, rhs, deleting);
                s.Set(name, nc);
                return s;
            }
            case ParenAcc pa:
            {
                MValue c = cur ?? Mat.Empty();
                if (last)
                {
                    var idx = IndexArgs(pa.Args, c);
                    if (deleting) return Indexer.Delete(c, idx);
                    // wrong-kind assignment into a [] placeholder keeps the placeholder semantics of Indexer.Assign
                    return Indexer.Assign(Excl(c), idx, rhs);
                }
                else
                {
                    var idx = IndexArgs(pa.Args, c);
                    MValue? elem = null;
                    try { elem = Indexer.Read(c, idx); }
                    catch (MatException) { elem = null; }
                    if (elem != null && elem is MStruct es0 && es0.Numel != 1) elem = null;
                    if (elem is Mat { Numel: 0 }) elem = null;
                    // a struct-array element is addressed by s(i).f: start from an empty struct
                    MValue baseC = c;
                    if (chain[k + 1] is FieldAcc && c is Mat { Numel: 0 }) baseC = new MStruct(new[] { 0, 0 });
                    var ne = AssignInto(elem, chain, k + 1, rhs, deleting);
                    return Indexer.Assign(Excl(baseC), idx, ne);
                }
            }
            case BraceAcc ba:
            {
                MCell c;
                if (cur == null || cur is Mat { Numel: 0 }) c = new MCell(new[] { 0, 0 }, Array.Empty<MValue>());
                else if (cur is MCell cc) c = (MCell)Excl(cc);
                else throw new MatException("MATLAB:cellAssign", "Cell contents assignment to a non-cell array object.");
                var idx = IndexArgs(ba.Args, c);
                MValue? elem = null;
                if (!last)
                {
                    try
                    {
                        if (Indexer.Read(c, idx) is MCell { Numel: 1 } oc) elem = oc.Data[0];
                    }
                    catch (MatException) { elem = null; }
                }
                var ne = AssignInto(elem, chain, k + 1, rhs, deleting);
                var wrapped = new MCell(Mat.D11, new[] { ne });
                return Indexer.Assign(c, idx, wrapped);
            }
        }
        throw new InvalidOperationException();
    }

    static string FieldName(MValue v) =>
        v is Mat { IsChar: true } m ? m.AsString() : throw new MatException("MATLAB:Struct:DynamicFieldName", "Dynamic structure reference must evaluate to a valid field name.");

    // ---------------------------------------------------------------- control flow
    Flow ExecFor(For fr)
    {
        void Assign1(MValue v)
        {
            if (fr.Var is Id id) SetVar(id.Name, v); else AssignPath(fr.Var, v, false);
        }

        if (fr.Iter is ColonRange { } rg)
        {
            var a = Eval(rg.Start) as Mat; var b = Eval(rg.Stop) as Mat; var sp = rg.Step != null ? Eval(rg.Step) as Mat : null;
            if (a is { Re.Length: 1, IsReal: true } && b is { Re.Length: 1, IsReal: true } && (sp == null || sp is { Re.Length: 1, IsReal: true })
                && !a.IsInteger && !b.IsInteger && (sp == null || !sp.IsInteger))
            {
                double st = sp?.Re[0] ?? 1;
                int n = Ops.RangeCount(a.Re[0], st, b.Re[0]);
                double a0 = a.Re[0];
                double b0 = b.Re[0];
                for (int i = 0; i < n; i++)
                {
                    double x = a0 + i * st;
                    if (i == n - 1 && ((st > 0 && x > b0) || (st < 0 && x < b0))) x = b0;
                    CheckDeadline();
                    Assign1(Mat.Scalar(x));
                    var f = Exec(fr.Body);
                    if (f == Flow.Break) break;
                    if (f == Flow.Return) return f;
                }
                return Flow.Next;
            }
        }

        var it = Eval(fr.Iter);
        if (it.Numel == 0 && !(it is MCell)) return Flow.Next;
        int cols = it.Cols;
        int rows = it.Rows;
        for (int c = 0; c < cols; c++)
        {
            MValue item;
            if (it is Mat m && rows == 1) item = new Mat(m.Class, Mat.D11, new[] { m.Re[c] }, m.Im != null ? new[] { m.Im[c] } : null);
            else
            {
                var offs = new int[rows];
                for (int r = 0; r < rows; r++) offs[r] = c * rows + r;
                item = it.Gather(offs, new[] { rows, 1 });
            }
            CheckDeadline();
            Assign1(item);
            var f = Exec(fr.Body);
            if (f == Flow.Break) break;
            if (f == Flow.Return) return f;
        }
        return Flow.Next;
    }

    Flow ExecSwitch(Switch sw)
    {
        var subject = Eval(sw.Subject);
        foreach (var (match, body) in sw.Cases)
        {
            var cv = Eval(match);
            if (SwitchMatch(subject, cv)) return Exec(body);
        }
        return sw.Otherwise != null ? Exec(sw.Otherwise) : Flow.Next;
    }

    static bool SwitchMatch(MValue subject, MValue c)
    {
        if (c is MCell cell) return cell.Data.Any(x => SwitchMatch(subject, x));
        if (subject is not Mat s || c is not Mat m) return false;
        if (s.IsChar || m.IsChar)
        {
            if (!(s.IsChar && m.IsChar)) return false;
            return s.AsString() == m.AsString() && Dm.Eq(s.Dims, m.Dims) || (s.Numel == 0 && m.Numel == 0);
        }
        if (s.Numel == 0 && m.Numel == 0) return true;
        if (s.Numel != 1 || m.Numel != 1) return false;
        return s.Re[0] == m.Re[0];
    }

    Flow ExecTry(Try t)
    {
        var savedScope = scope;
        int savedDepth = depth;
        int savedEnd = endStack.Count;
        try
        {
            return Exec(t.Body);
        }
        catch (MatException ex)
        {
            scope = savedScope; depth = savedDepth;
            endStack.RemoveRange(savedEnd, endStack.Count - savedEnd);
            LastError = ex.Message;
            if (t.Ident != null) SetVar(t.Ident, MakeException(ex));
            return Exec(t.Catch);
        }
    }

    public static MStruct MakeException(MatException ex)
    {
        var s = new MStruct { TypeName = "MException" };
        s.Set("identifier", Mat.Str(ex.Identifier));
        s.Set("message", Mat.Str(ex.Message));
        var stack = new MStruct();
        stack.Set("file", Mat.Str(""));
        stack.Set("name", Mat.Str(""));
        stack.Set("line", Mat.Scalar(ex.Data["line"] is int l ? l : 0));
        s.Set("stack", stack);
        return s;
    }

    // ---------------------------------------------------------------- expressions
    public MValue Eval(Expr e)
    {
        switch (e)
        {
            case NumLit n:
                if (n.Cached == null)
                {
                    var c = n.Imag ? Mat.Cplx(0, n.Value) : Mat.Scalar(n.Value);
                    c.Bound = c.Shared = true;
                    n.Cached = c;
                }
                return n.Cached;
            case StrLit s:
                if (s.Cached == null)
                {
                    var c = Mat.Str(s.Value, s.Dq);
                    c.Bound = c.Shared = true;
                    s.Cached = c;
                }
                return s.Cached;
            case Id id:
                if (TryGetVar(id.Name, out var v)) return v;
                return First(CallNamed(id.Name, Array.Empty<MValue>(), 1), id.Name);
            case ColonAll: return MColon.I;
            case EndKw: return EndValue();
            case Unary u:
            {
                var x = Eval(u.E);
                return Ops.Unary(u.Op, x);
            }
            case Binary b: return EvalBinary(b);
            case Postfix p:
            {
                var x = Eval(p.E);
                if (p.Op == "()") return x;
                return Ops.Transpose(x, p.Op == "'");
            }
            case ColonRange r: return EvalRange(r);
            case MatrixLit m: return EvalMatrix(m);
            case CellLit c: return EvalCellLit(c);
            case AnonFunc af: return MakeAnon(af);
            case FuncHandle fh: return new MFunc(fh.Name);
            case IndexExpr ix when ix.Target is Id tid && TryGetVar(tid.Name, out var bv) && bv is not MFunc:
                return IndexSingle(bv, ix.Args);
            case Tilde: throw new MatException("Invalid use of '~'.");
        }
        var l = EvalMulti(e, 1);
        if (l.Count == 0) throw new MatException("MATLAB:UndefinedFunction", "Value on the right hand side of the assignment not defined.");
        return l[0];
    }

    static MValue First(MValue[] vals, string what)
    {
        if (vals.Length == 0) throw new MatException("MATLAB:UndefinedFunction", $"Value on the right hand side of the assignment not defined ('{what}' returned no value).");
        return vals[0];
    }

    MValue EvalBinary(Binary b)
    {
        switch (b.Op)
        {
            case "&&":
            {
                var l = Eval(b.L);
                if (!ShortTruth(l, "&&")) return Mat.Bool(false);
                return Mat.Bool(ShortTruth(Eval(b.R), "&&"));
            }
            case "||":
            {
                var l = Eval(b.L);
                if (ShortTruth(l, "||")) return Mat.Bool(true);
                return Mat.Bool(ShortTruth(Eval(b.R), "||"));
            }
        }
        var x = Eval(b.L);
        var y = Eval(b.R);
        return Ops.Binary(b.Op, x, y);
    }

    static bool ShortTruth(MValue v, string op)
    {
        if (v is Mat m)
        {
            if (m.Numel == 0) throw new MatException("MATLAB:nonLogicalConversion", $"Operands to the {op} operator must be convertible to logical scalar values.");
            return m.IsTrue();
        }
        throw new MatException("MATLAB:nonLogicalConversion", $"Operands to the {op} operator must be convertible to logical scalar values.");
    }

    MValue EndValue()
    {
        if (endStack.Count == 0) throw new MatException("MATLAB:end:invalidContext", "'end': nonconformant arguments (end is only valid inside an index).");
        var c = endStack[^1];
        var d = c.Base.Dims;
        if (c.N == 1) return Mat.Scalar(c.Base.Numel);
        if (c.Pos < c.N - 1) return Mat.Scalar(c.Pos < d.Length ? d[c.Pos] : 1);
        int p = 1;
        for (int i = c.Pos; i < d.Length; i++) p *= d[i];
        return Mat.Scalar(p);
    }

    MValue EvalRange(ColonRange r)
    {
        var a = Eval(r.Start);
        var s = r.Step != null ? Eval(r.Step) : null;
        var b = Eval(r.Stop);
        if (a is not Mat am || b is not Mat bm || (s != null && s is not Mat))
            throw new MatException("MATLAB:colon:nonNumeric", "Colon operands must be real numeric scalars.");
        if (am.Numel == 0 || bm.Numel == 0 || (s != null && s.Numel == 0))
            return new Mat(MClass.Double, new[] { 1, 0 }, Array.Empty<double>());
        double st = s != null ? ((Mat)s).Re[0] : 1;
        var res = Ops.MakeRange(am.Re[0], st, bm.Re[0]);
        MClass rc = am.IsInteger ? am.Class : bm.IsInteger ? bm.Class : MClass.Double;
        if (rc != MClass.Double) res = res.ConvertTo(rc);
        return res;
    }

    MValue EvalMatrix(MatrixLit m)
    {
        if (m.Rows.Count == 0) return Mat.Empty();
        var rows = new List<MValue>(m.Rows.Count);
        foreach (var row in m.Rows)
        {
            var items = new List<MValue>(row.Count);
            foreach (var el in row)
            {
                if (el is CellIndex or Field or DynField) items.AddRange(EvalMulti(el, 1));
                else items.Add(Eval(el));
            }
            // fast path: all real double scalars
            bool simple = items.Count > 0;
            foreach (var x in items) if (!(x is Mat { Re.Length: 1, Im: null, Class: MClass.Double })) { simple = false; break; }
            if (simple && items.Count > 1)
            {
                var d = new double[items.Count];
                for (int i = 0; i < d.Length; i++) d[i] = ((Mat)items[i]).Re[0];
                rows.Add(new Mat(MClass.Double, new[] { 1, d.Length }, d));
            }
            else rows.Add(items.Count == 1 ? items[0] : items.Count == 0 ? Mat.Empty() : Ops.HorzCat(items));
        }
        if (rows.Count == 1)
        {
            var only = rows[0];
            // a bare '[x]' yields a copy-safe value
            return only;
        }
        return Ops.VertCat(rows);
    }

    MValue EvalCellLit(CellLit c)
    {
        if (c.Rows.Count == 0) return new MCell(new[] { 0, 0 }, Array.Empty<MValue>());
        var rows = new List<MValue>();
        foreach (var row in c.Rows)
        {
            var items = new List<MValue>();
            foreach (var el in row)
            {
                if (el is CellIndex or Field or DynField) items.AddRange(EvalMulti(el, 1));
                else items.Add(Eval(el));
            }
            // concatenating cells inside braces nests them, except via cs-lists which already expanded
            var elems = items.Select(x => { MValue.Bind(x); return x; }).ToArray();
            rows.Add(new MCell(new[] { elems.Length == 0 ? 0 : 1, elems.Length }, elems));
        }
        if (rows.Count == 1) return rows[0];
        return Ops.VertCat(rows.Where(r => r.Numel > 0).ToList());
    }

    MValue MakeAnon(AnonFunc af)
    {
        if (af.Free == null)
        {
            var ids = new HashSet<string>();
            Unparser.CollectIds(af.Body, ids);
            foreach (var p in af.Params) ids.Remove(p);
            af.Free = ids.ToArray();
        }
        var cap = new Dictionary<string, MValue>();
        foreach (var n in af.Free)
            if (TryGetVar(n, out var v)) { MValue.Bind(v); v.Shared = true; cap[n] = v; }
        return new MFunc(af, cap) { Text = Unparser.AnonText(af) };
    }

    // ---------------------------------------------------------------- multi-value evaluation
    public List<MValue> EvalMulti(Expr e, int nargout)
    {
        switch (e)
        {
            case Id id:
            {
                if (TryGetVar(id.Name, out var v)) return new List<MValue>(1) { v };
                return CallNamed(id.Name, Array.Empty<MValue>(), nargout).ToList();
            }
            case IndexExpr ix:
            {
                if (ix.Target is Id tid)
                {
                    if (TryGetVar(tid.Name, out var bv))
                    {
                        if (bv is MFunc f0) return CallFunc(f0, EvalArgs(ix.Args, null, false).ToArray(), nargout).ToList();
                        return new List<MValue>(1) { IndexSingle(bv, ix.Args) };
                    }
                    return CallNamed(tid.Name, EvalArgs(ix.Args, null, false).ToArray(), nargout).ToList();
                }
                if (DottedName(ix.Target) is { } dn && !IsVariableRoot(ix.Target))
                    return CallNamed(dn, EvalArgs(ix.Args, null, false).ToArray(), nargout).ToList();
                List<MValue> bases;
                if (ix.Target is Field member && IsVariableRoot(member.Target))
                {
                    var owner = Eval(member.Target);
                    if (owner is MObject handle && handle.HasMethod(member.Name))
                        return handle.Invoke(member.Name, EvalArgs(ix.Args, null, false).ToArray(), nargout).ToList();
                    bases = GetField(owner, member.Name);
                }
                else bases = EvalMulti(ix.Target, 1);
                if (bases.Count == 0) throw new MatException("Indexing produced no results.");
                var bse = bases[0];
                if (bse is MFunc f) return CallFunc(f, EvalArgs(ix.Args, null, false).ToArray(), nargout).ToList();
                return new List<MValue>(1) { IndexSingle(bse, ix.Args) };
            }
            case CellIndex ci:
            {
                var bse = Eval(ci.Target);
                if (bse is not MCell cell)
                    throw new MatException("MATLAB:cellRefFromNonCell", $"'{{' undefined for arguments of type '{bse.ClassName}'. Brace indexing is not supported for variables of this type.");
                var idx = EvalArgs(ci.Args, bse, true).ToArray();
                var sub = (MCell)Indexer.Read(cell, idx);
                return new List<MValue>(sub.Data);
            }
            case Field fe:
            {
                if (DottedName(fe) is { } dn2 && !IsVariableRoot(fe) && HasFunction(dn2))
                    return CallNamed(dn2, Array.Empty<MValue>(), nargout).ToList();
                var bse = Eval(fe.Target);
                return GetField(bse, fe.Name);
            }
            case DynField df:
            {
                var bse = Eval(df.Target);
                return GetField(bse, FieldName(Eval(df.Name)));
            }
            case Postfix { Op: "()" } pp when pp.E is IndexExpr or CellIndex or Field:
                return new List<MValue>(1) { Eval(pp.E) };
        }
        return new List<MValue>(1) { Eval(e) };
    }

    bool IsVariableRoot(Expr e) => e switch
    {
        Id i => TryGetVar(i.Name, out _),
        Field f => IsVariableRoot(f.Target),
        _ => true,
    };

    static string? DottedName(Expr e) => e switch
    {
        Id i => i.Name,
        Field f when DottedName(f.Target) is { } p => p + "." + f.Name,
        _ => null,
    };

    static List<MValue> GetField(MValue b, string name)
    {
        if (b is MObject handle) return new List<MValue>(1) { handle.GetMember(name) };
        if (b is MStruct s)
        {
            if (!s.Has(name)) throw new MatException("MATLAB:nonExistentField", $"Unrecognized field name \"{name}\".");
            return new List<MValue>(s.Vals[name]);
        }
        throw new MatException("MATLAB:nonStrucReference", $"Dot indexing is not supported for variables of this type ({b.ClassName}).");
    }

    MValue IndexSingle(MValue b, List<Expr> args)
    {
        // fast paths for the dominant cases: A(i) and A(i,j) with scalar real indices
        if (b is Mat m && args.Count is 1 or 2 && args.All(a => a is not ColonAll))
        {
            if (args.Count == 1)
            {
                var ix = EvalIndexArg(args[0], b, 0, 1);
                if (ix is Mat { Re.Length: 1, Class: MClass.Double } im)
                {
                    double d = im.Re[0]; int k = (int)d;
                    if (k == d && k >= 1 && k <= m.Re.Length) return ElemAt(m, k - 1);
                }
                return Indexer.Read(b, new[] { ix });
            }
            else
            {
                var i1 = EvalIndexArg(args[0], b, 0, 2); var i2 = EvalIndexArg(args[1], b, 1, 2);
                if (i1 is Mat { Re.Length: 1, Class: MClass.Double } a1 && i2 is Mat { Re.Length: 1, Class: MClass.Double } a2 && m.Dims.Length == 2)
                {
                    double d1 = a1.Re[0], d2 = a2.Re[0]; int r = (int)d1, c = (int)d2;
                    if (r == d1 && c == d2 && r >= 1 && c >= 1 && r <= m.Dims[0] && c <= m.Dims[1]) return ElemAt(m, (c - 1) * m.Dims[0] + r - 1);
                }
                return Indexer.Read(b, new[] { i1, i2 });
            }
        }
        var idx = EvalArgs(args, b, true).ToArray();
        return Indexer.Read(b, idx);
    }

    // one index operand evaluated with 'end' bound to the indexed value
    MValue EvalIndexArg(Expr a, MValue b, int pos, int n)
    {
        endStack.Add(new EndCtx { Base = b, Pos = pos, N = n });
        try { return Eval(a); }
        finally { endStack.RemoveAt(endStack.Count - 1); }
    }
    static Mat ElemAt(Mat m, int k) =>
        new(m.Class, Mat.D11, new[] { m.Re[k] }, m.Im != null && m.Im[k] != 0 ? new[] { m.Im[k] } : null);

    List<MValue> EvalArgs(List<Expr> args, MValue? endBase, bool forIndexing)
    {
        var res = new List<MValue>(args.Count);
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is ColonAll) { res.Add(forIndexing ? MColon.I : Mat.Str(":")); continue; }
            if (endBase != null) endStack.Add(new EndCtx { Base = endBase, Pos = i, N = args.Count });
            try
            {
                if (a is CellIndex or Field or DynField) res.AddRange(EvalMulti(a, 1));
                else res.Add(Eval(a));
            }
            finally
            {
                if (endBase != null) endStack.RemoveAt(endStack.Count - 1);
            }
        }
        return res;
    }

    // ---------------------------------------------------------------- calls
    public bool HasFunction(string name) =>
        Functions.ContainsKey(name) || Builtins.ContainsKey(name) || FindFile(name) != null;

    public MValue[] CallNamed(string name, MValue[] args, int nargout)
    {
        EnterCall();
        try
        {
            CheckDeadline();
            return CallNamedCore(name, args, nargout);
        }
        finally { LeaveCall(); }
    }

    MValue[] CallNamedCore(string name, MValue[] args, int nargout)
    {
        if (Functions.TryGetValue(name, out var fd)) return CallUser(fd, args, nargout);
        if (Builtins.TryGetValue(name, out var b)) return CallBuiltin(name, b, args, nargout);
        var file = FindFile(name);
        if (file != null) return CallFile(name, file, args, nargout);
        throw new MatException("MATLAB:UndefinedFunction", $"Undefined function or variable '{name}'.");
    }

    MValue[] CallBuiltin(string name, BuiltinFn fn, MValue[] args, int nargout)
    {
        try
        {
            return fn(this, args, nargout);
        }
        catch (IndexOutOfRangeException) { throw new MatException("MATLAB:minrhs", $"Not enough input arguments for '{name}'."); }
        catch (InvalidCastException) { throw new MatException("MATLAB:invalidType", $"Invalid argument type in call to '{name}'."); }
        catch (NullReferenceException) { throw new MatException("MATLAB:invalidType", $"Invalid argument in call to '{name}'."); }
    }

    public MValue[] CallFunc(MFunc f, MValue[] args, int nargout)
    {
        EnterCall();
        try
        {
            CheckDeadline();
            return CallFuncCore(f, args, nargout);
        }
        finally { LeaveCall(); }
    }

    MValue[] CallFuncCore(MFunc f, MValue[] args, int nargout)
    {
        if (f.Anon == null) return CallNamed(f.Name!, args, nargout);
        var an = f.Anon;
        var sc = new Scope { Name = "@anonymous", Nargin = args.Length, Nargout = nargout };
        foreach (var (k, v) in f.Captured!) sc.Vars[k] = v;
        int np = an.Params.Count;
        bool varargs = np > 0 && an.Params[^1] == "varargin";
        int fixedN = varargs ? np - 1 : np;
        if (args.Length > fixedN && !varargs) throw new MatException("MATLAB:TooManyInputs", "Too many input arguments.");
        for (int i = 0; i < Math.Min(args.Length, fixedN); i++)
            if (an.Params[i] != "~") { MValue.Bind(args[i]); sc.Vars[an.Params[i]] = args[i]; }
        if (varargs)
        {
            var rest = args.Skip(fixedN).ToArray();
            foreach (var r in rest) MValue.Bind(r);
            sc.Vars["varargin"] = new MCell(new[] { rest.Length == 0 ? 0 : 1, rest.Length }, rest);
        }
        var saved = scope;
        var savedEnd = endStack.Count;
        if (++depth > MaxDepth) { depth--; throw new MatException("MATLAB:recursion", $"Maximum recursion limit of {MaxDepth} reached."); }
        scope = sc;
        try
        {
            return EvalMulti(an.Body, nargout).ToArray();
        }
        finally
        {
            scope = saved; depth--;
            if (endStack.Count > savedEnd) endStack.RemoveRange(savedEnd, endStack.Count - savedEnd);
        }
    }

    public MValue[] CallUser(FuncDef f, MValue[] args, int nargout)
    {
        EnterCall();
        try
        {
            CheckDeadline();
            return CallUserCore(f, args, nargout);
        }
        finally { LeaveCall(); }
    }

    MValue[] CallUserCore(FuncDef f, MValue[] args, int nargout)
    {
        int np = f.Params.Count;
        bool va = f.HasVarargin;
        int fixedN = va ? np - 1 : np;
        if (args.Length > fixedN && !va)
            throw new MatException("MATLAB:TooManyInputs", $"Too many input arguments calling '{f.Name}'.");
        int no = f.Outputs.Count;
        if (nargout > no && !f.HasVarargout)
            throw new MatException("MATLAB:TooManyOutputs", $"Too many output arguments calling '{f.Name}'.");

        var sc = new Scope { Func = f, Name = f.Name, Nargin = args.Length, Nargout = nargout };
        for (int i = 0; i < Math.Min(args.Length, fixedN); i++)
            if (f.Params[i] != "~") { MValue.Bind(args[i]); sc.Vars[f.Params[i]] = args[i]; }
        if (va)
        {
            var rest = args.Skip(fixedN).ToArray();
            foreach (var r in rest) MValue.Bind(r);
            sc.Vars["varargin"] = new MCell(new[] { rest.Length == 0 ? 0 : 1, rest.Length }, rest);
        }

        var saved = scope;
        var savedEnd = endStack.Count;
        if (++depth > MaxDepth) { depth--; throw new MatException("MATLAB:recursion", $"Maximum recursion limit of {MaxDepth} reached."); }
        scope = sc;
        try
        {
            Exec(f.Body);

            int want = Math.Max(nargout, 1);
            var outs = new List<MValue>(want);
            for (int i = 0; i < want && i < no; i++)
            {
                string on = f.Outputs[i];
                if (f.HasVarargout && i == no - 1)
                {
                    if (sc.Vars.TryGetValue("varargout", out var vo) && vo is MCell vc)
                        foreach (var x in vc.Data) { if (outs.Count >= want) break; outs.Add(x); }
                    break;
                }
                if (!TryGetVar(on, out var ov))
                {
                    if (i == 0 && nargout == 0) break;
                    throw new MatException("MATLAB:maxlhs", $"Output argument '{on}' (and maybe others) not assigned during call to '{f.Name}'.");
                }
                outs.Add(ov);
            }
            return outs.ToArray();
        }
        finally
        {
            scope = saved; depth--;
            if (endStack.Count > savedEnd) endStack.RemoveRange(savedEnd, endStack.Count - savedEnd);
        }
    }

    // ---------------------------------------------------------------- .m files on the search path
    string? FindFile(string name)
    {
        if (name.Contains('.') || name.Length == 0) return null;
        // Without host access: a plain name, only in the folders the host listed.
        if (!AllowHostAccess && name.AsSpan().IndexOfAny('/', '\\', ':') >= 0) return null;
        foreach (var dir in AllowHostAccess ? SearchPaths.Prepend(Directory.GetCurrentDirectory()) : SearchPaths)
        {
            var p = Path.Combine(dir, name + ".m");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    Program ParseFile(string path)
    {
        if (!fileCache.TryGetValue(path, out var prog) || prog == null)
        {
            prog = Parser.Parse(File.ReadAllText(path), path);
            fileCache[path] = prog;
        }
        return prog;
    }

    MValue[] CallFile(string name, string path, MValue[] args, int nargout)
    {
        var prog = ParseFile(path);
        if (prog.Body.FirstOrDefault(s => s is FuncDef) is FuncDef main)
        {
            foreach (var s in prog.Body) if (s is FuncDef fd && !Functions.ContainsKey(fd.Name)) Functions[fd.Name] = fd;
            // the file's main function takes the name of the file
            Functions[name] = main;
            return CallUser(main, args, nargout);
        }
        // a script runs in the caller's workspace
        Hoist(prog.Body);
        Exec(prog.Body);
        return Array.Empty<MValue>();
    }

    public void RunFile(string path)
    {
        var prog = ParseFile(path);
        Run(prog);
    }

    // ---------------------------------------------------------------- helpers for builtins
    public void Print(string s) => Out.Write(s);

    public MValue[] Call(MValue fn, MValue[] args, int nargout)
    {
        if (fn is MFunc f) return CallFunc(f, args, nargout);
        if (fn is Mat { IsChar: true } m) return CallNamed(m.AsString(), args, nargout);
        throw new MatException("MATLAB:UndefinedFunction", "Argument must be a function handle or function name.");
    }
}





