using System.Numerics;
using MathemaSharp.LinearAlgebra;
using MatSharpLib.Runtime;
namespace MatSharpLib.NDSharpBridge;
public static partial class MathemaFunctions
{
    public static void EnableTypedSolver<T>() where T:IFloatingPointIeee754<T>
        => GenericScalar<T>.RegisterLeftDivide(SolveTyped<T>);
    private static MValue SolveTyped<T>(GenericScalar<T> matrix, GenericScalar<T> rhs) where T:IFloatingPointIeee754<T>
    {
        if(matrix.Rows!=rhs.Rows || matrix.Cols==0 || rhs.Cols==0)
            throw new MatException("MathemaSharp:typed:solveShape","Expected matching rows and nonempty coefficient and RHS columns.");
        if(matrix.Rows<matrix.Cols)
            throw new MatException("MathemaSharp:typed:underdetermined","Underdetermined typed systems need a minimum-norm solver, which is not implemented.");
        var source=matrix.ToArray(); var values=rhs.ToArray();
        var dense=new T[matrix.Rows,matrix.Cols];
        for(int j=0;j<matrix.Cols;j++)for(int i=0;i<matrix.Rows;i++)dense[i,j]=source[j*matrix.Rows+i];
        var result=new T[checked(matrix.Cols*rhs.Cols)];
        try
        {
            var factor=matrix.Rows==matrix.Cols?LuFactorization<T>.Create(dense):null;
            for(int j=0;j<rhs.Cols;j++)
            {
                var b=values.AsSpan(j*rhs.Rows,rhs.Rows).ToArray();
                var x=factor is null?MatrixAlgebra.LeastSquares<T>(dense,b):factor.Solve(b);
                Array.Copy(x,0,result,j*matrix.Cols,x.Length);
            }
            return new GenericScalar<T>(result,[matrix.Cols,rhs.Cols]);
        }
        catch(Exception e) when(e is ArgumentException or ArithmeticException or InvalidOperationException)
        { throw new MatException("MathemaSharp:typed:solveInvalid",e.Message); }
    }
}