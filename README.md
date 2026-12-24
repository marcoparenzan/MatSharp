<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="branding/logo-dark.svg">
    <img alt="MatSharp" src="branding/logo.svg" height="72">
  </picture>
</p>

# MatSharp

> **Part of [ScienceSharp](../ScienceSharp)** — the Science suite. Targets **.NET 11**. Status: preview, not published. License: MIT.
> **Form:** global tool `matsharp` (CLI) plus NuGet libraries. VS Code extension `marcoparenzan.matsharp` (run, figures, REPL).

| [README](README.md) | [USAGE](USAGE.md) (install first) | [ARCHITECTURE](ARCHITECTURE.md) | [ROADMAP](ROADMAP.md) | [OPENPOINTS](OPENPOINTS.md) |
| --- | --- | --- | --- | --- |

A **MATLAB / Octave interpreter written from scratch in C# (.NET 11)** — no MATLAB, no Octave, no native dependency —
designed to be **embedded as a library** (and, next, to run as a Jupyter kernel), in the same spirit as
[PySharp](../PySharp) (Python) and QBSharp (QBasic).

```text
src/MatSharp.slnx
├── MatSharpLib/           the interpreter (zero dependencies)
│   ├── Lexing/            context-sensitive lexer: transpose vs string, [1 -2] vs [1 - 2], end-in-index, command syntax
│   ├── Parsing/           recursive-descent parser, AST, unparser (func2str)
│   ├── Runtime/           Mat (column-major, N-d, MATLAB classes, complex), cell, struct, function handles,
│   │                      indexing/assignment/deletion, operators with broadcasting, linear algebra, printf, display
│   ├── Interpretation/    tree-walking evaluator, scopes, calls, copy-on-write
│   ├── Builtins/          ~360 functions (core, math, reductions, linalg, strings, cells/structs, system)
│   └── MatEngine.cs       public embedding facade
├── MatSharpLib.NDSharp/   bridge to the NDSharp package: Mat ⇄ NDArray, fft family, general eig, roots, poly
├── MatSharpLib.Plot/      MATLAB graphics on NDSharp.Plot, circuit schematics on PlotSharp: figure, plot, hold, subplot, contourf, quiver, imagesc, colorbar, saveas…
├── MatSharp/              console host / .NET global tool: `matsharp run file.m`, `matsharp -e`, REPL, `--figures <dir>`
└── MatSharpLib.Tests/     xUnit: lexer, language semantics, bridge, plotting (pixel checks) and the Navier-Stokes benchmark
samples/navierstokes/      cavity.m (port of NavierStokes.Core/CavitySolver.cs), ns_selftest.m (Ghia check), ns_plots.m (3 figures)
```

## Typed zero-copy view bridge (source branch)

`MatArrayViews.ToView` and `FromView`, in `MatSharpLib.NDSharpBridge`, provide
explicit shared-storage interop for real dense class-double matrices. The optional
bridge now references the NDSharp source project; MatSharpLib references MathemaSharp.Core, Arrays, Kernels and LinearAlgebra (BCL only): reductions, scans, linear algebra, broadcasting and statistics run on the shared lane kernels (the former optional `MatSharpLib.Kernels` project is part of the library).
Shared writes bypass interpreter copy-on-write. Existing ToNd/FromNd behaviour is
unchanged. PySharp integration and the full common-core gate remain pending.

## Engine warning isolation (source branch)

Warnings emitted during Run/RunFile/Eval go to the executing engine's current Err
writer. Creating another engine no longer redirects them. Thread-local scope is
restored after execution or exceptions. Use one engine at a time per caller;
distinct engines may run concurrently. The subsequent timer-isolation branch also makes implicit tic/toc state per engine;
format is also per-engine on `agent/m1-format-isolation` (new engines start short).
Unscoped runtime Display calls retain the shared legacy Display.LongFormat field.
Direct runtime callers still use the legacy shared Ops.Warn fallback.

## Quick start

```powershell
cd src
dotnet build MatSharp.slnx -c Release
dotnet run -c Release --project MatSharp -- -e "A = magic(4); disp(A(2:3, [1 end])); x = A \ [1;2;3;4]"
dotnet run -c Release --project MatSharp -- run ..\samples\navierstokes\ns_selftest.m
dotnet run -c Release --project MatSharp -- --figures out run ..\samples\navierstokes\ns_plots.m
dotnet test MatSharpLib.Tests -c Release
```

Embedding:

```csharp
var engine = new MatEngine();                    // one engine = one workspace
engine.Run("x = linspace(0, 1, 5); y = x.^2;");
engine.SetVariable("k", 3.0);
double[] y = ((Mat)engine.GetVariable("y")!).Re; // column-major storage, 1-based semantics inside MATLAB code
Console.WriteLine(engine.CaptureOutput("disp(sum(y) * k)"));
```

## What works

Language: scripts and function files (local functions, `varargin`/`varargout`, `nargin`/`nargout`, recursion),
anonymous functions with captured variables, `if/while/for/do-until/switch/try-catch/unwind_protect`, `global`/`persistent`,
command syntax (`format long`, `close all`, `clear x`; graphics words such as `hold on` are already lexed and wait for M3), `end` in any index, `x(idx) = []`, growth on assignment,
logical indexing, cs-lists (`c{:}`, `[s.f]`), nested assignment (`s.a(3).b{2} = v`), `+=` family, `eval`/`feval`/`str2func`.

Types: `double`, `single`, `int8…uint64` (saturating), `logical`, `char` (single and double quotes), complex numbers,
N-d arrays, cell arrays, struct arrays, function handles. Implicit expansion (broadcasting) everywhere.

Libraries: elementwise math (with the degree, reciprocal and inverse trigonometric and hyperbolic functions, `gamma`, `erf`, `besselj`), reductions along any dimension, `sort`/`unique`/`find`/set operations, `cellfun`/`arrayfun`/`structfun`,
`regexp`/`regexprep`, C-style `sprintf`/`fprintf` (format recycling), `num2str`/`mat2str`, linear algebra
(`\`, `inv`, `det`, `lu`, `qr`, `chol`, `svd`, `eig` incl. non-symmetric/complex, `roots`, `poly`, `norm`, `rank`, `pinv`, `expm`; all but `eig` without NDSharp also for complex matrices), `polyfit`/`interp1`, `filter`, …

## Validation

`samples/navierstokes/cavity.m` solves the 2-D incompressible lid-driven cavity (Chorin projection, SOR pressure,
hybrid convection) and `ns_selftest.m` compares the centreline velocity with Ghia, Ghia & Shin (1982) at Re = 100,
with the same acceptance thresholds as `NavierStokes.Cli/SelfTest.cs`:

| check | result (41×41, 4413 steps) | threshold |
|---|---|---|
| RMSE vs Ghia | 0.0259 | < 0.03 |
| RMS divergence | 9.3e-3 | < 0.05 |

## Graphics

`matsharp --figures out run samples\navierstokes\ns_plots.m` draws the cavity with the same MATLAB code a MATLAB user would write
(`contourf`, `colorbar`, `quiver`, `contour`, `plot`, `legend`) and writes PNGs:

| speed + arrows | streamlines | centreline vs Ghia |
|---|---|---|
| ![speed](docs/images/cavity_speed.png) | ![streamlines](docs/images/cavity_streamlines.png) | ![ghia](docs/images/cavity_ghia.png) |

Supported: `figure subplot plot semilogx/y loglog stairs stem scatter bar histogram fill text hold legend xlabel ylabel title grid box axis xlim ylim
imagesc image imshow contour contourf quiver colorbar colormap caxis sgtitle set saveas print exportgraphics close clf cla`,
LineSpecs (`'r--o'`), Name/Value pairs (`'LineWidth', 2`), command syntax (`hold on`, `axis equal`), MATLAB's default colour order.
`schematic({'battery 0,3 0,0 E'; 'resistor 0,3 3,3 R_1'; ...})` draws a circuit as SVG with PlotSharp; the parts are listed in
[PlotSharp's USAGE](../PlotSharp/USAGE.md#circuit-diagrams).
Figures are **PNG only** (NDSharp.Plot renders through SkiaSharp). Not yet: `surf/mesh/plot3`, `errorbar`, `area`, `streamslice`, grouped `bar`.

See [ARCHITECTURE.md](ARCHITECTURE.md) for the design decisions and [ROADMAP.md](ROADMAP.md) for what comes next.





## License

MIT, Copyright (c) 2026 Marco Parenzan; see [LICENSE](LICENSE). This code was developed with the assistance of generative AI tools. Third-party material, where present, keeps its own license; see THIRD-PARTY-NOTICES.md in `NDSharp/src/NDSharp.Plot` for the matplotlib-derived parts.

## A note on licensing

This is a personal, non-commercial development exercise: it explores how far .NET and C# can go in the scientific work usually done in
Python. The code is MIT-licensed and was written with generative AI. Third-party material keeps its own licence: the list, and the points
still open, are in [LICENSING.md](https://github.com/marcoparenzan/ScienceSharp/blob/main/LICENSING.md). This is not legal advice. If something here is yours and should not be, please open an
issue: it will be fixed or removed.
