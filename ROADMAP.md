# MatSharp roadmap

## Current ecosystem status — 2026-10-28

The active ecosystem targets .NET 11 RC3. Current names are MathemaSharp (formerly Numbers) and JupyterSharp (formerly JupyterNet); historical references below retain the old names. The full ecosystem gate passed, including packaged typed language interop: Decimal128 precision at 1e-25 survives the registered LU/QR solver adapter. Generic real 2D matrices and typed backslash are implemented; underdetermined systems and typed complex/N-D support remain open. See MathemaSharp/USAGE.md and ROADMAP.md for current contracts. The milestone counts below are historical, not current suite totals.

**M1 — language core (done).** Lexer/parser, value model, indexing, operators, ~360 builtins, `matsharp` CLI/REPL,
63 tests, Navier-Stokes lid-driven cavity validated against Ghia et al.  **M2 bridge + M3 graphics v1:** 108 tests; general `eig`/`roots`/`poly`: 118.

## M2 — NDSharp bridge (done) and Numbers (open)
Done: `MatSharpLib.NDSharp` — `Mat` ⇄ `NDArray` (zero-copy for real data), `fft ifft fft2 ifft2 fftn ifftn fftshift ifftshift`.
Open:
* **General `eig`, `roots`, `poly`: done** (`np.Eig` was written in NDSharp, so PySharp's `numpy.linalg.eig` has it too). Still open: complex `\`, generalized `eig(A,B)`, `svd` from NDSharp.
* `MatSharpLib.Numbers`: expose `Numbers.TimeSeries` (AR/ARIMA/GARCH/Kalman/STL…) as MATLAB-style functions and the `Numbers.Core`
  precision types. Needs the `Numbers.Core` generalisation (it is net11-only today).
* `rand` on NDSharp's PCG64 (cross-language reproducible with PySharp), `fzero`, `fminsearch`, `ode45`, `integral`, `interp2`, `filter`, `conv2`.

## M3 — graphics (first version done)
Done: see README "Graphics". Open: `surf/mesh/plot3` (NDSharp.Plot has `Poly3D`/`Line3D`), `errorbar`, `area`, `stairs`, grouped `bar`,
`streamslice`/streamlines, SVG output, `Charts.csx` of the Numbers notebooks to be replaced by calls into the shared chart library.
*Updated 2026-10-29:* the marching-squares code is no longer to be ported from `NavierStokes.Core/Charts.cs`: it already lives in the shared
PlotSharp library (`Charts.MarchingSquares`, `RectilinearContours`), which NDSharp.Plot now consumes for linear contours. Which categories stay in
NDSharp.Plot and which move to PlotSharp is the open scope decision R03/R14 in the `Science` ROADMAP.md; do not start new MatSharp plot work
before it is taken.
## M4 — Jupyter kernel
`JupyterNet.Kernels.MatSharp` following `PySharpKernel`: persistent engine per notebook, last-expression echo (MATLAB prints
unterminated statements already), rich output (`display_html`, images from M3). Cells run through `MatEngine.Run`.

## M5 — data
`NDSharp.Frame` → `table` (`readtable`, `groupsummary`, `head`), `NDSharp.Image` → `imread/imfilter/imresize`,
`NDSharp.Wavelets` → `dwt/idwt/wavedec`, file I/O (`fopen/fgetl/fscanf/csvread/load/save`), `datestr/datenum/datetime`.

## M6 — language gaps
`containers.Map`, `inputParser`, `classdef` (subset), `string` class and `"…"` arrays, `try … catch ME` with `ME.stack`,
`nargin(fn)`, `evalin/assignin`, `inputname`, N-d `permute/cat` coverage, `int64` exactness, MATLAB-exact display.

## Performance backlog
Direct loops for `+ - .* ./` (no delegate), cached index offsets, fused elementwise chains, in-place `A = A + B` when `A` is
unshared. Target: 41×41 cavity in < 5 s.

## Concurrency and process-wide state

An engine-per-request host or a notebook server runs several `MatEngine`s in one process (each `Run` already executes on its own 256 MB-stack
thread). `MatSharpLib.Plot` keeps its state per engine (`PlotSession`) and the random generator is per `Interp`, but three pieces of state are
still **process-wide statics**, so one engine's setting leaks into another:

| state | where | symptom |
|---|---|---|
| `tic`/`toc` start time | `SystemFns.lastTic` | `toc` in one session measures from another session's `tic` |
| `format long` | `Display.LongFormat` | switching format in one session changes every session's display |
| warning sink | `Ops.Warn` (static `Action`) | warnings go to the **last engine created**, not the one that raised them |

Plan: move all three into the `Interp` (a field each, exposed to builtins through the `Interp` they already receive; `Ops.Warn` becomes a
parameter of the matrix routines that can warn, or a thread-static set by `Interp` for the duration of a call). Then add the tests that PySharp has:
two engines with different settings, settings persisting across `Run` calls of one engine, and a concurrent check with many engines. Also write down
the **thread-safety contract** of `MatEngine` (one engine per thread at a time; many engines per process) in the README, and make sure every new
bridge (`NDSharp`, `Plot`, the future Jupyter kernel) registers functions per engine and keeps no mutable statics.

The NDSharp/NDSharp.Plot dependencies are in better shape after the fixes made while auditing PySharp (the colormap registry is now safe to use from
several threads); `PrintOptions.Default` in NDSharp is still a single shared object and is not used by MatSharp.

