using System.Globalization;
using System.Reflection;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;
namespace MatSharpLib.Builtins;
public static class GenericNumbers
{
    public static void Register(Interp interp)
    {
        var reg=new Reg(interp);
        foreach(var bits in new[]{32,64,128})
        {
            var name="decimal"+bits;
            reg.F(name,args=>
            {
                if(args.Length!=1)throw new MatException("MathemaSharp:decimal:arity","Expected one string or integer scalar.");
                var input=M(args[0],name);string literal;
                if(input.Class==MClass.Char)literal=new string(input.Re.Select(v=>(char)v).ToArray());
                else if(input.IsScalar && input.Im is null && double.IsFinite(input.Re[0]) && Math.Truncate(input.Re[0])==input.Re[0] && Math.Abs(input.Re[0])<=9007199254740991d)literal=((long)input.Re[0]).ToString(CultureInfo.InvariantCulture);
                else throw new MatException("MathemaSharp:decimal:input","Use a string for decimal literals; fractional double inputs are not implicit.");
                var type=typeof(object).Assembly.GetType("System.Numerics.Decimal"+bits);
                if(type is null)throw new MatException("MathemaSharp:decimal:runtime","IEEE decimals require runtime .NET 11.");
                var scalar=typeof(GenericScalar<>).MakeGenericType(type);
                try { return (MValue)scalar.GetMethod("Parse",BindingFlags.Public|BindingFlags.Static)!.Invoke(null,new object[]{literal})!; }
                catch(TargetInvocationException e){throw new MatException("MathemaSharp:decimal:literal",e.InnerException?.Message ?? e.Message);}
            });
        }
    }
}