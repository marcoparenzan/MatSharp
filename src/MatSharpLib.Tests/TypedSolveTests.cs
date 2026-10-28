using System.Numerics;
using MatSharpLib;
using MatSharpLib.Runtime;
using MatSharpLib.NDSharpBridge;
public class TypedSolveTests
{
    [Fact] public void SixFormatsSolveColumnMajorMultipleRhsAndTallSystems()
    { Verify<Half>(); Verify<float>(); Verify<double>(); Verify<Decimal32>(); Verify<Decimal64>(); Verify<Decimal128>(); }
    private static void Verify<T>() where T:IFloatingPointIeee754<T>
    {
        MathemaFunctions.EnableTypedSolver<T>();
        T N(int x)=>T.CreateChecked(x);
        var a=new GenericScalar<T>([N(2),T.Zero,T.Zero,N(4)],[2,2]);
        var b=new GenericScalar<T>([N(2),N(8),N(4),N(12)],[2,2]);
        var x=Assert.IsType<GenericScalar<T>>(Ops.Binary("\\",a,b));
        Assert.Equal(new[]{N(1),N(2),N(2),N(3)},x.ToArray());
        Assert.Equal(new[]{N(2),T.Zero,T.Zero,N(4)},a.ToArray());
        var tall=new GenericScalar<T>([N(1),N(0),N(1),N(0),N(1),N(1)],[3,2]);
        var result=Assert.IsType<GenericScalar<T>>(Ops.Binary("\\",tall,new GenericScalar<T>([N(1),N(2),N(3)],[3,1]))).ToArray();
        Assert.True(T.Abs(result[0]-N(1))<T.CreateChecked(0.02));
        Assert.True(T.Abs(result[1]-N(2))<T.CreateChecked(0.02));
    }
    [Fact] public void InterpreterPreservesDecimal128IncrementInBackslash()
    {
        var engine=new MatEngine();NDSharpFunctions.Register(engine);
        engine.Run("a=[decimal128(1) decimal128(0);decimal128(0) decimal128(1)]; b=[decimal128('1.0000000000000000000000001');decimal128(2)]; x=a\\b;");
        var x=Assert.IsType<GenericScalar<Decimal128>>(engine.Eval("x(1)-decimal128(1)"));
        Assert.Equal(Decimal128.Parse("1e-25"),x.Value);
    }
    [Fact] public void UnsupportedAndSingularSystemsAreExplicitErrors()
    {
        MathemaFunctions.EnableTypedSolver<double>();
        var wide=new GenericScalar<double>([1,2],[1,2]);
        Assert.Throws<MatException>(()=>Ops.Binary("\\",wide,new GenericScalar<double>(1)));
        var singular=new GenericScalar<double>([1,2,2,4],[2,2]);
        Assert.Throws<MatException>(()=>Ops.Binary("\\",singular,new GenericScalar<double>([1,2],[2,1])));
    }
}