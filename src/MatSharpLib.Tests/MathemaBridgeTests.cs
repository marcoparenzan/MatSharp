using MatSharpLib;
using MatSharpLib.Runtime;
public class MathemaBridgeTests
{
    // MatSharpLib references MathemaSharp.LinearAlgebra: the solver is in the default engine, no bridge needed.
    private static MatEngine Engine()=>new MatEngine();
    [Fact] public void InterpreterCallsSharedSolver()
    {
        var engine=Engine();var x=Assert.IsType<Mat>(engine.Eval("mathema_solve([2 1; 1 3],[4;7])"));
        Assert.Equal(2,x.Dims[0]);Assert.Equal(1,x.Dims[1]);
        Assert.True(Math.Abs(x.Re[0]-1)<1e-12);Assert.True(Math.Abs(x.Re[1]-2)<1e-12);
    }
    [Fact] public void ConditionDiagnosticIsExposed()
    {
        var result=Assert.IsType<Mat>(Engine().Eval("mathema_rcond([2 0; 0 4],[2;8])"));
        Assert.Equal(0.5,result.Re[0]);
    }
    [Fact] public void ExistingMatlabIndexingAndBackslashRemain()
    {
        var engine=Engine();engine.Run("A=[2 0;0 4]; b=[2;8]; x=A\\b;");
        Assert.Equal(2,Assert.IsType<Mat>(engine.Eval("x(2)")).Re[0]);
        Assert.Equal(new double[]{2,0,0,4},Assert.IsType<Mat>(engine.Eval("A(:)")).Re);
    }
}