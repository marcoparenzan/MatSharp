namespace MatSharpLib.Parsing;

public abstract record Node { public int Line { get; init; } }

// ---- expressions ----
public abstract record Expr : Node;
public sealed record NumLit(double Value, bool Imag) : Expr { public Runtime.MValue? Cached { get; set; } }
public sealed record StrLit(string Value, bool Dq) : Expr { public Runtime.MValue? Cached { get; set; } }
public sealed record Id(string Name) : Expr;
public sealed record ColonAll : Expr;              // bare ':' in an index
public sealed record EndKw : Expr;                 // 'end' inside an index
public sealed record Tilde : Expr;                 // '~' output placeholder
public sealed record Unary(string Op, Expr E) : Expr;
public sealed record Binary(string Op, Expr L, Expr R) : Expr;
public sealed record Postfix(string Op, Expr E) : Expr;   // ' and .'
public sealed record ColonRange(Expr Start, Expr? Step, Expr Stop) : Expr;
public sealed record IndexExpr(Expr Target, List<Expr> Args) : Expr;      // a(...)
public sealed record CellIndex(Expr Target, List<Expr> Args) : Expr;  // a{...}
public sealed record Field(Expr Target, string Name) : Expr;
public sealed record DynField(Expr Target, Expr Name) : Expr;
public sealed record MatrixLit(List<List<Expr>> Rows) : Expr;
public sealed record CellLit(List<List<Expr>> Rows) : Expr;
public sealed record AnonFunc(List<string> Params, Expr Body) : Expr
{
    // free variables of the body (computed lazily by the interpreter and cached)
    public string[]? Free { get; set; }
}
public sealed record FuncHandle(string Name) : Expr;

// ---- statements ----
public abstract record Stmt : Node;
public sealed record ExprStmt(Expr E, bool Print) : Stmt;
public sealed record Assign(List<Expr?> Targets, Expr Rhs, bool Print) : Stmt;   // null target = '~'
public sealed record OpAssign(Expr Target, string Op, Expr Rhs, bool Print) : Stmt;
public sealed record If(List<(Expr Cond, List<Stmt> Body)> Clauses, List<Stmt>? Else) : Stmt;
public sealed record While(Expr Cond, List<Stmt> Body) : Stmt;
public sealed record DoUntil(List<Stmt> Body, Expr Cond) : Stmt;
public sealed record For(Expr Var, Expr Iter, List<Stmt> Body) : Stmt;
public sealed record Switch(Expr Subject, List<(Expr Match, List<Stmt> Body)> Cases, List<Stmt>? Otherwise) : Stmt;
public sealed record Try(List<Stmt> Body, string? Ident, List<Stmt> Catch) : Stmt;
public sealed record Unwind(List<Stmt> Body, List<Stmt> Cleanup) : Stmt;
public sealed record GlobalDecl(List<string> Names) : Stmt;
public sealed record PersistentDecl(List<(string Name, Expr? Init)> Vars) : Stmt;
public sealed record Block(List<Stmt> Body) : Stmt;      // statements produced together, e.g. a = b = expr
public sealed record Break : Stmt;
public sealed record Continue : Stmt;
public sealed record Return : Stmt;
public sealed record CommandStmt(string Name, List<string> Args) : Stmt;
public sealed record FuncDef(string Name, List<string> Params, List<string> Outputs, List<Stmt> Body) : Stmt
{
    public bool HasVarargin => Params.Count > 0 && Params[^1] == "varargin";
    public bool HasVarargout => Outputs.Count > 0 && Outputs[^1] == "varargout";
    // persistent variable storage, per function definition
    public Dictionary<string, Runtime.MValue> Persist { get; } = new();
}

public sealed class Program
{
    public List<Stmt> Body { get; } = new();
    public string? SourceName { get; set; }
}



