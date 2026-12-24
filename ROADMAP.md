# MatSharp roadmap

## Language common core — step 2: reductions and scans on the shared kernels (2026-11-02, superseded)

The first version routed the simple calls from a bridge project; the history is below.

* **Reductions on the shared kernels (2026-12-13, M-16).** The split below is reversed: the kernels are part of `MatSharpLib` and there is one implementation of each reduction.
* **Dependency split (2026-11-06, decision M-14).** `MatSharpLib` references `MathemaSharp.Core` and `MathemaSharp.LinearAlgebra` and nothing else; the typed `\` solver and `mathema_solve` moved from the NDSharp bridge into the default engine. The kernels moved out of the bridge into the optional project `MatSharpLib.Kernels` (`ReductionFunctions.Register(engine)`, called last by the `matsharp` tool); a plain `MatEngine` keeps the original builtins and gives the same results.
* `MatSharpLib.Kernels` also provides `quantile`, `prctile` and `gradient` (kernels `Statistics.Quantile`; methods 1 to 9; checked against GNU Octave 11.3.0 with `ops/OctaveDiff.cs` and Octave's embedded tests with `ops/OctaveSuite.cs --kernels`, report `docs/octave-suite-kernels.md`). They are undefined in an engine that does not register the package.
* Versions: `MatSharp.Interpreter` 0.1.1-net11-preview.7, `MatSharp.NDSharp` .6, `MatSharp.Kernels` .1, `MatSharp` .6 (project references; no package produced, nothing published).
* Tests: Release suite 175 (baseline) → 301 passed. `ReductionBridgeTests` runs 119 expressions in a plain engine and in a bridged one and compares class, size and values (1e-12 relative), checks that plain calls reach the kernels and others do not, and the multi-output forms.
* `OctaveDiff` (which registers the bridge): 525 cases, 515 same, 10 different, the same ten as before. The Octave embedded tests, run with the bridge registered through a copy of the harness kept outside the repository: see the hand-off report for the block-by-block comparison.
* Behaviour change: `median([realmax realmax])` was `Inf` (the sum overflowed) and is `realmax`; `median` of values of opposite sign near `realmax` is 0, not `Inf`.
* Not routed: `mode`, `any`, `all`, `nnz`, `trapz`, `cumtrapz`, `histc`, `sort` and the rest of the §5.3 list; `any`/`all` treat NaN as zero in the original (MATLAB: non-zero), a defect left as it is.

## Engine-state consolidation verified — 2026-10-31

Warnings, implicit timer origin and short/long display format are isolated in engine
execution. Combined no-images gate passed33/33 (report20261031-181300); all five
inspected repositories clean after execution. MatSharp175/175, source Core129/129.
Octave before/after remained3265/5914 and515/525. No failure waived, test serialized
or expected value weakened. Direct runtime fallbacks and execution outside Run remain
excluded; no claim of same-engine concurrent or async execution safety. M-1 scoped
implementation awaits review, not a universal thread-safety certification.
Earlier pending-gate notes below are historical. No package or image review produced.

## M-1 format isolated (source branch, 2026-10-31)

Per-engine format state scoped during Run; legacy unscoped Display.LongFormat
field preserved. Deterministic pre-fix test failed; after three regression tests
suite175/175 (baseline172). Octave3265/5914 and differential515/525 unchanged.
Source interpreter preview.6; no package. Full gate after timer/format still pending.
All three named M-1 states are isolated in engine execution; direct runtime fallback
and direct Exec/Call outside Run remain explicit exclusions. Older state tables are historical.

## M-1 timer origin isolated (source branch, 2026-10-31)

LastTic moved into Interp; shared read-only monotonic clock retained for explicit
handle compatibility. Unit baseline169/169, after172/172. Octave before/after:
3265/5914 blocks pass, differential515/525 same. Source interpreter preview.5,
no package produced. Full gate after timer change remains pending; prior warning
gate is historical. Format remains process-wide, so M-1 is not fully resolved.

## M-1 warning routing fixed (source branch, 2026-10-31)

A deterministic regression test proved that construction of a second engine stole
warnings from the first. Interp.Run now scopes routing per execution thread and
restores the previous sink in finally; direct runtime fallback preserved.
Baseline 166/166, after 169/169; full ecosystem gate 33/33 with no-images,
report 20261031-162418. Source interpreter preview.4, no package produced.
Format and tic/toc remain process-wide; M-1 is only partially resolved.
Earlier process-wide warning-sink descriptions below are historical for engine Run.

## Language common core — step 0 (source branch, partial)

MatArrayViews provides explicit real-double shared-storage export/import in the
optional NDSharp bridge. Five new tests bring the Release suite from 161 to 166
passed. Existing builtins and conversion methods are unchanged. Bridge source
version is 0.1.1-net11-preview.4 and uses sibling NDSharp source; no package produced.
PySharp adapter and full ecosystem gate remain pending; this is not step-0 completion.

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
Done: see README "Graphics" (`stairs` and `set(gca, 'XScale'/'YScale', ...)` added 2026-12-24). Open: `surf/mesh/plot3` (NDSharp.Plot has `Poly3D`/`Line3D`), `errorbar`, `area`, grouped `bar`,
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

## Conformance (Octave's own tests)

`docs/octave-suite.md` is generated by `ops/OctaveSuite.cs` (OPENPOINTS M-12). First run: 41.2%; after two rounds of fixes (parser, `assert`, extra outputs, dense sparse emulation, reduction options, the differences found against a real Octave): 55.2% of the 5914 test blocks of the 281 functions MatSharp shares with Octave 11.3.0. Worklist, by impact:

- [ ] Argument validation: about 730 `%!error` blocks expect an error for invalid calls and options that MatSharp accepts (`validateattributes`, argument counts, bad option names).
- [ ] Result shapes and classes: dimensions of empty/N-d results (`sum`, `unique`, `interp1`, `datestr`, `regexp`), `single` and integer class propagation, complex-vs-real results in `min`/`max`.
- [ ] Options: weights in `var`/`mean`, `interp1` extrapolation and methods.
- [ ] Missing: `ppval`, `resize`, `onCleanup`, `mat2cell`, `lastwarn`; general (non-symmetric) `eig`, complex `inv`.
- [ ] Real sparse storage (today `sparse` is a flag on a dense matrix) and the sparse-preserving operations.
- [ ] Parser: command syntax for any function (`close name`), `x(j++)`.
- [ ] Re-run `ops/OctaveSuite.cs` after each change and commit the new `docs/octave-suite.md`.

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

## Electronics course: what it needs here (2026-12-20, planned)

Plan and order: [Courses/Electronics/PLAN.md](../Courses/Electronics/PLAN.md). Each item is due just before the chapter in brackets (part.chapter).

- [x] Wrong results with complex matrices (M-17) and complex `\`, `inv`, `lu`, `qr`, `svd`, `chol` [3.1]: 2026-12-20. `filter` [13.11] came with it.
- [x] `ode45`, `odeset`, `integral`, `fzero`, `circuit_dc`, `circuit_tran` (2026-12-20); no events, no dense output beyond cubic.
- [x] `stem` [3.10], `circuit_ac` [3.4].
- [ ] `eig(A,B)` [4.10].
- [ ] `tf`, `zpk`, `pole`, `zero` [4.3], `pzmap`, `surf` [4.4], `residue`, `step`, `impulse`, `lsim` [4.5], `bode`, `unwrap`, `xline`, `yline` [4.6]. `tf` needs a built-in value type with operators.
- [ ] `feedback`, `series` [9.1], `nyquist`, `margin` [9.5], `butter`, `cheby1`, `besself`, `freqs` [11.2], `rlocus` [13.4], `ss`, `place`, `lqr` [13.9], `c2d` [13.11], `freqz` [13.12].
- [ ] Circuit simulator functions on the MathemaSharp circuits library [1.8, 2.7, 3.4, 5.3, 6.9, 15.7]; `stairs` [15.12]; Clarke and Park [15.15]; photovoltaic functions [16.1]. `stairs` done 2026-12-24.
- [x] Missing built-ins found while writing the lessons (OPENPOINTS M-19): degree and reciprocal trigonometric functions, `sech` family, `besselj`, `merge`/`ifelse`, `stairs`, `YScale`: 2026-12-24.
- [ ] `bessely`, `besseli`, `besselk`; `besselj` of a negative argument with a non-integer order (complex result).
- [ ] `audioread`, `audiowrite`, `sound` [14.1], `hann`, `hamming`, `blackman` [14.3], `spectrogram` [14.4], `fir1`, `tf2sos`, `sosfilt` [14.7].

- [x] `schematic` [1.1]: circuit diagrams drawn by PlotSharp, shown in the notebook as SVG: 2026-12-20.
- [ ] Subscripts in plot texts: `title`, `xlabel`, `legend` and `text` show `R_{th}` and `v_o` as typed, while MATLAB and Octave draw the subscript (found in 1.5, 2026-12-20). `schematic` already draws them.

New chart functions wait for M-5; schematics do not, NDSharp.Plot has nothing similar.

- [ ] Plot layout: a subplot title overlaps the tick labels of the panel above it in stacked subplots (seen in the electronics course, 2026-12-20).
- [ ] `bar` with a matrix draws one flat series instead of grouped bars (seen in the electronics course, 2026-12-20).
