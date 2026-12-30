# Experiment 0084: night2 vueB combined integration gate

Date: 2026-12-31 (Asia/Shanghai)

- Starting/adjacent baseline: night1 final `0f25abbd80264354dd7b0dd0dbec180127da0bf4`
  and its read-only combined round
  `artifacts/night/night1/runs/round-night1-combined` (gate HEAD `7279de5`, AOT
  `E61A5D0F2F1F0FCE726C6A15A82B61947C8F9A653E93939D1576B84A37948F14`, 17,904,128 B).
- Fixed pins: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, clean; main-tree oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Commits: `32a85fc` vueB Core + 4-Fact regression tests; `00c56a3` night2 WarmLab
  evidence-root allowlist; `6ec3c41` Experiments 0082–0083/index; `98c90a1` non-strict
  logical-AND flow fix; this Experiment 0084 and index update are the final docs closeout.
- Evidence layout: `artifacts/night/night2/` contains isolated 222-file `inputs/`
  (212 fixtures/legacy tools + 10 vueB probe sources), `baseline/` pins plus immutable
  vueB probe/diagnostic/artifact copies, `scripts/`, `warmLab/`, `warmLab-after-fix/`,
  and separate `runs/` attempts. No push, release, version, deployment, network, cleanup,
  old-evidence edit, or whole archived-tree restore was performed.

## Candidate and complete old/new boundary record

Experiments 0082/0083 preserve the vueA first-patch candidate (`3073C777…4E99E7`) and the
final vueB candidate (`5E0B0CED…34C94A`) histories. The probe matrix under
`artifacts/night/night2/baseline/vueB/probe-audit.json` and its copied inputs/outputs
retain all four comparisons (pinned Go, `9e032c3`, first patch, final):

- HOLD StringMapping counterexample: Go `1`, `9e032c3` `1`, first patch `0` (dropped the
  expected `3:9:2322`), final `1`; positive control `0` for all. The final candidate maps
  deferred `StringMapping` and enum-like bases as Go does.
- Non-strict subsumption/optional/literal boundaries: final matches Go on
  `nonstrict-unions-optionals` (10/10), `literal-right` (1/1) and
  `union-subsumption` (0/0, no extras); removes the first-patch false diagnostic in
  `union-subsumption`. Old boundaries shared by `9e032c3` and final remain explicitly
  recorded: `nonstrict-mappings` missing `13:9:2322`, `nonstrict-enum-falsy-left`
  missing `20/24/28:9:2322`, and `nonstrict-long-chain` missing `6:9:2322`; strict
  optional-unassigned is 6/6 identical. No old boundary is hidden as a pass.

## Targeted and functional checks

- Offline single-node Release builds: 0 warnings / 0 errors.
- vueB targeted cohort (`LogicalFalsyExtractionRegressionTests`,
  `ConditionalSourceConstraintRegressionTests`, `AuditWave4RegressionTests`,
  `AuditWave5RegressionTests`): **106/106** before and after the integration flow fix.
- Rebuilt LSP/WarmLab functional checks (default `two-module` plain and
  `--incremental-local`, `connected`, `components`, self-test, short-timeout cleanup):
  **6/6 PASS** before and after the flow fix; after-fix aggregate SHA-256
  `6EBACCEA59300297536356932F4089DF24666061FCBCA90AC8C1B6BEC2B80B9C`.

## Retained failures and fixes

1. **Non-strict control-flow regression fixed (`98c90a1`).** Complete first full xUnit at
   `6ec3c41` (`runs/round-night2-combined`) was **4,331/4,332** (TRX
   `CCD708B2D4453106D211D3F7F73E648EB7486C96419D21285ECA675A2326EE0C`) and failed
   only `ClassTransformerResidualWaveTests.TypeofIntrinsicFunctionNarrowsUnionBranches`
   at `(18,16,2339)` on `targetType.apply` (`never`). Minimal non-strict probe gives Go
   zero diagnostics and pre-fix candidate one TS2339. Root cause and fix are detailed in
   Experiment 0083: result-type `falsyLeft` had replaced flow-branch reachability, so
   `CheckLogicalAndWithLeft` discarded a reachable falsy branch. `98c90a1` preserves both
   result-type reduction and `[falsyState, afterRight]` flow merge; no test was weakened.
   Fix validation: failed test **1/1** TRX
   `A00247AA0CAC268DCD5FCACE31409AC1DD1CE8911E8B841DB2A4B93ABD1D8FE2`, cohort
   **106/106** TRX
   `1BDD4A4EE4ED8A66BC93B30001E42A6B1BC6DF0697838443B32F1613B969051D`, probe exits 0.
2. **Windows path-length start failure retained (`runs/round-night2-combined-r2`).**
   At `98c90a1`, full xUnit **4,332/4,332** and AOT `AEABA006…3485AE` passed, but the
   longer round name pushed held-out official949 case working directories over the
   Windows path limit. Candidate launches failed with `Win32Exception ... 目录名称无效`
   (`candidateExitCode=null`), not compiler diagnostics; the round is preserved as an
   infrastructure failure record. The documented short round name `runs/round2` avoids
   the limit and is the authoritative combined gate below.

## Authoritative combined gate — `runs/round2`

The short-path combined round at `98c90a1` exited **0**:

- Serial full xUnit: **4,332 / 4,332** (night1 4,328 + 4 vueB Facts), failed 0, error 0,
  timeout 0; TRX SHA-256
  `03E9BE20EDC1087AC651EFDFEEEFE70291747ADC994121F2DD7D18F86F585D43`.
- IncrementalTargeted: **56 / 56**, TRX SHA-256
  `8CC107FE05904BF6BE98BABDB44C3D600A7A20CB50360ABDCAA18E599CB0A2E5`.
- Native AOT: `runs/round2/publish/win-x64-aot-round2/tscs.exe`, **Version 0.4.0**,
  17,908,736 B, SHA-256
  `5CBC2937BA67D97B5E7EE33753205029CD38A345E2BDFC8314331EF108734A5A`.
- Probes: matrix **9/9 match night1 reference** (8/9 also match Go; inherited
  `file-order` TS2304), emit **3/3 reference**, alias **6/6 equivalent**.
- typeNeg: 60 cases, **45/60 Go-exact**, **60/60 night1-exact**, 0 added/removed/regressions.
- Blind105: **105/105** identical, 61 pass / 28 fail / 16 skip, stdout exact Go 84.
- Official949: **949/949** candidate full projections identical to night1, 749 pass /
  70 fail / 130 skip, **944 stdout exact Go**; the earlier path-length failures disappear
  under short paths.
- R6 check and emit, removal-only adjacent audit against night1: Vue **48→45** (3 removed),
  Hono **60→59** (1 removed), routing-controllers **0→0**, ts-essentials **0→0**;
  **0 added / 0 changed** in all eight rows. Removed positions are identical for check
  and emit: Vue `packages/shared/src/codeframe.ts` TS2365 at `28:7`, `45:41`, `57:20`;
  Hono `src/middleware/cache/index.ts` TS2322 at `77:3`. Fixed-Go oracle diagnostics are
  zero in all R6 projects/variants, so these are verified candidate-only false-positive
  removals (reported by `r6VerifiedFalsePositiveRemovals=true`).
- R6 direct-Go artifacts: **922/922 byte-identical** (461 JS + 461 maps), 0 missing /
  extra / changed / regressed. Strict v2 diagnostic exits 1 for the four improvements
  (diagnostic-only); authoritative full-stdout v3 has `noNewRegressions=true`.
- HostSmokes: LSP and Watch both passed. Round audit summary gates all true.
- Adjacent-round audit: **25/25** checks passed, 222 input hashes verified with 0
  mismatches, residual counts exactly Vue 45 / Hono 59 / routing 0 / ts-essentials 0.

## Evidence paths

- `artifacts/night/night2/runs/round2/audits/round-audit-summary.json` (SHA-256
  `BDD5CEDEC9F2389343505865F273826B2FD366E47BCD643B693395C9B833D601`)
- `artifacts/night/night2/runs/round2/audits/adjacent-round-audit.json` (SHA-256
  `46724D82833540809F7AA8C4F8BDFDAA1E64A4FA73E8DD0606C9DDEF81ADA20C`)
- `artifacts/night/night2/runs/round2/audits/r6-artifacts-direct-go-v2.json` (SHA-256
  `5E251646EA2939E68DD3296167AF82A75CC37805C0F0027BF36EB8C554B2DB35`)
- `artifacts/night/night2/runs/round2/comparisons/r6-check-emit-vs-night1-v3-full.json`
  (SHA-256 `4550C6BA5837106731A0E8A302460A47AE0586D709DDEC1EC3BCB5CDDEF3DC05`)
- `artifacts/night/night2/baseline/vueB/` and `inputs/vueB-probes/` for the complete
  StringMapping/non-strict old/new boundary matrix.

## Remaining boundaries

R6 residual diagnostics are Vue **45**, Hono **59**, routing-controllers **0**,
ts-essentials **0**; inherited 105/949 residuals and the shared old non-strict probe
boundaries above remain. Windows deep-path harness runs require a short round directory
name. No performance claim is made; `git diff --check 0f25abb..HEAD` remains the closeout
check.
