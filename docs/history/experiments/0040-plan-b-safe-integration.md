# Experiment 0040: Plan B safe integration (conditional source constraint excluded)

Date: 2026-12-29 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting base: `2c8e35608e0101684ebe0145901fb6b6ecd0f7da` (Experiment
  0034 HOLD documentation; product source equals Experiment 0032's
  `aca9547bbae6f1d5d86c240d28a105b03405ddeb`).
- Local safe1 HEAD: `295b722647b38b1fa5248ed32da8bd3ed0fa0d78`
  (`fix: integrate class heritage indexer assignability`). No push, release,
  remote access, main-tree or sibling-worktree write occurred.
- Status: **ACCEPTED on the Plan B safe branch**. The single full serial xUnit
  gate, frozen 105, curated 209, official 949 replay, and r6 checks are all
  recorded below. The safe1 evidence remains read-only under
  `artifacts/plan-b/safe1/` and `artifacts/plan-b/lowRisk/official949/`.

## Integration history from `2c8e356`

The original `integration/plan-b-20261229` branch had accumulated Experiments
0035–0039. Plan B safe replayed the accepted non-conditional parts onto
`2c8e356`, completely excluded the conditional source-constraint change, and
then added the gate5 setter-spread fix and the class-heritage fix.

| Original source | Safe-branch commit | Handling | Scope |
| --- | --- | --- | --- |
| `1497ee66dc5a52e6d2c26c47da826b3166e45479` | **Excluded** | Independent stress test found 13 new false positives against `0fb1fd4` | Full exclusion of the 4 source files (`DeferredTypes.cs`, `Symbols.cs`, `TsType.cs`, `TypeResolver.cs` changes) and `ConditionalSourceConstraintRegressionTests.cs` (18 Facts / 453 lines) |
| `04b2928d442ccaeda057660d3ee1cc8b5e189a4d` | `43a75425e7a5f906acfe36ce1088b44994c5ab9b` | Cherry-pick / port | Experiment 0036: `Checker.Flow.cs` mixed-inheritance `instanceof` narrowing + both new test suites (10 + 12 Facts) |
| `c19e3e144d75b1319a61348f80b08720e4bf304f` | `ff8de77581ce274c3222700038567e28864c04a5` | Cherry-pick / port | Experiment 0037: 10 source files + `OptionalPropertyReadAndPresenceRegressionTests.cs` + `TestCompiler.cs`; the sole conflict in `DeferredTypes.SubstituteMappedParameter` kept `c19e3e1`'s multiline signature and `includeOptionalUndefined`, with `private` visibility restored after full exclusion of `1497ee6` |
| `5562749d0b13274196b9125fd807cd62b67c3e30` | `7c54c87c596d9c24d0b17cc1c44a5f0da0dde47d` | Cherry-pick / port | Experiment 0038: Hono J1 contextual inference and metadata boundary in `Checker.Helpers.cs`, `Checker.cs`, `TsType.cs`, `TypeResolver.cs` + `ContextualReturnAnyProvisionalWideningRegressionTests.cs` (15 Facts); keeps `ResolveTrueTypeForConstraint` / `ResolveFalseTypeForConstraint` |
| `../tscs-wt-gate5-regress-20261229` setter-only slice | `4b00ba4e9f46aad0215269bfcacdc5ea84fc3ed6` | Added after the three retained ports | Only the gate5-regress setter-spread repair: `Checker.Helpers.cs` setter-declaration preservation, both `NormalizeSetonlySpreadProperty` entry points plus helper, and `OptionalPropertyReadAndPresenceRegressionTests.SetonlyAccessorSpreadUsesUndefinedReadTypeWhileDirectAccessUsesSetterType`; the sibling's conditional/intersection changes were not taken |
| `../tscs-wt-plan-b-integration-20261229` integrate8 (`0909ff9` code equivalent) | `295b722647b38b1fa5248ed32da8bd3ed0fa0d78` | Added as safe1 HEAD | Class heritage indexer assignability (7 semantic files), `ClassHeritageAssignabilityWaveTests.cs` (13 Facts), and the strengthened `LitClassLiteralOverrideRegressionTests` expectation |

The safe1 build used `build/aot` and `build/solution`; Release solution build
exited 0 with 0 warnings / 0 errors, and the Native AOT publish exited 0. The
published `tscs.exe` is 17,366,528 bytes with SHA-256
`EBA2C4FD653572F76455D7EB6A2B2FF77F7BB4065F996862C9D0E432C885027F`.

## Status of Experiments 0035–0039

| Experiment | Original status | Safe-branch disposition |
| ---: | --- | --- |
| 0035 | Conditional source constraint relation integrated as `1497ee6` on `integration/plan-b-20261229` | **Excluded from Plan B safe.** In the independent 80-variant stress report (`../tscs-wt-cond-matrix-20261229/artifacts/plan-b/condStress/REPORT.md`), the gateFix candidate still had **13 new false positives and 0 new missed diagnostics** relative to `0fb1fd4`: 6 conditional-boolean truthiness variants and 7 `Infer` true-branch implied-constraint variants. The earlier low-risk attribution also tied the gate5 r6 regressions (Vue 124 with 3 message changes, ts-essentials 1 TS2322) and curated `check/control-flow-generic-types` to `1497ee6`. The 18 Fact conditional suite is absent from safe1. |
| 0036 | `04b2928` accepted on the original integration branch | **Retained** as `43a7542`. |
| 0037 | `c19e3e1` accepted on the original integration branch | **Retained** as `ff8de77`, without `1497ee6`'s `internal` change to `SubstituteMappedParameter`. |
| 0038 | `5562749` accepted on the original integration branch | **Retained** as `7c54c87`. |
| 0039 | Initially **BLOCKED / HOLD** in integrate7, then **ACCEPTED** in integrate8 on `integration/plan-b-20261229` | **Retained** as `295b722` with the integrate8 test-strengthening proof. |

### Experiment 0039 strengthening basis

The integrate7 port initially regressed the single full serial xUnit gate:
3,906 of 3,907 passed, with only
`LitClassLiteralOverrideRegressionTests.ReportsIncompatibleOverrideAndMutableFieldRelations`
failing (`3906/3907`, TRX preserved in the original integration worktree). The
existing test expected only the two assignments `[(12, 2322), (13, 2322)]`.

Integrate8 re-ran the exact test source with pinned Go
`../tscs/artifacts/tools/tsgo.exe` (Version `7.1.0-dev`, SHA-256
`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`), the
archived integrate6 baseline, and the candidate. Pinned Go and the candidate
both exited 2 with identical newline-normalized output: two new `TS2416`
diagnostics at `(7,21)` and `(10,12)`, plus the two prior `TS2322` diagnostics
at `(12,7)` and `(13,7)`; integrate6 emitted only the two `TS2322` lines. A
compatible-override legal control produced exit 0 / zero diagnostics for Go,
integrate6, and the candidate.

The existing test input and `(Line, Code)` projection were unchanged; only the
single expectation was strengthened from two entries to
`[(7, 2416), (10, 2416), (12, 2322), (13, 2322)]` with an inline provenance
comment citing the fixed Go commit/version/hash and the pre-integration gap.
No assertion was deleted, filtered, or relaxed. The repaired targeted run was
18/18, and the single full serial xUnit gate passed 3,907/3,907 on the original
integration branch. This strengthened test is part of `295b722` here.

## Safe1 verification (independent re-check of preserved evidence)

- **Full serial xUnit:** `test-results/full-1828/full.trx` reports
  `outcome=Completed`, **3,890 total / 3,890 executed / 3,890 passed / 0 failed /
  0 skipped / 0 error / 0 not executed**; SHA-256
  `FCED9574242353C5940AADAE858EB4C81E4DD9FB7149EA9B22A01E78CEB11F7C`.
  Targeted runs also passed: heritage `18/18` and ported regression groups
  `95/95` (TRXs under `test-results/targeted-heritage` and
  `test-results/targeted-ports`).
- **Frozen 105 (`blind-13x6`):** 105 configurations, 89 executed,
  **60 pass / 29 fail / 16 skip** (frozen `0fb1fd4` was 59/30/16);
  `environmentAccessDeniedCount=0`; oracle output changed 0/105. Relative to
  `0fb1fd4`, three candidate outputs changed and zero regressed:
  `privatenamesnodelete-031e5224` fail→pass,
  `parseimportattributeserror-0822cedd` closed its candidate-vs-oracle gap
  (still fail because of the oracle-baseline check), and
  `subtypingwithstringindexer3-02b8d7b9` closed its candidate gap (still fail
  because of the oracle-baseline check). One silent candidate-vs-oracle item
  remains (`genericconditionalconstrainedtounknownnotassignabletoconcreteobject-0d4bdc7b`),
  which is the accepted consequence of excluding `1497ee6`; four
  `silentBothVsBaselineErrors` remain unchanged.
- **Curated 209 (`safe1/c`):** 206 executed,
  **178 pass / 28 fail / 3 skip**, outcome fail, gate **PASS**
  (`candidateRegressionCount=0`, `newSkipCount=0`, `missingExpectedCaseCount=0`,
  `runnerIntegrityFailureCount=0`, 27 oracle-baseline discrepancies retained).
  `comparisons/curated-vs-0fb1fd4.json` shows **0 changed** configurations.
- **r6 default (`r6-check-default`, 90 s, input-identical):**
  `binaryUnchangedDuringRun=true`, `environmentAccessDeniedCount=0`,
  `allProjectsNoAddedDiagnostics=true`, `allProjectsCompleted=true`:
  Vue **123** diagnostics / exit 2 / 82,945.7 ms; Hono **78** / exit 2 /
  6,096.0 ms; routing-controllers **0** / exit 0 (pass); ts-essentials **0** /
  exit 0 (pass). Relative to `0fb1fd4`: Vue 123 unchanged, routing 14→0,
  ts-essentials 0→0, Hono 81→78 (3 removed, 0 added).
- **r6 Vue extension (`r6-check-vue-240s`, 240 s):** Vue **123** diagnostics /
  exit 2 / 89,867.9 ms, no timeout; stdout SHA-256
  `2AF5D3645F9B2E727D49F5E1667D7E97CBAE3EC0FBCAC31F5377E0763F431775` is
  byte-identical to the default run; binary unchanged during run and zero
  environment-access denials.
- **Official 949 replay in this worktree (`artifacts/plan-b/lowRisk/official949/`):**
  10 suites, `infraOk=true`, `inputsUnchanged=true`, recorded HEAD `295b722`,
  candidate SHA-256 `EBA2C4FD…027F`; all suites exited 0 without timeout.
  Totals across curated + heldout-v1..v9: **748 pass / 71 fail / 130 skip**
  (curated 178/28/3; heldout-v1 49/3/12; v2 49/5/27; v3 53/3/20;
  v4 57/6/21; v5 47/8/5; v6 54/3/3; v7 91/8/16; v8 81/5/9; v9 89/2/14).
  `safe1/comparisons/replay-*.json` show 9/10 suites completely unchanged
  relative to the frozen `0fb1fd4` baseline and only one changed configuration
  in heldout-v9: `fixingtypeparametersrepeatedly3-01839c90` fail→pass; oracle
  output changed 0 across all ten suites.

## Reusable verification commands (safe1)

```powershell
# Read-only evidence checks used for this record
$trx = [xml](Get-Content -Raw artifacts/plan-b/safe1/test-results/full-1828/full.trx)
$trx.TestRun.ResultSummary.Counters

# Fresh fixed-105 run (requires clean tree and fresh output path)
pwsh -NoLogo -NoProfile -File artifacts/plan-b/safe1/scripts/run-blind-13x6.ps1 `
  -Candidate artifacts/plan-b/safe1/publish/win-x64-aot-295b722/tscs.exe `
  -OutputDirectory artifacts/plan-b/<fresh-run>/blind-13x6

# Compare result sets (curated/heldout/replay)
pwsh -NoLogo -NoProfile -File artifacts/plan-b/safe1/scripts/compare-results.ps1 `
  -CurrentResults <current-results.json> -BaselineResults <baseline-results.json> `
  -OutputPath artifacts/plan-b/<fresh-run>/comparison.json
```

The safe1 runner logs are in `artifacts/plan-b/safe1/logs/`; curated comparison
inputs are under `artifacts/plan-b/safe1/c/` and the official-949 invoke record
is `artifacts/plan-b/lowRisk/official949/invocations.json`.

## Evidence map and boundaries

- Safe1 evidence: `artifacts/plan-b/safe1/` (`starting-state/`, `build/aot/`,
  `build/solution/`, `publish/win-x64-aot-295b722/`, `blind-13x6/`,
  `r6-check-default/`, `r6-check-vue-240s/`, `c/`, `comparisons/`, `logs/`,
  `scripts/`, `test-results/full-1828/full.trx`, `test-results/targeted-*`).
- Official 949 replay: `artifacts/plan-b/lowRisk/official949/` (ten suites,
  `invocations.json`, `curated/comparison.json`, `curated/gate.json`).
- Excluded-change evidence remains read-only: the low-risk attribution report
  and patches in `../tscs-wt-low-risk-20261229/artifacts/plan-b/lowRisk/`, the
  independent stress report in
  `../tscs-wt-cond-matrix-20261229/artifacts/plan-b/condStress/REPORT.md`, and
  the original integrate5–integrate8 records in
  `../tscs-wt-plan-b-integration-20261229/`.
- Retained boundaries: Hono still has 78 diagnostics vs oracle 0; Vue still has
  123 vs oracle 0; frozen 105 remains 29 fail / 16 skip with the accepted
  conditional-target miss; official 949 remains 71 fail / 130 skip with 27
  curated oracle-baseline discrepancies. No old baseline, oracle, sibling
  worktree, or old evidence was modified; no artifacts were staged or committed;
  no push, release, remote execution, or performance sampling occurred.
- Files authored in this docs-only commit:
  `docs/history/experiments/0040-plan-b-safe-integration.md` and
  `docs/history/index.md`.
