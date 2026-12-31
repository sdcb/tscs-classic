# Experiment 0190: day1231 indexGuardD branded-index matrix and candidate fix

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / `indexGuardD`.
- Migration note: migrated from read-only sibling `d31-jointD`; renumbered 0183→0190. Only the accepted `8370EE2E…6D2C3F4` 15-line Checker patch and 87-line regression test are integrated; rejected tuple-negative patch `4DAE8393…` is not taken.
- Status: **Accepted narrow index-guard fix; rejected tuple-branch extension
  retained.** No commit, push, release, tag, version, deployment, network, subagent,
  goal, cross-thread message, cleanup/deletion of prior evidence, or full xUnit run
  occurred; no performance claim is made.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Evidence root: `artifacts/night/indexGuardD/` with separated `inputs/`,
  `baselines/`, `outputs/`, `test-results/`, `comparisons/`, `scripts/`,
  `work/`, and `logs/` paths.
- Backup/freeze: before any candidate edit, the 13 dirty/untracked files were copied
  under `baselines/start-candidate/` with hash manifest and the complete starting
  worktree patch (`E5F4C493…0F8FC5`). The accepted incremental patch is separate
  from that pre-existing big patch: `baselines/indexGuardD-incremental-accepted.patch`
  SHA-256 `8370EE2EDDA0EA2CFD7FA0F90488A023781B177BCEF8A7B52617D3A306D2C3F4`
  (15 product insertions in `Checker.cs` plus a new 87-line regression test file).

## Risk reproduction and matrix

- Original risk input `type Id = number & { readonly __id: unique symbol };`
  with `declare const a: string[]; const s = a[i]` is clean (exit 0, empty stdout,
  SHA-256 `01BA4719…DACA546B`) on day7 baseline, jointD candidate, and fixed Go.
- A 21-case independent matrix covers numeric index signatures, inherited signatures,
  class and interface Array heritage, tuples, readonly arrays, branded strings,
  compatible dual signatures, and negative object/tuple/boolean/union cases under
  `inputs/matrix/`. The accepted candidate matches fixed Go on 16/21 cases:
  all positive branded-number and branded-string cases pass, including inherited
  numeric index signatures and Array heritage; branded `Key`/`Id` on unindexed
  plain and numeric-property objects now report Go-exact TS7053.
- Accepted minimal fix changes only `Checker.cs`: branded primitive intersections are
  recognized by `IsSupportedImplicitAnyObjectIndexType` through the pinned Go
  `isTypeAssignableToKind` semantics, while `IsNumericIndexType` treats number-like
  intersections as numeric. The second change prevents the first from creating a false
  TS7053 on class/interface Array heritage.
- New permanent `IndexGuardD1231RegressionTests` (2/2) covers the positive matrix and
  the Go-exact object TS7053 negatives. No candidate source other than
  `Checker.cs` changed in the incremental patch.

## Rejected tuple-negative extension

- An intermediate branch added tuple-negative diagnostics and made plain/branded
  string tuple cases match Go TS7015. It also changed R6 Hono from 39 to 40 by adding
  `src/router/reg-exp-router/router.ts(121,15): TS7015` on `map[key]`; fixed Go has
  no diagnostic for that project. The branch was reverted and is preserved as
  `baselines/indexGuardD-incremental.patch` (SHA-256
  `4DAE83932085BAA5A1A2B325D2C65F20CD5CD7599B6F2EF3104F8C308A16873C`).
- Residual matrix cases remain: boolean array TS7015 versus Go TS2538 (pre-existing
  candidate code difference); plain/branded string tuple TS7015 and boolean tuple
  TS2538 missing in both day7 baseline and accepted candidate; and one incompatible
  dual-index-signature declaration missing TS2413 in both baseline and candidate.
  No new false TS7053 remains in the final matrix.

## Targeted, TypeNeg, R6 and 922

- Final targeted cohorts pass: new regression **2/2**; index-guard related cohort
  **64/64**; expect cohort **130/130**; negative/heritage cohort **77/77**;
  incremental targeted cohort **63/63**.
- TypeNeg60: **49/60** Go-exact, **60/60** identical to day7 reference, +0/-0
  diagnostics, zero exact regressions. Summary SHA-256
  `FD4C4C6DA20D0034C4661406C335E04AC6ACF8E7362D098E63BB5C21CE78427D`.
- Final AOT candidate: 19,947,520 B, SHA-256
  `6D304CD0939B1F7FF259FE6D6CC9BC8062B92E672C2B1A7A78C0FF52C877392B`,
  `Version 0.5.0`.
- Final R6 check and emit both report Vue **33**, Hono **39**, routing-controllers
  **0**, ts-essentials **0**; versus day7, added/changed **0**, removed Vue **8**
  (6 TS2578 + 2 TS18046) and Hono **1** TS2352; emit file counts remain
  248/314/214/146 and artifacts are baseline-identical.
- Direct-Go R6 artifact audit: **922/922** byte-identical (461 JS + 461 maps),
  missing/extra/changed/regressions all **0**. Audit SHA-256
  `0137AE221553222BD9811FC42B62141FE927E87E73FFB44E7BF261BF86069D8C`.

## Residuals

- The accepted fix is intentionally narrow and preserves all existing candidate
  behavior outside branded-intersection indexing. Existing residuals remain: TypeNeg
  49/60, R6 Vue 33 / Hono 39, and the pre-existing matrix differences listed above.
  No full xUnit run or performance claim is made.
