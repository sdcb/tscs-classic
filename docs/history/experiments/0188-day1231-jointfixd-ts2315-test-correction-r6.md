# Experiment 0188: day1231 jointFixD TS2315 test correction, targeted rerun, and R6 audit

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / `jointFixD`.
- Migration note: migrated from read-only sibling `d31-jointD`; renumbered 0182→0188. Only this final jointFixD tree is the anchor migration authority; TS2315 expectation is aligned verbatim to fixed Go while the TS2314 generic negative remains covered.
- Status: **Accepted test-only correction — targeted cohorts pass and R6/direct-Go
  audit completes.** Product compiler source is unchanged from the jointD combination.
  No commit, push, release, tag, version, deployment, network, subagent, goal, cross-thread
  message, cleanup/deletion of prior evidence, or full xUnit run occurred; no performance
  claim is made.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Independent evidence root: `artifacts/night/jointFixD/` with separate `inputs/`,
  `baselines/`, `outputs/`, `test-results/`, `comparisons/`, `scripts/`, and
  `work/` paths. Prior `artifacts/night/jointD/` evidence was read-only and unchanged.

## Authorized test changes

- Kept the original eight-line source in
  `ClassHeritageAssignabilityWaveTests.ChecksResolvedHeritageArgumentsOnceWithoutProjectDiagnosticNormalization`
  unchanged. Replaced the old code-only assertions with an ordered full diagnostic check.
  The fixed Go oracle and combined candidate both produce byte-identical stdout (SHA-256
  `781C791AF77C5C4141BCB27EE04098E20A09A4D5E4B464CB9268086D30B8C5E4`), exit 2:
  1. `2:28 TS2304`: `Cannot find name 'Missing'.`
  2. `5:35 TS2315`: `Type 'Inner' is not generic.`
  3. `7:38 TS2739`: `Type '{}' is missing the following properties from type '{ a: string; b: string; }': a, b`
  Day7 baseline output (SHA-256
  `3AA0D2F3FFD1E15386A3666DFBED65F5FF7798B7FB87FF2345841B6F8DBCAF90`) reported the old
  TS2314 on line 5.
- Added `KeepsTs2314ForGenericHeritageArgumentCountMismatch` with separate input
  `class Generic<T> {} / class MissingArgument extends Generic {}`. Candidate and fixed Go
  both produce exit 2 and byte-identical stdout (SHA-256
  `A05B59C0163D293F67B66E010FA0F67D9EF1CA709341029EDA05A404F263AAE0`):
  `2:31 TS2314: Generic type 'Generic<T>' requires 1 type argument(s).`
- Removed the extra EOF blank line previously inherited by
  `NegativeD1231RegressionTests.cs`; `git diff --check` exits 0.
- All seven product source files remain byte-identical to the jointD candidate snapshot.
  The Release test project rebuilt with 0 warnings / 0 errors.

## Targeted rerun and TypeNeg provenance

- Reran both failed cohorts from Experiment 0181: `targeted-spread-heritage`
  **106/106** and `neg-cohort` **75/75**, exit 0; both named heritage tests passed.
- TypeNeg was rerun in the fresh evidence root: **49/60** Go-exact, **60/60** identical to
  the day7 reference, +0/-0 diagnostics, zero exact regressions. The 11 non-exact cases and
  cases 018/021 remain unchanged.
- The four improvements reported by expComboD are already present in the day7 baseline:
  day5 `g0` was **45/60** with 006/041/042/055 non-exact; expComboD raised them to
  **49/60**; day7 `g0` (commit `5a4f36d`, integrated negBday) was already **49/60**
  with all four exact. Therefore jointFixD, whose product is unchanged from jointD/day7
  semantics, is **60/60** identical to day7 and changes none of them. The fixed four cases
  are `006-index-template-conflict` (TS2322 at 2:7), `041-merged-conflicting-property-cycle`
  (TS2717 at 6:25), `042-merged-heritage-property-conflict` (TS2430 moved to canonical
  3:18), and `055-intersection-index-interface-source` (TS2411 at 3:17).

## R6 check/emit and 922 artifact audit

- Native AOT candidate: 19,947,008 B, SHA-256
  `DEB157801D959E2888D75A5571BA7F3CB4A6078AEBD626DB526F6D580D33B800`, version
  `Version 0.5.0`; publish exited 0 under single-node offline MSBuild.
- R6 check and emit both report Vue **41 -> 33**, Hono **40 -> 39**,
  routing-controllers **0**, ts-essentials **0** versus read-only day7 `g0`.
  Full-stdout comparison shows added **0**, changed **0**, removed Vue **8**
  (6 TS2578 unused directives + 2 TS18046) and Hono **1** (TS2352); routing-controllers and
  ts-essentials unchanged. Emit file counts remain 248/314/214/146 and artifacts are
  baseline-identical. Candidate residual diagnostics versus Go are unchanged in shape
  (Vue 33, Hono 39), so the strict candidate-vs-Go diagnostic comparison is expectedly
  non-exact while the adjacent baseline regression check passes.
- Direct-Go R6 artifact audit: **922/922** byte-identical (461 JS + 461 maps),
  0 missing, 0 extra, 0 changed, 0 regressions; `allArtifactsMatchGo=true`,
  `zeroRegressionsVsBaseline=true`. Audit SHA-256
  `89B5053325288151132430DE3D3D62542C71787C23F5B7383660D454594C087A`.

## Residuals

- Product behavior remains the combined jointD candidate; this experiment only corrected
  the stale expectation and added explicit TS2315/TS2314 regression coverage.
- Historical residuals remain: TypeNeg 49/60, blind105 16 fail / 16 skip (unchanged in
  Experiment 0181; not rerun because product source did not change), R6 Vue 33 / Hono 39,
  and no performance claim.
