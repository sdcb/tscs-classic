# Experiment 0083: logical-AND StringMapping and union-subsumption regression fix

Date: 2026-12-30 (Asia/Shanghai)

- Source candidate worktree / branch: `n31-vueA` on `night/n31-vueA`, continuing the
  uncommitted first-patch work recorded here as Experiment 0082 (source vueA 0079) on
  base `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Renumbering provenance: originally numbered 0080 in the source worktree, renumbered
  to 0083 here; the final candidate and tests were migrated in local commit `32a85fc`,
  with night2 gate evidence recorded in Experiment 0084.
- Fixed Go commit: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Old vueA evidence remains untouched; this round's read-only source-worktree inputs,
  baselines, outputs and logs are under `n31-vueA/artifacts/night/vueB/`. Night2 copies
  the immutable probe/diagnostic/artifact audit JSONs and probe sources under its own
  separated `artifacts/night/night2/{baseline,inputs}/vueB` paths.

## Confirmed regressions

1. The reviewer's HOLD counterexample (`strictNullChecks: false`) was reproduced with
   fixed Go, the actual `9e032c3` build and the first patch AOT (`3073C777…4E99E7`):

   ```ts
   function f<T extends string>(s: string, p: Uppercase<T>) {
     const result = s && p;
     const bad: number = result;
   }
   ```

   Go and `9e032c3` both report one TS2322 (`"" | Uppercase<T>` not assignable to
   `number`); the first patch reports 0. Go `getBaseTypeOfLiteralType` maps
   `TypeFlagsStringMapping` to `string`; the candidate's deferred `Uppercase<T>` marker was
   not covered, so definite-falsy extraction returned `never` and dropped `""`.

2. Full branch probing found a second regression from the first patch: in non-strict mode
   `s && n` produced `number | 0` instead of Go's subtype-reduced `number` (similarly
   `bigint | 0n`). The conditional-type probe below passed Go and `9e032c3` but failed the
   first patch:

   ```ts
   type ExtendsZero<T> = T extends 0 ? "zero" : "other";
   function f(s: string, n: number) {
     const rn = s && n;
     const onlyOther: "other" = null as any as ExtendsZero<typeof rn>;
   }
   ```

The fix exposes the deferred string-mapping marker, adds Go's `StringMapping` and
`getBaseTypeOfEnumLikeType` base mappings, and combines logical-AND falsy literals with
the right operand using Go `getUnionType` subtype reduction for a primitive base.
Literal pairs that are not subsumed remain distinct (for example `s && x` with `x: "x"`
is `"" | "x"`, matching Go declaration output).

## Verification

- Two new positive/negative Facts extend `LogicalFalsyExtractionRegressionTests` (four
  Facts in the class, covering deferred mappings, optional unions, a 260-operator chain,
  primitive subsumption, conditional instantiation and enum-member base type).
- Original targeted cohort plus both new Facts: **106/106**, TRX SHA-256
  `3B7090905D2E9F99A30224B9B2320CA5CE4CA337E30959C4EBA44862C46754D2`.
- Native AOT `outputs/publish/win-x64-aot/tscs.exe`: SHA-256
  `5E0B0CED7FE75B2594A185DC68F615CE961B982452CA8998EDE4FB311234C94A`,
  17,904,128 bytes, `Version 0.4.0`.
- r6 four-project check/emit exact-position audit against the `9e032c3` baseline:
  Vue **48→45** (3 removed), Hono **60→59** (1 removed), routing-controllers **0→0**,
  ts-essentials **0→0**, with 0 added / 0 changed in all eight project/variant rows.
- Direct-Go emit audit: **922/922** byte-identical (461 JavaScript + 461 source maps),
  0 missing / 0 extra / 0 changed.
- Host smokes: LSP smoke and full Watch smoke both exit 0 with pass markers.
- Probe matrix (`outputs/probes/probe-audit.json`) compares Go, `9e032c3`, first patch and
  final candidate. Final has no extra diagnostics relative to Go; the remaining missing
  stale-deferred-relation cases (`13:9`, `20:9/24:9/28:9`, long-chain `6:9`) are also
  absent from `9e032c3` and remain recorded as old boundaries. No old evidence was edited,
  no full xUnit run was performed, and no performance claim is made.

## Night2 integration addendum

- Source candidate migrated as `32a85fc`; tooling evidence-root adaptation `00c56a3`;
  Experiments 0082/0083 and index `6ec3c41`. The immutable StringMapping/non-strict probe
  inputs and old/new candidate probe/baseline/outputs copies are preserved under
  `artifacts/night/night2/inputs/vueB-probes/` and `baseline/vueB/`.
- The first combined full xUnit at `6ec3c41` exposed one non-strict control-flow regression
  not covered by the source candidate's 106-test cohort: **4,331/4,332**, failing
  `ClassTransformerResidualWaveTests.TypeofIntrinsicFunctionNarrowsUnionBranches` with
  `(18, 16, 2339, "Property 'apply' does not exist on type 'never'.")`; retained TRX
  SHA-256 `CCD708B2D4453106D211D3F7F73E648EB7486C96419D21285ECA675A2326EE0C`.
  The fixed Go binary reports zero diagnostics for the same probe; the pre-fix candidate
  behavior was recorded under `artifacts/night/night2/runs/failure-probe/`.
- Root cause: vueB correctly changed `falsyLeft` to a result-type contribution computed
  from the base type of the right operand in non-strict mode, but `CheckLogicalAndWithLeft`
  also used `falsyLeft == never` to discard the falsy control-flow branch. A non-strict
  logical chain such as `typeof targetType !== "function" && targetType` can have a
  right-derived result contribution of `never` while its left operand still has a reachable
  false/short-circuit branch; dropping `falsyState` narrowed `targetType` to `never` at the
  later `typeof targetType === "function"` check.
- Integration fix `98c90a1`: keep the separate Go result-type reduction, but always merge
  `[falsyState, afterRight]` for logical-AND control flow; `MergeStates` removes only truly
  unreachable states. The existing test was not changed or weakened. Revalidation: failed
  case **1/1** TRX `A00247AA0CAC268DCD5FCACE31409AC1DD1CE8911E8B841DB2A4B93ABD1D8FE2`,
  targeted cohort **106/106** TRX
  `1BDD4A4EE4ED8A66BC93B30001E42A6B1BC6DF0697838443B32F1613B969051D`,
  minimal non-strict probe exits 0 with zero diagnostics like Go, and the combined full
  gate records **4,332/4,332**. The full integration result and retained path-length
  failure round are in Experiment 0084.
