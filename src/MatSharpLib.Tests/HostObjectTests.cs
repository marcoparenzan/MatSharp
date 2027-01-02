using MatSharpLib;
using MatSharpLib.Runtime;
using Xunit;

namespace MatSharpLib.Tests;

public class HostObjectTests
{
    private sealed class Box : MObject
    {
        public readonly Dictionary<string, MValue> Fields = new() { ["x"] = Mat.Scalar(1) };
        public override string ClassName => "box";
        public override MValue GetMember(string name) => Fields[name];
        public override void SetMember(string name, MValue value) => Fields[name] = value;
        public override bool HasMethod(string name) => name == "plus";
        public override MValue[] Invoke(string name, MValue[] args, int nargout) => [Mat.Scalar(((Mat)Fields["x"]).S + ((Mat)args[0]).S)];
    }

    [Fact]
    public void MembersAreReadAssignedAndCalled()
    {
        var engine = new MatEngine();
        var box = new Box();
        engine.SetVariable("b", box);
        engine.Run("b.x = b.x + 4; c = b; c.x = c.x * 2; y = b.plus(3); z = b.x; cells = {b}; cells{1}.x = 7;");
        Assert.Equal(7, ((Mat)box.Fields["x"]).S);
        Assert.Equal(13, ((Mat)engine.GetVariable("y")!).S);
        Assert.Equal(10, ((Mat)engine.GetVariable("z")!).S);
    }

    [Fact]
    public void AnObjectIsNotAnArray()
    {
        var engine = new MatEngine();
        engine.SetVariable("b", new Box());
        Assert.Throws<MatException>(() => engine.Run("v = b(2);"));
    }
}
