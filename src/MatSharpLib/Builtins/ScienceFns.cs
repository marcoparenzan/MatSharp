using MathemaSharp.Circuits;
using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Builtins;

/// <summary>
/// <c>odeset</c>, <c>ode45</c>, <c>integral</c>, <c>fzero</c> with the MATLAB names, and the circuit analyses of MathemaSharp.Circuits
/// (<c>circuit_dc</c>, <c>circuit_tran</c>), which MATLAB does not have.
/// </summary>
public static class ScienceFns
{
    public static void Register(Reg r)
    {
        r.F("odeset", OdeSet);
        r.N("ode45", Ode45);
        r.N("integral", (it, a, _) => One(Num(Integral(it, a))));
        r.N("fzero", FZero);
        r.N("circuit_dc", (_, a, _) => One(Circuit("circuit_dc", () => Dc(a))));
        r.N("circuit_tran", (_, a, _) => One(Circuit("circuit_tran", () => Tran(a))));
        r.N("circuit_ac", (_, a, _) => One(Circuit("circuit_ac", () => Ac(a))));
    }

    private static MValue[] One(MValue v) => [v];
    private static Mat Num(double v) => Mat.Col([v]);
    private static Mat Row(double[] v) => new(MClass.Double, [1, v.Length], v);

    // ───────────────────────── differential equations ─────────────────────────

    private static MValue OdeSet(MValue[] a)
    {
        if (a.Length % 2 != 0) throw Err("odeset", "options are given as name, value pairs.");
        var s = new MStruct();
        for (int i = 0; i < a.Length; i += 2)
        {
            var name = S(a[i], "odeset");
            var known = new[] { "RelTol", "AbsTol", "MaxStep", "InitialStep" }
                .FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw Err("odeset", $"option \"{name}\" is not supported; use RelTol, AbsTol, MaxStep, InitialStep.");
            s.Set(known, a[i + 1]);
        }
        return s;
    }

    private static readonly double[] C = [0, 1.0 / 5, 3.0 / 10, 4.0 / 5, 8.0 / 9, 1, 1];
    private static readonly double[][] Dp =
    [
        [],
        [1.0 / 5],
        [3.0 / 40, 9.0 / 40],
        [44.0 / 45, -56.0 / 15, 32.0 / 9],
        [19372.0 / 6561, -25360.0 / 2187, 64448.0 / 6561, -212.0 / 729],
        [9017.0 / 3168, -355.0 / 33, 46732.0 / 5247, 49.0 / 176, -5103.0 / 18656],
        [35.0 / 384, 0, 500.0 / 1113, 125.0 / 192, -2187.0 / 6784, 11.0 / 84],
    ];
    // difference between the fifth and the fourth order solutions
    private static readonly double[] E = [71.0 / 57600, 0, -71.0 / 16695, 71.0 / 1920, -17253.0 / 339200, 22.0 / 525, -1.0 / 40];

    private static MValue[] Ode45(Interp it, MValue[] a, int nout)
    {
        if (a.Length is < 3 or > 4) throw Err("ode45", "use [t, y] = ode45(f, tspan, y0, options).");
        var span = M(a[1], "ode45").Re.ToArray();
        var y = M(a[2], "ode45").Re.ToArray();
        int n = y.Length;
        if (span.Length < 2 || n == 0) throw Err("ode45", "tspan needs two times and y0 cannot be empty.");
        double sign = Math.Sign(span[^1] - span[0]);
        for (int i = 1; i < span.Length; i++)
            if (!((span[i] - span[i - 1]) * sign > 0)) throw Err("ode45", "tspan must be strictly monotonic.");

        var options = a.Length == 4 ? a[3] as MStruct ?? throw Err("ode45", "the fourth argument comes from odeset.") : null;
        double Option(string name, double usual) => options is not null && options.Has(name) ? D(options.Get(name), "ode45") : usual;
        double rtol = Option("RelTol", 1e-3), atol = Option("AbsTol", 1e-6), length = Math.Abs(span[^1] - span[0]);
        double max = Option("MaxStep", length / 10), h = Math.Min(Option("InitialStep", length / 1000), max);

        double[] F(double t, double[] state)
        {
            var result = it.Call(a[0], [Num(t), Mat.Col(state)], 1);
            var value = M(result[0], "ode45");
            if (value.Numel != n) throw Err("ode45", $"the function returned {value.Numel} values, y0 has {n}.");
            return value.Re.ToArray();
        }

        bool everyStep = span.Length == 2;
        var times = new List<double> { span[0] };
        var states = new List<double[]> { (double[])y.Clone() };
        double time = span[0];
        int next = 1, evaluations = 0;
        var k = new double[7][];
        k[0] = F(time, y);

        while (next < span.Length)
        {
            if (++evaluations > 1_000_000) throw Err("ode45", "too many steps: the problem may be stiff.");
            double target = span[next], step = Math.Min(h, max);
            bool lands = step >= Math.Abs(target - time) * (1 - 1e-12);
            if (lands) step = Math.Abs(target - time);
            double signed = sign * step;

            double[] trial = y;
            for (int stage = 1; stage < 7; stage++)
            {
                trial = (double[])y.Clone();
                for (int j = 0; j < stage; j++)
                    for (int i = 0; i < n; i++) trial[i] += signed * Dp[stage][j] * k[j][i];
                k[stage] = F(time + C[stage] * signed, trial);
            }

            double error = 0;
            for (int i = 0; i < n; i++)
            {
                double e = 0;
                for (int j = 0; j < 7; j++) e += E[j] * k[j][i];
                error = Math.Max(error, Math.Abs(signed * e) / Math.Max(atol, rtol * Math.Max(Math.Abs(y[i]), Math.Abs(trial[i]))));
            }
            if (double.IsNaN(error)) throw Err("ode45", "the solution is not a number.");

            if (error <= 1)
            {
                double end = lands ? target : time + signed;
                if (everyStep)
                    for (int part = 1; part < 4; part++)      // three points inside the step, by cubic Hermite interpolation
                    {
                        double s = part / 4.0, s2 = s * s, s3 = s2 * s;
                        var mid = new double[n];
                        for (int i = 0; i < n; i++)
                            mid[i] = (2 * s3 - 3 * s2 + 1) * y[i] + (s3 - 2 * s2 + s) * signed * k[0][i]
                                   + (-2 * s3 + 3 * s2) * trial[i] + (s3 - s2) * signed * k[6][i];
                        times.Add(time + s * signed);
                        states.Add(mid);
                    }
                time = end;
                y = trial;
                k[0] = k[6];
                if (everyStep || lands)
                {
                    times.Add(time);
                    states.Add(y);
                }
                if (lands) next++;
            }
            double factor = error == 0 ? 5 : Math.Clamp(0.9 * Math.Pow(error, -0.2), 0.2, 5);
            // a step shortened to land on an output time says nothing against the longer one
            h = lands && error <= 1 ? Math.Max(h, step * factor) : step * factor;
            if (h < 1e-14 * Math.Max(Math.Abs(time), length)) throw Err("ode45", $"the step became too small at t = {time.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        }

        int rows = times.Count;
        var table = new double[rows * n];
        for (int row = 0; row < rows; row++)
            for (int i = 0; i < n; i++) table[i * rows + row] = states[row][i];
        return [Mat.Col(times.ToArray()), new Mat(MClass.Double, [rows, n], table)];
    }

    // ───────────────────────── quadrature and roots ─────────────────────────

    private static double Scalar(Interp it, MValue f, double x, string name)
    {
        var v = M(it.Call(f, [Num(x)], 1)[0], name);
        return v.Numel == 1 ? v.Re[0] : throw Err(name, "the function must return one value for one value.");
    }

    /// <summary>Adaptive Gauss-Kronrod 7-15. The function is called with one point at a time.</summary>
    private static double Integral(Interp it, MValue[] a)
    {
        if (a.Length < 3 || a.Length % 2 == 0) throw Err("integral", "use integral(f, a, b) with optional 'RelTol', 'AbsTol' pairs.");
        double from = D(a[1], "integral"), to = D(a[2], "integral"), rtol = 1e-6, atol = 1e-10;
        for (int i = 3; i < a.Length; i += 2)
        {
            var name = S(a[i], "integral").ToLowerInvariant();
            if (name == "reltol") rtol = D(a[i + 1], "integral");
            else if (name == "abstol") atol = D(a[i + 1], "integral");
            else throw Err("integral", $"option \"{name}\" is not supported.");
        }
        if (!double.IsFinite(from) || !double.IsFinite(to)) throw Err("integral", "infinite limits are not supported.");

        double[] nodes = [0.991455371120812639, 0.949107912342758525, 0.864864423359769073, 0.741531185599394440, 0.586087235467691130, 0.405845151377397167, 0.207784955007898468, 0];
        double[] kronrod = [0.022935322010529225, 0.063092092629978553, 0.104790010322250184, 0.140653259715525919, 0.169004726639267903, 0.190350578064785410, 0.204432940075298892, 0.209482141084727828];
        double[] gauss = [0.129484966168869693, 0.279705391489276668, 0.381830050505118945, 0.417959183673469388];

        (double Value, double Error) Panel(double x0, double x1)
        {
            double c = 0.5 * (x0 + x1), h = 0.5 * (x1 - x0), middle = Scalar(it, a[0], c, "integral");
            double k = kronrod[7] * middle, g = gauss[3] * middle;
            for (int i = 0; i < 7; i++)
            {
                double pair = Scalar(it, a[0], c - h * nodes[i], "integral") + Scalar(it, a[0], c + h * nodes[i], "integral");
                k += kronrod[i] * pair;
                if (i % 2 == 1) g += gauss[i / 2] * pair;
            }
            return (k * h, Math.Abs((k - g) * h));
        }

        // ten panels at the start, then the worst one is halved until the sum of the errors is small enough
        var panels = new List<(double A, double B, double Value, double Error)>();
        for (int i = 0; i < 10; i++)
        {
            double x0 = from + (to - from) * i / 10, x1 = from + (to - from) * (i + 1) / 10;
            var (value, error) = Panel(x0, x1);
            panels.Add((x0, x1, value, error));
        }
        while (true)
        {
            double total = panels.Sum(p => p.Value), bad = panels.Sum(p => p.Error);
            if (double.IsNaN(total) || bad <= Math.Max(atol, rtol * Math.Abs(total))) return total;
            if (panels.Count >= 2000) throw Err("integral", "the requested accuracy was not reached.");
            int worst = 0;
            for (int i = 1; i < panels.Count; i++)
                if (panels[i].Error > panels[worst].Error) worst = i;
            var (x0, x1, _, _) = panels[worst];
            double mid = 0.5 * (x0 + x1);
            var left = Panel(x0, mid);
            var right = Panel(mid, x1);
            panels[worst] = (x0, mid, left.Value, left.Error);
            panels.Add((mid, x1, right.Value, right.Error));
        }
    }

    /// <summary>A root by bisection with secant steps, inside [a b] or around a starting value.</summary>
    private static MValue[] FZero(Interp it, MValue[] a, int nout)
    {
        if (a.Length != 2) throw Err("fzero", "use [x, fval] = fzero(f, x0) or fzero(f, [a b]).");
        var start = M(a[1], "fzero").Re.ToArray();
        double F(double x) => Scalar(it, a[0], x, "fzero");
        double lo, hi, flo, fhi;
        if (start.Length == 2)
        {
            (lo, hi) = (start[0], start[1]);
            (flo, fhi) = (F(lo), F(hi));
        }
        else
        {
            double x0 = start[0], f0 = F(x0), d = x0 == 0 ? 0.02 : Math.Abs(x0) / 50;
            (lo, hi, flo, fhi) = (x0, x0, f0, f0);
            for (int i = 0; i < 100 && Math.Sign(flo) * Math.Sign(fhi) > 0; i++, d *= 1.4142135623730951)
            {
                lo = x0 - d; flo = F(lo);
                if (Math.Sign(flo) * Math.Sign(f0) <= 0) { (hi, fhi) = (x0, f0); break; }
                hi = x0 + d; fhi = F(hi);
                if (Math.Sign(fhi) * Math.Sign(f0) <= 0) { (lo, flo) = (x0, f0); break; }
            }
        }
        if (!(Math.Sign(flo) * Math.Sign(fhi) <= 0)) throw Err("fzero", "no change of sign found: give an interval [a b] where the function changes sign.");

        double root = Math.Abs(flo) < Math.Abs(fhi) ? lo : hi, froot = Math.Abs(flo) < Math.Abs(fhi) ? flo : fhi;
        for (int i = 0; i < 200 && froot != 0 && Math.Abs(hi - lo) > 4 * 2.220446049250313e-16 * Math.Max(Math.Abs(root), 1e-300); i++)
        {
            double x = hi - fhi * (hi - lo) / (fhi - flo);                    // secant
            if (i % 3 == 2 || !(x > Math.Min(lo, hi) && x < Math.Max(lo, hi))) x = 0.5 * (lo + hi);
            double fx = F(x);
            if (double.IsNaN(fx)) throw Err("fzero", "the function returned NaN.");
            (root, froot) = (x, fx);
            if (Math.Sign(fx) == Math.Sign(flo)) (lo, flo) = (x, fx);
            else (hi, fhi) = (x, fx);
        }
        return nout > 1 ? [Num(root), Num(froot)] : [Num(root)];
    }

    // ───────────────────────── circuits ─────────────────────────

    private static MValue Circuit(string name, Func<MValue> run)
    {
        try { return run(); }
        catch (Exception e) when (e is CircuitException or FormatException or ArgumentException) { throw Err(name, e.Message); }
    }

    private static Netlist Lines(MValue v, string name) =>
        v is MCell cell ? Netlist.Parse(cell.Data.Select(x => S(x, name))) : Netlist.Parse(S(v, name));

    private static MCell Cell(IEnumerable<string> names)
    {
        var data = names.Select(n => (MValue)Mat.Str(n)).ToArray();
        return new MCell([1, data.Length], data);
    }

    /// <summary><c>r = circuit_dc(lines)</c>: nodes, v, names, voltage, current, power.</summary>
    private static MValue Dc(MValue[] a)
    {
        if (a.Length != 1) throw Err("circuit_dc", "use circuit_dc(lines).");
        var netlist = Lines(a[0], "circuit_dc");
        var s = CircuitAnalysis.Dc(netlist);
        var nodes = s.NodeVoltages.Keys.ToArray();
        var parts = netlist.Parts.Select(p => p.Name).ToArray();
        return MStruct.Scalar(
            ("nodes", Cell(nodes)), ("v", Row(nodes.Select(n => s.NodeVoltages[n]).ToArray())),
            ("names", Cell(parts)), ("voltage", Row(parts.Select(p => s.Parts[p].Voltage).ToArray())),
            ("current", Row(parts.Select(p => s.Parts[p].Current).ToArray())), ("power", Row(parts.Select(p => s.Parts[p].Power).ToArray())));
    }

    /// <summary><c>r = circuit_ac(lines, f)</c>: f, nodes, v, names, voltage, current; complex, one row per node or part.</summary>
    private static MValue Ac(MValue[] a)
    {
        if (a.Length != 2) throw Err("circuit_ac", "use circuit_ac(lines, frequencies).");
        var netlist = Lines(a[0], "circuit_ac");
        var s = CircuitAnalysis.Ac(netlist, M(a[1], "circuit_ac").Re);
        var nodes = s.NodeVoltages.Keys.ToArray();
        var parts = netlist.Parts.Select(p => p.Name).ToArray();
        Mat Table(string[] names, IReadOnlyDictionary<string, System.Numerics.Complex[]> values)
        {
            int rows = names.Length, columns = s.Frequency.Length;
            double[] re = new double[rows * columns], im = new double[rows * columns];
            for (int c = 0; c < columns; c++)
                for (int r = 0; r < rows; r++) (re[c * rows + r], im[c * rows + r]) = (values[names[r]][c].Real, values[names[r]][c].Imaginary);
            return new Mat(MClass.Double, [rows, columns], re, im);
        }
        return MStruct.Scalar(
            ("f", Row(s.Frequency)), ("nodes", Cell(nodes)), ("v", Table(nodes, s.NodeVoltages)),
            ("names", Cell(parts)), ("voltage", Table(parts, s.Voltages)), ("current", Table(parts, s.Currents)));
    }

    /// <summary><c>r = circuit_tran(lines, step, tend, method)</c>: t, nodes, v, names, voltage, current (one row per node or part).</summary>
    private static MValue Tran(MValue[] a)
    {
        if (a.Length is < 3 or > 4) throw Err("circuit_tran", "use circuit_tran(lines, step, tend) or with 'trapezoidal' or 'euler'.");
        var netlist = Lines(a[0], "circuit_tran");
        var method = Integration.Trapezoidal;
        if (a.Length == 4)
            method = S(a[3], "circuit_tran").ToLowerInvariant() switch
            {
                "trapezoidal" => Integration.Trapezoidal,
                "euler" => Integration.BackwardEuler,
                var other => throw Err("circuit_tran", $"unknown method \"{other}\"."),
            };
        var s = CircuitAnalysis.Transient(netlist, D(a[1], "circuit_tran"), D(a[2], "circuit_tran"), method);
        var nodes = s.NodeVoltages.Keys.ToArray();
        var parts = netlist.Parts.Select(p => p.Name).ToArray();
        Mat Table(string[] names, IReadOnlyDictionary<string, double[]> values)
        {
            int rows = names.Length, columns = s.Time.Length;
            var data = new double[rows * columns];
            for (int c = 0; c < columns; c++)
                for (int r = 0; r < rows; r++) data[c * rows + r] = values[names[r]][c];
            return new Mat(MClass.Double, [rows, columns], data);
        }
        return MStruct.Scalar(
            ("t", Row(s.Time)), ("nodes", Cell(nodes)), ("v", Table(nodes, s.NodeVoltages)),
            ("names", Cell(parts)), ("voltage", Table(parts, s.Voltages)), ("current", Table(parts, s.Currents)));
    }
}
