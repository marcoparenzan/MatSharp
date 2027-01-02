# MatSharp — Usage

## Installation

### Prerequisites

- **.NET 11 SDK.** MatSharp targets `net11.0` only. No MATLAB, no Octave, no native dependency for the language core.
- Graphics use NDSharp.Plot, which brings SkiaSharp natives (Windows x64 tested).

### As a global tool (`matsharp` on PATH)

From the suite installer:

```powershell
D:\Dev\Science\ScienceSharp\Install-Suite.ps1 -Tools
```

Or by hand, from the local feed:

```powershell
dotnet tool install --global MatSharp --add-source D:\Dev\NuGetLocalFeed --prerelease
dotnet tool update  --global MatSharp --add-source D:\Dev\NuGetLocalFeed --prerelease   # later
matsharp --help
```

From a checkout:

```powershell
cd src
dotnet pack MatSharp/MatSharp.csproj -c Release
dotnet tool install --global --add-source MatSharp/bin/Release MatSharp
```

A changed tool needs a new `<Version>` in `MatSharp.csproj`. Uninstall: `dotnet tool uninstall --global MatSharp`.

### As a library

```powershell
dotnet add package MatSharp --source D:\Dev\NuGetLocalFeed --prerelease
```

`MatSharp` is the interpreter and the tool; `MatSharp.NDSharp` bridges `Mat` and `NDArray`; `MatSharp.Plot` is the graphics layer.

### In notebooks

See [Notebook kernel](#notebook-kernel).

### In VS Code

| What | State |
| --- | --- |
| **MatSharp extension** `marcoparenzan.matsharp` (in `vscode-extension/`) | Built, 0.1.0: `.msharp` language with MATLAB/Octave highlighting; Run File, Run File and Show Figures (opens what `--figures` wrote), Run Selection or Line, Start REPL, status bar version. Needs tool `0.1.1-net11-preview.5` or newer. Diagnostics, IntelliSense and a debugger are not there. |
| Notebooks | With the JupyterSharp extension and the `matsharp` kernel, see [Notebook kernel](#notebook-kernel). |

Without the extension, run a file from a terminal with `matsharp run file.m`.

## Notebook kernel

The `matsharp` kernel of JupyterSharp (MATLAB/Octave cells on the MatSharp interpreter) installs from the NuGet feed:

```powershell
D:\Dev\Science\ScienceSharp\Install-Kernels.ps1 -Kernels matsharp -Register
```

## Typed views from a source checkout

Reference `src/MatSharpLib.NDSharp/MatSharpLib.NDSharp.csproj` and keep the sibling
NDSharp and MathemaSharp checkouts available. `ToView` returns the `NDArray<double>` of `MathemaSharp.Arrays`
(it was `NDSharp.ArrayView<double>` until 2026-12-12); the adapter is in the package `MatSharp.NDSharp` 0.1.1-net11-preview.6 of the local feed, with `MatSharp.Interpreter` 0.1.1-net11-preview.9.

```csharp
using MatSharpLib.NDSharpBridge;
using MatSharpLib.Runtime;
var matrix = Mat.Matrix(2, 2, [1, 2, 3, 4]);
var view = MatArrayViews.ToView(matrix);
var restored = MatArrayViews.FromView(view); // same double[]
```

Only real dense double matrices are supported. Arbitrary strided views cannot be
represented by Mat without copying; use the existing `Bridge.FromNd` for conversion.
Do not mutate shared buffers during interpreter execution.

## Multiple engines and warnings

On the source branch `agent/m1-warning-isolation`, give each MatEngine its own
output/error writers. Warnings during Run, RunFile and Eval remain with that engine.
Do not execute the same engine concurrently or change its writers during execution.
CaptureOutput temporarily replaces writers and restores them on exceptions.
Direct static runtime calls retain the shared Ops.Warn fallback. On the subsequent
`agent/m1-timer-isolation` branch, implicit tic/toc belongs to each engine; explicit
tokens retain their previous encoding. On `agent/m1-format-isolation`, format short/long also persists independently per
engine; new engines default short. Unscoped Display calls retain their shared legacy
fallback. Do not infer isolation for direct Interp.Exec/Call outside Run. Interpreter source version preview.4 has not been packaged.

## Commands

```text
matsharp run <file.m>        run a script
matsharp -e "<code>"         run code
matsharp [repl]              interactive session ('exit' leaves)
--figures <dir>              write open figures to <dir>/figure<N>.png, and schematics to schematic<N>.svg, when the program ends
```

## First steps

```powershell
matsharp -e "A = magic(4); disp(A(2:3, [1 end])); x = A \ [1;2;3;4]"
matsharp run samples\navierstokes\ns_selftest.m
matsharp --figures out run samples\navierstokes\ns_plots.m
```

Embedding:

```csharp
var engine = new MatEngine();                    // one engine = one workspace
engine.Run("x = linspace(0, 1, 5); y = x.^2;");
engine.SetVariable("k", 3.0);
Console.WriteLine(engine.CaptureOutput("disp(sum(y) * k)"));
```

### Objects of the host

`MatSharp.Interpreter` `0.1.1-net11-preview.17` and newer: derive from `MObject` to give a script an object it uses with a
dot (`obj.name`, `obj.name = value`, `obj.method(a, b)`). It is a handle, not an array: keep several of them in a cell.

### Running scripts you do not fully trust

Both limits are off by default. `MatSharp.Interpreter` `0.1.1-net11-preview.11` and newer:

```csharp
engine.Interp.AllowHostAccess = false;                   // no getenv, pwd, cd, run, source, addpath, rmpath, exit
engine.Interp.SearchPaths.Add(scriptsFolder);            // the only place .m files are found, by plain name
engine.Interp.CallTimeLimit = TimeSpan.FromSeconds(2);   // for each call from the host
```

A restricted function throws `MatException` (`MatSharp:restricted`); `savefig`-like functions of `MatSharp.Plot`
(`saveas`, `exportgraphics`, `print`) are refused too (preview.7). A call over the time limit throws
`MatTimeLimitException`, which the script cannot catch. The time is checked between statements and loop iterations, so
one long vectorised operation is not interrupted. Memory is not limited: for hostile code, run it in a separate process.

The supported language and libraries are in [README.md](README.md#what-works). Thread-safety: one engine per thread at a time, but
three process-wide statics still leak between engines (see [OPENPOINTS.md](OPENPOINTS.md), M-1).

## Build and test from source

```powershell
cd src
dotnet build MatSharp.slnx -c Release
dotnet test MatSharpLib.Tests -c Release       # 133 passed at the last gate
```

## Data files

`M = readmatrix('data.csv')` reads a delimited text file (comma, semicolon, tab or spaces) as numbers. Lines before the first one with a number are a header; a field that is not a number (text, date, empty) becomes `NaN`. No options.

## Differential equations, quadrature, roots and circuits

Interpreter 0.1.1-net11-preview.13 or later.

```matlab
[t, y] = ode45(@(t, y) -y, [0 1], 1, odeset('RelTol', 1e-8));
area = integral(@(x) sin(x), 0, pi);
root = fzero(@cos, [0 2]);
circuit = {'V1 in 0 step(0,5,0)', 'R1 in out 1k', 'C1 out 0 1u'};
s = circuit_tran(circuit, 1e-5, 5e-3);           % s.t, s.nodes, s.v; optional 4th argument 'euler'
d = circuit_dc(circuit);                         % d.v, d.current, d.power
a = circuit_ac({'V1 in 0 1', 'R1 in out 1k', 'C1 out 0 1u'}, logspace(1, 5, 100));   % complex a.v
stem(1:10, (1:10).^2)
```

`circuit_dc`, `circuit_tran` and `circuit_ac` have no MATLAB counterpart. `integral` and `fzero` call the function one point at a time.
`ode45` has no events.
