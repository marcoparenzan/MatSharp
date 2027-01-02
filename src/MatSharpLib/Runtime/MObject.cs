namespace MatSharpLib.Runtime;

/// <summary>
/// An object of the host, with members a script reaches with a dot: <c>obj.name</c>, <c>obj.name = value</c> and
/// <c>obj.method(a, b)</c>. It is a handle: assigning it to another variable does not copy it, and it is a scalar.
/// </summary>
public abstract class MObject : MValue
{
    protected MObject() { Dims = [1, 1]; }

    /// <summary>The value of a property; a host may also call here a method written without parentheses.</summary>
    public abstract MValue GetMember(string name);
    public abstract void SetMember(string name, MValue value);
    public abstract bool HasMethod(string name);
    public abstract MValue[] Invoke(string name, MValue[] args, int nargout);

    public override MValue Gather(int[] offs, int[] dims) => offs.Length == 1 && offs[0] == 0 ? this : throw NotAnArray();
    public override MValue Resize(int[] nd) => throw NotAnArray();
    public override void SetFrom(int[] offs, MValue rhs) => throw NotAnArray();
    public override MValue Clone() => this;
    public override MValue Reshape(int[] nd) => throw NotAnArray();

    private MatException NotAnArray() => new("MATLAB:invalidType", $"An object of class '{ClassName}' is not an array: keep several of them in a cell.");
}
