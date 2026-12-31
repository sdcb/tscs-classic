# Experiment 0225: day1231 p06-set C5 collection constructor inference and unique-symbol widening

- Date: 2026-12-31 / 2027-01-01 (Asia/Shanghai), night / p06-set.
- Status: **Accepted draft revision migrated as part of the cumulative set2 patch into `p06-anchor`.** The confirmed regression in this draft was superseded by Experiment 0226; both records and the cumulative source/test patch were applied together, targeted verification was rerun before the item commit, and the combined gate is Experiment 0231 (independent a3 evidence under `artifacts/night/a3/`). No push, release, tag, version change, deployment change, configuration change, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`, 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Final Native AOT candidate: 19,963,392 B, SHA-256
  `708EC01F3AD46470AABB0BB560A51FB6262250299DE643CF744306A8568853D4`, reporting
  `Version 0.5.0`. Inputs, fixed-Go baselines, candidate outputs, logs, and comparisons are
  separated in the original sibling under `artifacts/night/set/`; independent a3 evidence is under `artifacts/night/a3/`.

## Product change

- `Checker.WidenMutableArrayElementType` and `WidenUniqueSymbolUnion` follow pinned
  `internal/checker/checker.go` `checkExpressionForMutableLocation` /
  `getWidenedLiteralLikeTypeForContextualType`: uncontextualized or non-literal-slot array and
  tuple literal elements widen `unique symbol` values to `symbol`. Contextual unique-symbol
  slots (`(typeof first | typeof second)[]`, mutable/readonly arrays, tuples, and explicit
  `new Set<typeof first | typeof second>([first, second])`) keep the unique-symbol identity.
  The helper is limited to array/tuple literal elements; JSX and expando mutable locations
  are unchanged.
- `TypeRelations.StringApparentPropertyResolver` is installed by `Checker` alongside the
  existing function-like and array-like relation resolvers. `Checker.TryGetStringWrapperPropertyType`
  resolves real properties from the active local/library `String` and `Object` interfaces, and
  `IsObjectAssignableTo` consults that hook for the synthetic primitive `string` apparent type.
  This relates `string` to `Iterable<string>` (including `new Set('abc')` and
  `new Set<string>('abc')` and the Hono `new Set('.\\+*[^]$()')` call) without hardcoding an
  iterator member in `TypeRelations`. When no wrapper interface supplies the property, the
  prior failure/fallback behavior is retained.
- `CollectionConstructorInferenceRegressionTests` adds four permanent tests covering
  uncontextualized unique-symbol array widening (with negative narrowed-assignment controls),
  contextual unique-symbol preservation, `Set` constructor widening/string iterables, and
  invalid `Set`/narrowed-array negative controls. No existing test, bundled lib, or version
  number was changed.

## Independent probes and targeted tests

- Own probes: `inputs/probes/c5-set-probe.ts`, `c5-unique-widening.ts`,
  `c5-negative-controls.ts`, `c5-unique-symbol-array-edges.ts`, and
  `context-literal-arrays.ts`. Fixed-Go baselines are under `baseline/go/probes/`, final-AOT
  outputs under `outputs/aot-g1/probes/`, and comparison at `comparisons/probes-vs-go.json`
  (SHA-256 `AF79AFCDFFCB60B744EA7DE76F67BAA5D55FF9B24E21B3B9E1B29FC28F5399C5`).
  `c5-set-probe.ts` and `context-literal-arrays.ts` exit 0/0 with LF-exact stdout.
  `c5-unique-widening.ts` is 1/1 diagnostic-key match, `c5-negative-controls.ts` 5/5, and
  `c5-unique-symbol-array-edges.ts` 2/2. Remaining stdout wording gaps vs Go are the known
  unique-symbol display (`typeof first | typeof second` vs `unique symbol`) and non-iterable
  overload display (`readonly unknown[]` vs `readonly any[]`), with identical locations/codes.
- Frozen 0225 probes, read from the sibling worktree without mutation: `collection-constructors.ts`
  drops from 3 candidate diagnostics to the single residual C2 default-parameter TS2322 at line 12
  (Go exit 0); `unique-symbol-array.ts` is 1/1 diagnostic-key match at line 5
  (`comparisons/p06vue-probes-vs-go.json`, SHA-256
  `8DDB825C560B3FD1ADF9577C1FEB1AD6A63C66C7B3217AA740DD649D1D6CC289`).
- Retained boundary probes: `c5-string-iterable.ts` confirms `string -> Iterable<string>` and
  `new Set<string>(s)` are fixed while computed `s[Symbol.iterator]()` still reports the
  pre-existing TS2349/fallback; `c5-symbol-iterator-display.ts` records the pre-existing
  computed well-known-symbol element-access boundary; `c5-expando-boundary.ts` and
  `c5-edge-controls.ts` retain the pre-existing expando unique-symbol widening difference.
- Targeted offline single-node tests (`-m:1 -nr:false`, shared compilation disabled): new
  regression class **4/4**, related targeted class set **24/24** (new class plus
  `ConstArrayTupleAssertionRegressionTests`, `Aud0087ResidualIsolationRegressionTests`, and
  `BundledLibraryPlanOrderRegressionTests`). No full xUnit suite was run.

## Frozen correctness gates

- TypeNeg: **49/60** strict Go diagnostic-key matches, 0 skipped; all **60/60** candidate
  diagnostics and LF-normalized candidate stdout are identical to day11
  (`comparisons/type-neg-vs-day11.json`, SHA-256
  `BF6D1B822415C7B417D0976E5A2360D3A3B73B4C74791847407359B25BE84B34`).
- blind105: **74 pass / 15 fail / 16 skip**; all **105** per-case projections identical to
  day11; raw stdout exact **81/89** executed non-skip cases (8 mismatches, 16 double-missing
  skips excluded, 0 one-sided missing) (`comparisons/blind105-vs-day11.json`, SHA-256
  `60FCF0EB83CA3F7A6A88C1B99CC51F10BEB2AF8F2DF1646A5EF53FB819647467`).
- official949: **754 pass / 65 fail / 130 skip**; all **949/949** candidate projections
  identical to day11; raw stdout exact **819/819** executed non-skip cases (0 mismatches,
  130 skipped excluded, 0 one-sided missing) (`comparisons/official949-vs-day11.json`, SHA-256
  `00164A71E4BB3E1CABC592D746A9AB0564C78E809AA7839740539315484C47B5`).
- R6 default check and emit: check **Vue 31, Hono 38, routing-controllers 0, ts-essentials 0**;
  emit has the same 31/38/0/0 counts and per-project LF-exact stdout
  (`runs/g1/r6-check-default/`, `runs/g1/r6-emit-default/`). Strict block diff against day11
  (`comparisons/r6-diagnostics-diff.json`, SHA-256
  `7A20F663A1A16C4CFF93EE377966CEF28D993C539B1D4A8262F8B2C9F2495B0E`) removes exactly two Vue
  and one Hono diagnostic and adds **0**:
  - `packages/compiler-core/src/transforms/cacheStatic.ts(410,31)` TS2345 (V05)
  - `packages/compiler-core/src/utils.ts(381,49)` TS2345 (V11)
  - `src/router/reg-exp-router/node.ts(15,33)` TS2769 (H26)
  Check/emit disk verification and emitted-artifact equivalence pass; the strict equality flag
  against day11 is false only because of these three intended removals
  (`comparisons/r6-vs-day11.json`, SHA-256
  `B4D8D16D952E08B4F63722D308CA06906E4671A3FE7DB4A998FB88022950F164`).
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS + **461** maps),
  0 missing, 0 extra, 0 changed from day11, 0 regressions
  (`comparisons/r6-artifacts-direct-go.json`, SHA-256
  `4E49F46C1CBF0143C6F4F78F98F9744C8BF1DA0BA490AA52CC9BC5BB2FDB2445`).
- The frozen blind105/official949 runs used the byte-verified frozen runner (SHA-256
  `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`) directly with the same
  manifests, lock, oracle, candidate, and 15 s per-case timeout, bypassing only
  `eng/conformance.ps1`'s clean-worktree precondition and using the frozen runner read-only
  from the main tree (the local rebuild produced a different apphost hash `D2D719BE...`).

## Rejected or superseded stages and remaining boundaries

- Rejected broad scope extension: an intermediate local CLI build widened unique symbols in
  the shared `WidenMutableLiteralType` helper, which also changes expando/JSX/mapped-type
  mutable locations. Even where that matched Go on the expando boundary probe, it was rejected
  for C5 because the task requires a local semantic change; the final candidate narrows
  widening to `WidenMutableArrayElementType` for array/tuple literal elements only.
- Retained harness error: the first TypeNeg invocation passed a summary JSON where the runner
  expects a reference executable and exited 1 before running cases; its partial directory
  `runs/g1/type-neg/` is retained unchanged and the final run is `runs/g1/type-neg-g1/`.
- Residual R6 diagnostics are Vue **31** and Hono **38** (routing-controllers and
  ts-essentials 0). The C2 default-parameter `new Set()` contextual initializer in the frozen
  `collection-constructors.ts` probe, computed well-known-symbol element access fallbacks
  (`s[Symbol.iterator]`, object `it[Symbol.iterator]`), and the pre-existing expando
  unique-symbol widening boundary are explicitly retained outside C5. No residual was
  suppressed, waived, or hard-coded. No performance claim is made.
