using System.Globalization;
using System.Text;

namespace MatSharpLib.Parsing;

/// <summary>Turns an expression back into canonical MATLAB text (used by func2str and function-handle display; spaces dropped like MATLAB does).</summary>
public static class Unparser
{
    public static string AnonText(AnonFunc a) => "@(" + string.Join(",", a.Params) + ")" + Expr(a.Body);

    public static string Expr(Expr e)
    {
        switch (e)
        {
            case NumLit n:
                return n.Value.ToString("R", CultureInfo.InvariantCulture) + (n.Imag ? "i" : "");
            case StrLit s:
                return s.Dq ? "\"" + s.Value.Replace("\"", "\"\"") + "\"" : "'" + s.Value.Replace("'", "''") + "'";
            case Id i: return i.Name;
            case ColonAll: return ":";
            case EndKw: return "end";
            case Tilde: return "~";
            case Unary u: return u.Op + Expr(u.E);
            case Binary b: return Expr(b.L) + b.Op + Expr(b.R);
            case Postfix p: return p.Op == "()" ? "(" + Expr(p.E) + ")" : Expr(p.E) + p.Op;
            case ColonRange r: return r.Step == null ? Expr(r.Start) + ":" + Expr(r.Stop) : Expr(r.Start) + ":" + Expr(r.Step) + ":" + Expr(r.Stop);
            case IndexExpr ix: return Expr(ix.Target) + "(" + string.Join(",", ix.Args.Select(Expr)) + ")";
            case CellIndex ci: return Expr(ci.Target) + "{" + string.Join(",", ci.Args.Select(Expr)) + "}";
            case Field f: return Expr(f.Target) + "." + f.Name;
            case DynField d: return Expr(d.Target) + ".(" + Expr(d.Name) + ")";
            case MatrixLit m: return "[" + string.Join(";", m.Rows.Select(r => string.Join(",", r.Select(Expr)))) + "]";
            case CellLit c: return "{" + string.Join(";", c.Rows.Select(r => string.Join(",", r.Select(Expr)))) + "}";
            case AnonFunc a: return AnonText(a);
            case FuncHandle h: return "@" + h.Name;
        }
        return "?";
    }

    /// <summary>Names referenced as identifiers inside an expression (free-variable analysis for anonymous functions).</summary>
    public static void CollectIds(Expr e, HashSet<string> into)
    {
        switch (e)
        {
            case Id i: into.Add(i.Name); break;
            case Unary u: CollectIds(u.E, into); break;
            case Binary b: CollectIds(b.L, into); CollectIds(b.R, into); break;
            case Postfix p: CollectIds(p.E, into); break;
            case ColonRange r: CollectIds(r.Start, into); if (r.Step != null) CollectIds(r.Step, into); CollectIds(r.Stop, into); break;
            case IndexExpr ix: CollectIds(ix.Target, into); foreach (var a in ix.Args) CollectIds(a, into); break;
            case CellIndex ci: CollectIds(ci.Target, into); foreach (var a in ci.Args) CollectIds(a, into); break;
            case Field f: CollectIds(f.Target, into); break;
            case DynField d: CollectIds(d.Target, into); CollectIds(d.Name, into); break;
            case MatrixLit m: foreach (var r in m.Rows) foreach (var x in r) CollectIds(x, into); break;
            case CellLit c: foreach (var r in c.Rows) foreach (var x in r) CollectIds(x, into); break;
            case AnonFunc a:
            {
                var inner = new HashSet<string>();
                CollectIds(a.Body, inner);
                foreach (var p in a.Params) inner.Remove(p);
                foreach (var n in inner) into.Add(n);
                break;
            }
        }
    }
}


