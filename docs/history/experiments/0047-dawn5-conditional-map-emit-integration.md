# Experiment 0047: Plan B dawn5 conditional, source-map, and emit integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `ab55407` (Experiment 0046 documentation).
- Final product HEAD: `c9494b7102054a3273da99dc122b1c41654df831`
  (docs commit follows this record).
- Adjacent reference: `dawn4/final` AOT
  `artifacts/plan-b/dawn4/final/publish/win-x64-aot-final/tscs.exe`,
  SHA-256 `B96CA89A30DEF614654D344A0675BDEB81EBD82FBEEDB39F345394A6B704963F`.
- Status: **ACCEPTED with HOLD for `cond2`**. `arrayMap`, `map1`, `emit1`,
  and the reviewed `this`/Zod regression fix are integrated. `cond2` was
  tested as candidate commit `b684801`, failed the full xUnit gate on one
  existing regression test, was fully preserved as a recoverable patch, and
  was reverted in `c9494b7`. No push, release, network, deployment, version
  change, or performance claim.

## Accepted commits and exact migration

| Commit | Scope |
| --- | --- |
| `e55a613` | `this`/Zod contextual-property regression fix in `Checker.Helpers.cs` plus 10-case `ContextualThisIndexMappedRegressionTests` |
| `d622fe1` | `arrayMap`: `Parser.cs` postfix array-type span fix and 3-case `SourceMapArrayTypeTailMappingTests` from read-only sibling `tscs-wt-arraymap-20261230` |
| `76594cc` | `map1`: `JavaScriptEmitter.cs` enum variable-declaration source-map start and 5-case `SourceMapEnumVariableMappingTests` from `tscs-wt-map1-20261230` |
| `7481019` | `emit1`: `JavaScriptEmitter.cs` original named-export trailing-comma check, updated `ModernEmitterPrecisionTests` assertion, and 2-case `NamedExportTrailingCommaRegressionTests` from `tscs-wt-emit1-20261230` |
| `b684801` → `c9494b7` | `cond2` three-way port from `tscs-wt-dawn-cond-20261230` (6 source files, +2211/−86, and 834-line `ConditionalSourceConstraintRegressionTests`) followed by full-gate failure and exact revert; **HOLD** |

The `cond2` sibling is based on `01c54f7`; integrating it onto `ab55407`
used `01c54f7` as the three-way base. All six merged files were conflict-free,
and the added/removed lines were line-for-line identical to the sibling's
uncommitted diff (`Symbols` 41, `DeferredTypes` 204, `Checker.Flow` 303,
`Checker` 205, `TypeResolver` 610, `TsType` 934 changed lines). Its new test
file was byte-identical to the sibling
(SHA-256 `855D3DF9...7D861`). Targeted tests passed (55/55 across the new
suite plus adjacent Zod and RestoreBaseline tests); the single full serial
xUnit run exposed the regression below.

The three small migrations were verified against pinned Go and are
byte-identical to their sibling tests where applicable:

- `emit1`: fixed Go emitted `export { util, };` for the updated existing
  assertion and both new regression outputs exactly (all named-export
  trailing-comma cases verified, including erased type-only specifiers).
- `map1`: fixed Go source maps for exported enum, preserved const enum,
  unexported enum, ambient enum, and namespace enum matched all five test
  mapping constants exactly.
- `arrayMap`: fixed Go ES2016 and ES2022 source maps matched both expected
  mapping constants exactly; the negative non-array case was preserved.

## `this` / Zod review measurements and regression fix

The two reviewed hypotheses were measured against pinned Go `89d5d5b`,
`6dbf308` (dawn3), and `dawn4/final` before changing code. Evidence is under
`artifacts/plan-b/dawn5/probes/this-review/` and final-candidate reruns are
under `artifacts/plan-b/dawn5/final/probes/this-review/`.

| Probe | Go | `6dbf308` | `dawn4/final` | `dawn5/final` |
| --- | --- | --- | --- | --- |
| `index-zod` (`Index<T>` + `copy(): Index<this>`) | exit 0 | exit 0 | **exit 2 TS2322 (new regression)** | **exit 0** |
| `mapped-zod` (`Mapped<T>` + `copy(): Mapped<this>`) | exit 0 | exit 0 | **exit 2 TS2741 (new regression)** | **exit 0** |
| `index-own-this` | exit 0 | exit 2 TS2322 | exit 0 | exit 0 |
| `mapped-own-this` | exit 0 | exit 2 TS2322 | exit 2 TS2741 | exit 0 |
| `index-zod-bad` / `mapped-zod-bad` | exit 2 TS2322(5,14) | exit 2 TS2322(5,14) | exit 2 TS2322(5,14) | exit 2 TS2322(5,14) |
| `generic-overload` named `Callback<T>` | TS2339(8,10) | TS2683(8,3) | TS2571(8,3) | TS2571(8,3) |

Fix in `e55a613` (`Checker.Helpers.cs`):

- Synthetic mapped properties (`Declaration == null`) no longer default to
  "own this"; own-this mapped declarations are bound through `MappedType`
  handling in `NeedsContextualPropertyThisBinding`, including unresolved
  `SourceMappedType` views.
- An index-signature contextual property (`targetProperty == null`) only
  binds polymorphic `this` when the contextual object's type arguments do
  not carry an enclosing free `this` (`HasContextualTypeArgumentThis`).
- Genuine wrong values are still rejected: both negative probes emit
  TS2322 at `(5,14)`, and interface-owned `this` index/mapped cases keep
  passing.

The named-callable generic overload remains a pre-existing target gap
(Go reports TS2339 on `this.p.missing` with `T = number`; `6dbf308` already
failed differently with TS2683, and `dawn4`/`dawn5` report TS2571). Per the
review scope only measured new regressions were fixed; the overload gap is
recorded, not claimed fixed.

## `cond2` HOLD and retained failed evidence

## Final full round on `c9494b7` (without `cond2`)

All gates ran serially with `-m:1 -nr:false`, `UseSharedCompilation=false`,
build servers disabled, pinned oracle SHA-256
`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`,
Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean, and frozen
runner SHA-256 `A31959A0...8A5F` restored after build. Evidence is under
`artifacts/plan-b/dawn5/final/`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 58,589 ms | `final/build/solution/` |
| Targeted xUnit cohorts | **352/352**: optional-property 28, cache 88, diagnostic-order stack 4, project loader/snapshot 111, semantic context 18, spread/heritage 103 | `final/test-results/targeted-*`, `optional-property-iter1/` |
| Single full serial xUnit | **3,983 / 3,983 passed, 0 failed, 0 skipped**, 212,693.4 ms; TRX SHA-256 `BBDB8B6F87DD6A2DB530D0D714D17D942923E30B5F283A996B81B581FD757126` | `final/test-results/full-serial/` |
| Native AOT | exit 0, 26,395 ms; **17,488,896 B**; SHA-256 `109A223E88BFEC46C31A8BE1CDAAE1DD76E07E42A64E6EFCBEAC88A12A79CB02`; `Version 0.4.0` | `final/build/aot/`, `final/publish/win-x64-aot-final/` |
| Diagnostic/emit matrix | matrix matches `dawn4` **9/9** (Go 8/9, unchanged legacy `file-order` TS2304); emit-check matches `dawn4` **3/3** | `final/probes/{matrix,emit-check}/` |
| Alias counterexamples | **6/6** output-equivalent, inputs unchanged (`allEquivalent=true`) | `final/probes/alias-repro/` |
| this2 matrix (25 cases) | 0 regressions vs `dawn4` or pre-fix candidate; Go-exact **13/25**, code/position **16/25**, unchanged from `dawn4` | `final/probes/this2-matrix/` |
| this/Zod review probes | index/mapped regressions fixed to Go/`6dbf308`; negatives still TS2322; own-this cases pass; `generic-overload` remains TS2571 vs Go TS2339 | `final/probes/this-review/` |
| Frozen 105 | **60 pass / 29 fail / 16 skip**; **105/105 identical to `dawn4/final` and night2** (0 status/candidate/oracle changes); results SHA-256 `C1BEF504DE0DC695973269CF5F0B039F1D638C8CEE8BFDC0EC9E3B663918C99C` | `final/blind-13x6/`, `final/comparisons/blind-vs-*.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites exit 0; `infraOk=true`, inputs unchanged; **all 10 suites identical to `dawn4/final`** (0 changed); curated gate passed | `final/official949/`, `final/comparisons/official949-*-vs-dawn4.json` |
| r6 default check | all four completed without timeout: Vue **123** (30.57 s), Hono **76** (10.12 s), routing-controllers **0** (0.68 s), ts-essentials **0** (0.14 s); anchors clean, binary unchanged, env denied 0 | `final/r6-check-default/` |
| r6 default emit | all four completed without timeout: Vue **123** (27.14 s, 248 files), Hono **76** (6.67 s, 314 files), routing-controllers **0** (214 files), ts-essentials **0** (146 files); anchors clean | `final/r6-emit-default/` |
| r6 full-stdout check+emit | **0 added, 0 changed, 0 removed diagnostics** for both check and emit on all four projects; check stdout bytes identical; inputs identical; anchors clean | `final/comparisons/r6-check-emit-vs-dawn4-v3-full.json` |
| r6 emit artifact delta | Hono 11/314 changed (10 `.js.map` + `jsx/index.js` trailing comma), **11/11 exact Go oracle-out**; Vue 28/248 changed (25 `.js.map` + 3 `.js` trailing commas), **27/28 exact Go**; residual `tokenizer.js.map` is pre-existing and improved (4 new mapping segments all present in Go, missing Go segments 19→15, non-Go excess stays 13, none added) | `final/comparisons/r6-emit-artifact-delta-vs-dawn4.json` |

The strict r6 v2 report (`r6-check-emit-vs-dawn4-v2.json`) is retained as a
diagnostic and reports false only because intentional `map1`/`arrayMap`/
`emit1` artifact changes make `emit_equiv` false for Hono/Vue. The
full-stdout v3 report has `noAddedDiagnostics=true` with zero
new/changed/removed diagnostics; its raw `noNewRegressions` boolean is false
only because `artifactsIdentical=false` for the intentional emit/source-map
changes. The artifact delta audit verifies all 4 changed `.js` files and
34/35 changed maps match Go oracle-out exactly, while the remaining map
moves strictly closer to Go with no new non-Go mapping segments. No new
regression was found.

## `cond2` HOLD and retained failed evidence

The first full serial xUnit run on `b684801` (including `cond2`) preserved
its evidence under `artifacts/plan-b/dawn5/test-results/full-serial/`
(TRX SHA-256 `B63A3E5233F8D3327D5FAFF0B0F47858D2688E31C18EB2A64B742571B02CAC5C`):
4,016 total, **4,015 passed, 1 failed** —
`ExploratoryV9TypeDiagnosticsRegressionTests.LocalTypeAliasCapturesEnclosingFunctionTypeParameter`.

Reduced probe `artifacts/plan-b/dawn5/probes/cond2-integration/local-type-alias/`:
fixed Go exits 0, `dawn4/final` exits 0, and `dawn5` candidate exits 2 with
four TS2322 diagnostics for `Extract<any[], T>`, `any[] extends T ? any[] : never`,
`MyExtract<any[], T>`, and local `CustomType` assigned to `T`. Root cause:
the ported `GetDefaultConstraint` returns `any[]` for the conditional,
whereas Go's `getConditionalFlowTypeOfType` / `getSubstitutionType` keeps the
implied true-branch constraint (`T & any[]`), which is assignable to `T`
(Go error elaboration for an unrelated target displays `T & any[]`).

Recoverable HOLD material (preserved; not deleted):

- `artifacts/plan-b/dawn5/hold/cond2/cond2.patch` (complete 7-file diff
  including the new regression test; SHA-256
  `E5C2E793C55806D9E588E2C36CECA534D8A1E4B1D04DA646A9BB24AC8F554EDE`).
- `artifacts/plan-b/dawn5/hold/cond2/metadata.json`,
  `candidate-commit.txt`, `revert-commit.txt`.
- Candidate commit `b684801` and revert commit `c9494b7` remain in local
  history; current source no longer contains the regressing `cond2` code.
  A retry must add the implied true-branch conditional constraint and pass
  both the focused probe and the existing `ExploratoryV9` test before
  acceptance.

## Boundaries and unresolved items

- `cond2` remains **HOLD**; its patch is preserved for a future candidate.
- `generic-overload` named callable receiver inference remains a known
  target gap (Go TS2339, current TS2571); it was not a regression introduced
  by this round's fix and was left unchanged.
- The reviewed cache/recursion guards (depth 96, unresolved `DeferredType`,
  dynamic properties, provisional members, `cachePositive`) showed no
  counterexample; this round made no cache-algorithm changes.
- Retained this2 boundaries remain as in Experiment 0046 (Go mismatches in
  class heritage/computed-name probes and display/position differences).
- Frozen 105 remains `29 fail / 16 skip`; official 949 remains
  `70 fail / 130 skip`; legacy `file-order` TS2304, spread
  display/declaration-emit gaps, and r6 Vue 123 / Hono 76 diagnostics vs
  the diagnostic-free Go oracle remain documented boundaries.
- The pre-existing Vue `packages/compiler-core/src/tokenizer.js.map`
  residual mapping mismatch remains, improved by `arrayMap`/`map1` but not
  fully eliminated.
- Formal performance testing is independent; elapsed values are diagnostic
  metadata only and support no performance claim.
- No old evidence, sibling source tree, tracked test expectation, version,
  or deployment configuration was modified beyond the recorded test
  assertion update from pinned-Go output; nothing was pushed, released, or
  deployed.

## Evidence map

- Final round root, metadata, SHA256SUMS, scripts, pins:
  `artifacts/plan-b/dawn5/final/`, `artifacts/plan-b/dawn5/scripts/`,
  `artifacts/plan-b/dawn5/starting-state/`.
- Build, targeted, full xUnit, AOT:
  `artifacts/plan-b/dawn5/final/{build,test-results,publish}/`.
- Probes and counterexamples:
  `artifacts/plan-b/dawn5/final/probes/{matrix,emit-check,alias-repro,this2-matrix,this-review}/`;
  early this-review comparison: `artifacts/plan-b/dawn5/probes/this-review/`;
  `cond2` reduced probes: `artifacts/plan-b/dawn5/probes/cond2-integration/`.
- Blind 105, Official 949, r6 raw evidence and comparisons:
  `artifacts/plan-b/dawn5/final/{blind-13x6,official949,r6-check-default,r6-emit-default,comparisons}/`.
- HOLD patch and retained failed full-serial evidence:
  `artifacts/plan-b/dawn5/hold/cond2/`,
  `artifacts/plan-b/dawn5/test-results/full-serial/`.
