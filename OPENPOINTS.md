# MatSharp — Open points

Suite-wide points are in [../ScienceSharp/OPENPOINTS.md](../ScienceSharp/OPENPOINTS.md). The detailed backlog is in [ROADMAP.md](ROADMAP.md).

| # | Point | Status |
| --- | --- | --- |
| M-1 | Three pieces of state are process-wide statics, so one engine's setting leaks into another: `tic`/`toc` (`SystemFns.lastTic`), `format long` (`Display.LongFormat`), warning sink (`Ops.Warn`). Plan: move them into `Interp`, add multi-engine tests, document the thread-safety contract. | open |
| M-2 | **VS Code extension** `marcoparenzan.matsharp` 0.1.0 is built and installed (run file, run and show figures, run selection, REPL, status bar). Open: diagnostics, IntelliSense, debugger, a click-through test in VS Code (only the command building and text clean-up are unit-tested, 8 tests), and the grammar was not rendered in VS Code. | partly done |
| M-3 | **Jupyter kernel** (roadmap M4): there is no MatSharp kernel, so no notebooks. It would follow `PySharpKernel` as a JupyterSharp plugin (`JupyterSharp.Kernels.MatSharp`). | open |
| M-4 | `matsharp` `0.1.1-net11-preview.5` is installed globally (2026-10-30). Older `.3` and `.4` packages remain in the feed. | done |
| M-5 | New plot work must wait for the scope decision R03/R14 (which chart categories stay in NDSharp.Plot and which move to PlotSharp). | blocked on suite |
| M-6 | Language gaps (roadmap M6): `containers.Map`, `inputParser`, `classdef`, `string` class, `try … catch ME` with `ME.stack`, `evalin/assignin`. | open |
| M-7 | Numerics gaps (M2): complex `\`, generalized `eig(A,B)`, `svd` from NDSharp, `rand` on PCG64, `fzero`, `fminsearch`, `ode45`, `integral`. `MatSharpLib.Numbers` needs the Mathema generalisation. | open |
| M-8 | Graphics (M3): `surf/mesh/plot3`, `errorbar`, `area`, `stairs`, grouped `bar`, streamlines, SVG output. | open |
| M-9 | Performance target: 41×41 cavity in under 5 s. Not measured since the .NET 11 move. | open |
| M-10 | Only Windows x64 tested; the SkiaSharp natives on Linux and macOS are unverified. | open |
| M-11 | The README still calls the sibling JupyterSharp "JupyterNet" in places. | open |
| M-12 | **Octave's embedded tests, run against MatSharp.** Built on 2026-10-30: `ops/OctaveSuite.cs` downloads the Octave 11.3.0 source, runs the `%!` blocks of the functions MatSharp implements in memory (they are GPL-3, so nothing is copied into this MIT repository) and writes `docs/octave-suite.md` with counts only. First result: of 1115 Octave functions with tests, MatSharp has 265 (5658 test blocks); **2330 pass (41.2%)**, 1504 give a different result, 748 raise an unexpected error, 655 call something MatSharp lacks, 314 `%!error` blocks raise an error with another message. The biggest causes, in order: sparse matrices (`sparse`, `sprand`, `speye`: about 470 blocks, spread over `isequal`, `sum`, `min`, `max`, `sort`...); builtins returning fewer outputs than Octave's ("too many output arguments", about 200: `cummax`, `cummin`, `var`, `eig`, `inv`...); statement forms the parser rejects (about 360 blocks; `median` alone accounts for 183 and `mode` for 70, so one or two syntax forms probably explain most of them); `onCleanup`, `fail` and a few helpers; `eig` for non-symmetric matrices in some forms; functions not defined for complex values. Octave is not MATLAB, so 100% is not the target; the table is a worklist. **Differential testing against a real Octave is still not done**: Octave is not installed here (`winget` can install it; not done without your say-so). | partly done — harness built, failures are the worklist |
