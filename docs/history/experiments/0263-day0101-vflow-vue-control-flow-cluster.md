# Experiment 0263: vflow Vue control-flow cluster narrowing fixes

> Integration provenance (2027-01-01): migrated from the `j03-vue` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0263. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `j03-vue` / `vflow`.
- Status: **Accepted uncommitted candidate** on base `8500b3e`. Four general flow
  fixes remove the six Vue R6 control-flow residual diagnostics, add eleven permanent
  positive/negative regression Facts, and preserve the remaining seventeen diagnostics
  byte-for-byte. No commit, push, tag, release, configuration or version change, network,
  subagent, cross-thread message, goal, AOT build, full xUnit run, or performance claim was
  made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Frozen 0.6.0 rc6 AOT evidence is read-only baseline
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`. New isolated
  inputs, baseline captures, candidate stdout, scripts, and audits live under
  `artifacts/jan/vflow/`.

## Confirmed control-flow residual and minimal probes

The six Vue R6 residual diagnostics came from four flow sub-roots:

- `compiler-core/src/transforms/transformElement.ts(818,33) TS2339` and
  `compiler-core/src/utils.ts(601,5) TS2322`: nested/deferred union aliases were not
  distributed while applying descendant flow constraints; the `utils.ts` case also
  compares an imported `unique symbol` constant.
- `compiler-core/src/transforms/cacheStatic.ts(58,7) TS2322`: a type guard on `xs[0]`
  recomputed the indexed path from the untouched root type and lost the earlier
  `xs[0].type === ELEMENT` restriction.
- `compiler-core/src/transforms/vFor.ts(89,13) TS18048` and `(89,21) TS2339`: an aliased
  condition whose RHS is an enum member (`Kind.DIRECTIVE`) was treated as a mutable
  reference during condition-alias stability checking.
- `runtime-core/src/directives.ts(170,9) TS2322`: narrowing an out-of-range numeric index
  on a union of fixed tuple types removed shorter tuple constituents but did not persist
  the narrowed element path.

Minimal probes under `artifacts/jan/vflow/inputs/` reproduce five residuals in
`flow_positive.ts` and the imported-symbol `utils.ts` residual in
`utils_alias_defs.ts` + `utils_alias_use.ts` against the frozen 0.6.0 AOT baseline. Fixed Go
is clean on both; after the fixes the rebuilt CLI is also clean, and both
`flow_negative.ts` and the negative control shapes stay clean. `narrowing_controls.ts`
contains deliberate misuse: fixed Go and candidate both exit 2 with the same seven
code/position diagnostics, including opposite-member TS2339, false-branch TS18048/TS2339,
tuple outside/inside TS2322, and missing-property TS2339 twice, so the fix does not suppress
genuine errors.

## Accepted implementation

- `Checker.Flow.cs` adds `NarrowPathTypeByDescendantConstraints`, which flattens nested
  union members and re-applies earlier condition-derived descendant path constraints.
  `NarrowFlowPath` uses it when computing a property/index path's current type, and
  `Checker.NarrowUnionByDescendantFlowPaths` now delegates to the same implementation.
  This handles the nested-alias property reads and the indexed discriminant/type-guard
  composition.
- The union-root path narrowers now persist partial narrowing for canonical numeric index
  paths over a union whose flattened members are all tuples. This keeps the typed tuple
  element (`Partial<Record<string, boolean>>`) inside guarded branches without widening it
  or leaking the narrowing outside the guard.
- `IsStaticComparisonLiteral` is an instance flow helper and classifies enum/constant
  property or element accesses through `TryEvalComparisonValue`, allowing aliased enum
  discriminant guards to record and replay their stable target.
- `TryEvalComparisonValue` resolves `ImportedValueSymbol` chains through
  `_linkContext.ResolveImportedValue` before checking const unique-symbol initializers.
  This restores the imported `WITH_MEMO` comparison and the `utils.ts` else-branch
  narrowing.
- Eleven permanent Facts were added in
  `tests/TypeScriptCS.Tests/VueControlFlowClusterRegressionTests.cs`: a positive and a
  negative Fact for each of the four sub-roots, plus a missing-property union guard.

## Rejected experiments

- Flattening nested union members only in `NarrowUnionByDescendantFlowPaths` was
  insufficient: `cacheStatic.ts:58` still failed because `NarrowFlowPath` recomputed the
  indexed path from the raw root, and `utils.ts:601` still failed because the imported
  `unique symbol` comparison was not evaluated. The shared helper and imported-symbol
  resolution were retained; the narrower intermediates were rejected.
- A general `allConstituentsHadProperty` partial-union property-path persistence was tried
  and removed. It was not needed for the six residuals and broadened non-tuple union
  behavior beyond the evidence; the accepted change is scoped to canonical tuple-index
  paths. The deliberate missing-property control still reports both Go TS2339 errors.
- The remaining seventeen Vue residuals (generic inference/contextual typing, type
  relations, expando properties, circular defaults, and related clusters) are outside this
  experiment and were intentionally left unchanged.

## Verification and evidence

- Offline restore from the local package cache (no network), followed by single-node
  Release build `-m:1 -nr:false --no-restore`: 0 warnings / 0 errors.
- New regression class: **11/11 passed**. Targeted xUnit filters:
  `Flow|Narrow|Aliased|Discriminant` **481/481 passed**; `Enum|Const` **587/587 passed**.
  These were filtered cohorts; no full xUnit run was performed.
- Revealed Vue R6 check on an isolated copy of the pinned 615-file input (input digest
  unchanged): fixed Go exit 0 with **0** diagnostics; frozen rc6 AOT had **23**; rebuilt
  CLI exits 2 with **17**. Exactly the six control-flow diagnostics above were removed,
  **0** were added, and all remaining seventeen blocks keep their prior position, code,
  message, and continuations. Evidence:
  `artifacts/jan/vflow/evidence/real_vue_r6_audit.json`.
- Stripped-directive Vue replay on an isolated copy (input unchanged): Go **7**, frozen
  rc6 AOT **30**, rebuilt CLI **24**. Again exactly the same six diagnostics were removed,
  **0** added, all **7/7** Go locations/codes were retained (**6/7** exact blocks, with the
  historical `useModel.ts` wording gap unchanged), and the residual **17** match the R6
  remaining set exactly. Evidence:
  `artifacts/jan/vflow/evidence/real_vue_stripped_audit.json`.
- Scripts: `artifacts/jan/vflow/scripts/run_real_vue.py` and
  `artifacts/jan/vflow/scripts/run_stripped_vue.py`; full stdout/stderr/exit captures are
  under `artifacts/jan/vflow/outputs/`.

## Limits

Only the Vue control-flow cluster was changed. Blind105, official949, TypeNeg, Hono 31,
the 1,104 byte-identical artifact projection, and the full xUnit gate were not rerun in
this bounded task; no AOT build or performance claim was made.
