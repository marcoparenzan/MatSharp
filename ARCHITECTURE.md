# MatSharp architecture

Design decisions, with the *why*, so they can be revisited when the library is wired to NDSharp / Numbers.

## Typed view adapter (common-core step 0, partial)

`MatArrayViews` lives in the optional NDSharp bridge, not in the interpreter core
(`MatSharpLib`, which references only `MathemaSharp.Core` and `MathemaSharp.LinearAlgebra`). Export snapshots metadata and shares real dense class-double
storage. Complex, class-tagged and sparse-flagged matrices are rejected. Import
requires whole-buffer column-major storage and zero offset; singleton strides are
irrelevant, while arbitrary slices/broadcast/reversal are rejected rather than copied.
Rank-zero imports become 1x1; rank-one imports explicitly become row vectors.
Shared writes bypass interpreter copy-on-write and need external synchronization.
The typed array is `MathemaSharp.Arrays.NDArray<double>`, the same one NDSharp exposes through `AsTyped`. The source ProjectReference stands
until the packages that contain it are packed; no release produced.

## Per-engine command-window format

Interp owns LongFormat and a readonly provider. Run installs a thread-local Display
provider and restores it in finally, alongside warning routing. SystemFns format
sets the active interpreter field; scalar, row and scaling display paths read the
current provider. Public Display.LongFormat remains a legacy fallback outside Run,
not a field renamed or converted to a property. New engines default short, format
persists between calls and after exceptions. Three tests verify independent short/
long sessions, persistence/defaults and concurrent engines. No async-flow guarantee.

## Per-engine implicit timer origin

SystemFns retains a shared monotonic read-only Stopwatch for explicit timestamp
compatibility, but LastTic belongs to Interp. Both tic registrations and zero-argument
toc use that engine field. Explicit tokens remain UInt64-class microseconds encoded
in Mat's double storage; decoding/order unchanged. Default no-tic origin remains zero.
Three tests cover cross-engine reset, explicit handles and persistence between Run
calls. Tests use lower elapsed-time bounds, not a brittle maximum scheduler delay.
Octave suite/differential counts unchanged. Format state remains shared.

## Engine-scoped warning routing

Interp owns its warning delegate; construction no longer mutates Ops.Warn.
Interp.Run saves a thread-local scoped sink, installs the current engine sink, and
restores it in finally. LinAlg warning sites use EmitWarning, which prefers scoped
routing and otherwise retains the public legacy Ops.Warn fallback for direct calls.
This fits synchronous engine execution on its dedicated large-stack thread; it is
not an async-context contract. Direct Interp.Exec/Call without Run is not covered.
Three regression tests cover constructor ownership, error/capture paths and eight
concurrent engines. No process-wide test serialization or weakened assertion used.

## 1. Overview

A classic **tree-walking interpreter**, the same pipeline as PySharp:

```text
source ──► Lexer ──► tokens ──► Parser ──► AST ──► Interp ──► values
                                                    ├─ Runtime (Mat, MCell, MStruct, MFunc, Indexer, Ops, LinAlg)
                                                    ├─ Builtins (registered by name)
                                                    └─ search path ──► .m function files / scripts
```

Public facade: **`MatEngine`** (one engine = one workspace; `Run` keeps variables between calls, which is what a REPL or a
notebook kernel needs).

## 2. Value model — `Runtime/Values.cs`

| MATLAB | C# |
|---|---|
| numeric / logical / char array | `Mat`: `MClass Class`, `double[] Re`, `double[]? Im`, `int[] Dims`, **column-major** |
| cell array | `MCell`: `MValue[] Data` |
| struct array | `MStruct`: ordered field names → `MValue[]` per field (scalar struct = 1×1) |
| function handle | `MFunc`: name, or `AnonFunc` AST + captured variables |

**Decision — one `Mat` type for every numeric class, data stored as `double[]`.** `int8…uint64`, `single`, `logical` and `char`
are a class tag over the same buffer; arithmetic runs in double and is *saturated/rounded to the class* afterwards
(`Mat.Sat`). It keeps ~360 builtins single-path instead of one generic implementation per class. Cost: `int64`/`uint64`
lose exactness above 2^53 (documented limitation); `single` is emulated by rounding to float after each operation.

**Decision — own column-major storage instead of NDSharp's `NDArray`.** NDSharp is row-major with strided views; MATLAB's
linear indexing, `reshape`, `A(:)` and `end` all depend on column-major order. Wrapping NDSharp would mean paying a
re-layout on every operation or giving up views. NDSharp is used where it is the better implementation (FFT, linalg,
plotting, frames, wavelets) through **bridge projects** that convert at the boundary. `MatSharpLib` itself references only
MathemaSharp (`Core`, `Arrays`, `Kernels`, `LinearAlgebra`; BCL only): reductions, scans, linear algebra and broadcasting are
written there once. Column-major data is an ordinary layout for them: shapes reversed, MATLAB's broadcasting is NumPy's.

**Decision — char is a number class.** `'abc'` is a 1×3 `Mat` of class `Char` with code points in `Re`; double-quoted strings
are the same with a `DoubleQuoted` flag (Octave-style). No separate `string` class in v1.

## 3. Copy-on-write — `MValue.Bound` / `Shared`

MATLAB has value semantics, but `A(i,j) = x` inside a loop must not copy `A`. Values are mutable objects with two flags:
binding a value to a variable/container sets `Bound`; binding an already-bound value sets `Shared`. An indexed store
mutates in place only if the target is not `Shared`; otherwise it clones first. Literals cached in the AST are born
`Shared`, so they are never mutated. Containers mark their children `Shared` when cloned, so nested stores
(`s.a(3).b{2} = v`) copy only the path that is actually modified.

## 4. Lexer — `Lexing/Lexer.cs`

MATLAB is not context-free at the token level, so the lexer carries the context so the parser doesn't:

* `'` is *transpose* after a value token (identifier, number, `)`, `]`, `}`, `'`) and a *string start* otherwise; inside
  `[ ]` / `{ }` whitespace before `'` forces a string (`[a' b']` vs `['a' 'b']`).
* Inside `[ ]` / `{ }` whitespace separates elements: a synthetic `,` is inserted when whitespace is followed by something that
  starts a value (`[1 -2]` → two elements, `[1 - 2]` → one). Newlines become `;`. The `)` closing `@(x)` is not a value end,
  so `{@(x) x+1, @(y) y}` works.
* `end` inside any `(` or `{` is the `EndIdx` token (last index); elsewhere it is a block keyword.
* Command syntax (`hold on`, `format long`, `close all`, …) is folded into one `Command` token when the word is in a fixed list
  and appears at statement start.
* `1.*x` lexes as `1 .* x` (a dot before `* / \ ^ '` is not part of the number).

## 5. Parser — `Parsing/Parser.cs`

Precedence (low→high): `||` `&&` `|` `&` comparisons, `:`, `+ -`, `* / \ .* ./ .\`, unary `+ - ~`, `^ .^ ' .'`.
Unary minus is below power (`-2^2 = -4`) while the exponent accepts a sign (`2^-1`). Transpose and power share a level and
associate left (`a^b'` = `(a^b)'`). Parenthesised expressions are kept as `Postfix("()")` nodes: they stop an expression
from being an lvalue/cs-list, and let `func2str` print the original grouping. Statement terminators carry the print flag
(`;` suppresses display). Functions without a terminating `end` (function files) end at the next `function` or EOF.

## 6. Evaluation — `Interpretation/Interp.cs`

* **Flow without exceptions.** `Exec` returns `Flow {Next, Break, Continue, Return}` instead of throwing — .NET exceptions
  are ~100× slower and `break`/`return` sit in hot loops. (PySharp uses exceptions here; MATLAB code is loop-heavy.)
* **Calls.** An identifier resolves to: variable → script-defined function → built-in → `.m` file on the search path
  (current directory included). `a(...)` is an index if `a` is a variable, a call otherwise; the call/index decision is
  therefore made at run time, as in MATLAB. Dotted names (`containers.Map(...)`) are resolved when the root is not a variable.
* **`end`.** A stack of `(indexed value, position, count)` is pushed while evaluating index arguments; function-call arguments
  do not push, so `x(min(end, 3))` binds `end` to `x`.
* **cs-lists.** `c{:}`, `s.f` on a struct array, and `[...]`/`{...}`/call arguments expand multiple values.
* **Assignment.** `AssignInto` recursively walks an accessor chain (`.f`, `(i)`, `{i}`), creating structs/cells on demand, with a
  direct path for `A(i,j) = scalar` on an unshared real matrix (the case that dominates numeric loops).
* **Errors.** `MatException` (identifier + message) is catchable by `try/catch`; the line number is attached while unwinding
  (exception filter, no rethrow). Recursion is limited to 256 and the engine runs on a 256 MB stack thread.

## 7. Numerics

* **Broadcasting** is implemented once (`Ops.ZipRaw` + `BroadcastMap`) with fast paths for scalar/scalar, array/scalar and
  equal shapes. Results narrow to real when all imaginary parts are zero (MATLAB behaviour).
* **Integer classes** saturate and round half away from zero; mixing two different integer classes is an error.
* **Linear algebra** (`LinAlg`, `LinAlgFns`): column-major LU with partial pivoting (`\`, `inv`, `det`), Householder QR
  (least squares / minimum norm), one-sided Jacobi SVD (`svd`, `norm(A)`, `rank`, `cond`, `pinv`), cyclic Jacobi for
  *symmetric* `eig`. General (non-symmetric and complex) `eig`, `roots` and `poly` come from the NDSharp bridge (`np.Eig`: complex Schur form by shifted QR); symmetric input stays on the Jacobi path, which returns ascending eigenvalues like MATLAB.
* **printf** (`Printf.cs`) re-implements C `%d %i %u %f %e %g %x %o %c %s` with flags, width, precision, `*`, MATLAB's format
  recycling over all arguments, and the "`%d` with a non-integer switches to `%e`/`%f`" rule.

## 7b. Bridges: NDSharp and graphics

`MatSharpLib` does not depend on NDSharp; NDSharp-backed features live in separate projects that register functions into an `Interp`.

* **`MatSharpLib.NDSharp`** (`Bridge.ToNd` / `FromNd`): a real `Mat` becomes an `NDArray` **without copying** — NDSharp supports explicit
  strides, so the column-major buffer is wrapped as a strided view (read-only use). Complex data is copied into a `Complex[]`. Results
  come back as a new column-major `Mat`. FFTs run along MATLAB's default dimension (first non-singleton); `ifft` drops rounding-level
  imaginary parts when the spectrum is conjugate-symmetric, as MATLAB does.
* **`MatSharpLib.Plot`** keeps a `PlotSession` per engine (open figures, current axes, `hold` flags, handle table) and implements the MATLAB
  functions over `NDSharp.Plot`. Image/contour data are converted to **row-major** (NDSharp.Plot's convention) at the boundary.
  MATLAB-specific behaviour lives here, not in NDSharp: default colour order, `LineSpec`, `hold off` replacing axes content,
  `quiver.m`'s autoscale (`0.9*sqrt(delx^2+dely^2)`), `imagesc` axis orientation, solid contour lines, 560x420 default figure.
* **What went into NDSharp.Plot (2.6.x) so every language can share it:** `Quiver` (arrow field artist), `Figure.AddColorbar`
  (previously buried in the Python binding) and a tick-at-the-axes-edge fix found while drawing the cavity. The "array → artist" glue
  (`plot`, `imshow`, `bar`…) is still per-binding because it is entangled with each language's argument conventions
  (kwargs vs LineSpec); a neutral fluent layer in NDSharp.Plot is the next step if a third binding needs the same code.

## 8. Performance notes

* The evaluator needs `TieredCompilation=false` in the host (set in `MatSharp.csproj` and the test project): with tiered JIT the
  hot loops stay in tier-0 code for seconds — measured 5× slower on array operations. Library users embedding MatSharp in a
  process they don't control can set `DOTNET_TieredPGO=0` for a smaller gain.
* Vectorised code is the intended path: a 41×41 cavity to steady state (4413 steps, ~700 array statements per step) takes ~17 s.
  Known next steps: avoid delegate calls for `+ - .* ./`, cache `Offsets` for repeated index shapes, fuse chains of elementwise
  operations.

## 9. Testing

`MatSharpLib.Tests` — lexer cases, ~60 language-semantics cases (indexing, growth/deletion, copy-on-write, closures, cs-lists,
printf, integer classes, complex numbers, errors, display) and the **Navier-Stokes benchmark** (see README). Each test states
its expected value from MATLAB semantics, not from the implementation's output.

**The Octave suite.** `ops/OctaveSuite.cs` runs the tests that GNU Octave 11.3.0 embeds in its own source (`%!assert`, `%!test`, `%!error`, with `%!shared` and `%!function`) against MatSharp, for the functions MatSharp implements. The tests are GPL-3: the program downloads the source tarball into `BuildArtifacts` (once), runs the blocks in memory with a timeout per test, and commits only the counts per function (`docs/octave-suite.md`); the per-test status and engine messages go to `BuildArtifactsMatSharpoctave
esults.csv`. Run it with `dotnet run --file ops/OctaveSuite.cs` (about 10 s once the tarball is there). Since 2026-10-30 `Builtins/OctaveFns.cs` holds the additions this suite showed to be missing (extra outputs, helpers, the dense sparse emulation, reduction options), and `assert (observed, expected [, tol])` follows Octave (NaN equals NaN, size and class checks). `ops/OctaveDiff.cs` is the second harness: it runs `ops/octave-diff-cases.txt` (525 expressions of our own) in MatSharp and in a real GNU Octave (found through `--octave`, `OCTAVE_CLI`, the PATH or the per-user install folder), compares `class | size | mat2str` and writes `docs/octave-diff.md`. Both harnesses append a line to the test-run log in `BuildArtifactslogs`. The Octave suite is a conformance indicator, not a gate: Octave is not MATLAB, and many Octave tests use `classdef`, sparse matrices, graphics or Octave's own error-message texts.

## 10. Known deviations from MATLAB

* Complex matrices are factorised by `MathemaSharp.LinearAlgebra.ComplexLinearAlgebra` (`Runtime/LinAlg.cs`). Real built-ins get their complex form in
  `Builtins/ComplexFns.cs`, registered after the others: it is used only when an argument is complex, so the real path does not change. A function
  with no complex form must raise an error, never read the real part only;
* Numeric display is an approximation of `format short` (scale factors, column splitting and complex matrices are simplified);
  a logical scalar prints as `x = 1` (Octave style) rather than MATLAB's `x = logical 1`.
* `rand`/`randn` use .NET's generator: sequences differ from MATLAB's Mersenne Twister for the same seed.
* No `classdef`, no `containers.Map` yet, no file I/O beyond `fprintf` to stdout/stderr (see ROADMAP).
* Graphics: PNG output only, no 3-D surfaces yet, `parula` is mapped to `viridis`, `LineWidth` is drawn as `1 + w` points to look like MATLAB's thin default.
* `eig` order: symmetric → ascending; non-symmetric → ascending real part, conjugate pairs with the positive imaginary part first; `roots` → decreasing modulus. MATLAB's own order is LAPACK-defined and can differ for some inputs. Generalized `eig(A,B)` and complex linear solves (`\`) are not implemented.




## Alignment with Science / MathemaSharp

Build output: D:\Dev\BuildArtifacts\MatSharp; packages: D:\Dev\NuGetLocalFeed.
MatSharpLib.NDSharp uses NDSharp 2.8.0 and a source reference to the sibling library MathemaSharp.LinearAlgebra.
The language representation remains Mat with a column-major double buffer; it does not yet support Decimal32/64/128.
`NDSharpFunctions.Register` also registers `mathema_solve(A,b)` and `mathema_rcond(A,b)`: real-double adapters to the shared solver with diagnostics.
A must be 2D, b a column, inputs real. The copy explicitly preserves the column-major order. They do not change the semantics of backslash, 1-based indexing or A(:).
`mathema_rcond` requires b because it uses the complete diagnostics; it is not a universal substitute for MATLAB's rcond function.
Last verification: Release build without warnings/errors and 121 tests passed, including 3 new tests.
Open: generic numeric storage and operators in the language, Decimal, CLR binding, PlotSharp adapter, notebook kernel and NuGet consumption of the bridge.

## CodeSharp adapter

`MatSharp.CodeSharp` implements the CodeSharp contract (`MatSharpLanguage` : `ILanguage`, id `matsharp`, extension `.m`). The interpreter does not depend on CodeSharp; only this adapter does. Cancellation and input redirection are not claimed (the engine cannot interrupt a script); values are MValue. Tests: `CodeSharpAdapterTests`.

