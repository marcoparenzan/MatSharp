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
| M-12 | **A standard test suite exists, but it is Octave's, not MATLAB's.** GNU Octave embeds its tests in the source as `%!assert`, `%!test` and `%!error` blocks; the source (11.3.0 at ftp.gnu.org/gnu/octave) can be downloaded and the blocks for the functions MatSharp implements extracted and run. They are GPL-3: do not copy them into this MIT repository, download them at test time into `BuildArtifacts` and commit only the harness and a per-function pass/fail summary. The other route is differential testing against a real Octave (as PySharp does against CPython in its `Oracle` tests); Octave is not installed here (`winget` is). MATLAB has no public conformance suite and no formal language specification, and Octave differs from MATLAB in places. MatSharp would need `assert`, `fail`, `error` with ids and the `%!shared` / `%!function` conventions; many tests use features it lacks (such as `classdef`), so expect a pass rate and a known-failures list, not 100%. Not built. | open — proposal |
