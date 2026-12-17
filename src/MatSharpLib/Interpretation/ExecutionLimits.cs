using System.Diagnostics;
using MatSharpLib.Runtime;

namespace MatSharpLib.Interpretation;

/// <summary>What a host can deny to the scripts it runs. Both limits are off by default: MatSharp behaves as before.</summary>
public sealed partial class Interp
{
    /// <summary>
    /// When false, scripts cannot reach the machine: no environment variables, current folder, <c>run</c>/<c>source</c>,
    /// changes to the search path, <c>exit</c>, or files written by plug-ins, and <c>.m</c> files are found only in
    /// <see cref="SearchPaths"/> (which the host fills) and only by plain name.
    /// This is not process isolation: it does not limit memory or protect against a hostile host object.
    /// </summary>
    public bool AllowHostAccess { get; set; } = true;

    /// <summary>
    /// Longest time one call from the host may run (<see cref="Run"/>, a function call). Null: no limit.
    /// Checked between statements and loop iterations, so one long vectorised operation is not interrupted.
    /// </summary>
    public TimeSpan? CallTimeLimit { get; set; }

    int entries;
    long deadline; // Stopwatch timestamp; 0 = no limit running

    /// <summary>Starts the clock at the outermost call; nested calls share it. Pair with <see cref="LeaveCall"/>.</summary>
    void EnterCall()
    {
        if (entries++ == 0)
            deadline = CallTimeLimit is { } limit ? Stopwatch.GetTimestamp() + (long)(limit.TotalSeconds * Stopwatch.Frequency) : 0;
    }

    void LeaveCall()
    {
        if (--entries == 0) deadline = 0;
    }

    void CheckDeadline()
    {
        if (deadline != 0 && Stopwatch.GetTimestamp() > deadline)
            throw new MatTimeLimitException(CallTimeLimit ?? TimeSpan.Zero);
    }

    /// <summary>Throws the error of a restricted function when the host denies access to the machine.</summary>
    public void DemandHostAccess(string function)
    {
        if (!AllowHostAccess)
            throw new MatException("MatSharp:restricted", $"{function}: not allowed by the host of this script.");
    }
}

/// <summary>
/// A call ran longer than <see cref="Interp.CallTimeLimit"/>. It is not a <see cref="MatException"/>, so the
/// script's own <c>try</c>/<c>catch</c> cannot swallow it.
/// </summary>
public sealed class MatTimeLimitException : Exception
{
    public TimeSpan Limit { get; }

    public MatTimeLimitException(TimeSpan limit) : base($"The script ran longer than the {limit.TotalSeconds:0.###} s allowed for one call.")
        => Limit = limit;
}
