using MathemaSharp.Arrays;
using MathemaSharp.LinearAlgebra;
using MatSharpLib.Runtime;
using MatSharpLib.Interpretation;
using static MatSharpLib.Interpretation.A;
namespace MatSharpLib.Mathema;

/// <summary>Real double adapters to MathemaSharp. Column-major language storage is copied explicitly; no Decimal language support is implied.</summary>
public static partial class MathemaFunctions
{
    public static LinearSolveReport<double> Solve(Mat matrix, Mat rhs)
    {
        if(matrix.Dims.Length!=2 || rhs.Dims.Length!=2 || rhs.Dims[1]!=1)
            throw new MatException("MathemaSharp:solve:shape","Expected a rank-two matrix and column-vector RHS.");
        if(matrix.Im is not null || rhs.Im is not null)
            throw new MatException("MathemaSharp:solve:complex","This adapter supports real inputs only.");
        int rows=matrix.Dims[0],columns=matrix.Dims[1];
        var dense=new NDArray<double>(matrix.Re,[rows,columns],[1,rows]);   // MATLAB storage is by columns: a view, no copy
        try { return LinearSystemDiagnostics.Solve<double>(dense,rhs.Re); }
        catch(Exception e) when(e is ArgumentException or ArithmeticException or InvalidOperationException)
        { throw new MatException("MathemaSharp:solve:invalid",e.Message); }
    }
    public static void Register(Interp interp)
    {
        EnableTypedSolver<Half>(); EnableTypedSolver<float>(); EnableTypedSolver<double>();
        EnableTypedSolver<System.Numerics.Decimal32>(); EnableTypedSolver<System.Numerics.Decimal64>(); EnableTypedSolver<System.Numerics.Decimal128>();
        var reg=new Reg(interp);
        reg.F("mathema_solve",args=>
        {
            if(args.Length!=2)throw new MatException("MathemaSharp:solve:arity","Expected A and b.");
            var report=Solve(M(args[0],"mathema_solve"),M(args[1],"mathema_solve"));
            return Mat.Matrix(report.Solution.Length,1,report.Solution);
        });
        reg.F("mathema_rcond",args=>
        {
            if(args.Length!=2)throw new MatException("MathemaSharp:rcond:arity","Expected A and b.");
            return Mat.Scalar(Solve(M(args[0],"mathema_rcond"),M(args[1],"mathema_rcond")).ReciprocalConditionInfinityEstimate);
        });
    }
}