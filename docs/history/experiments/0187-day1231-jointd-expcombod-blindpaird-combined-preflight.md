# Experiment 0187: day1231 jointD expComboD + blindPairD combined preflight

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / `jointD`.
- Migration note: migrated from read-only sibling `d31-jointD`; renumbered 0181→0187. This preflight record preserves the intermediate TS2314→TS2315 test conflict and failure evidence; final tree correction is recorded in 0188.
- Status: **Held — combination is conflict-free and builds, but one existing targeted
  assertion regresses from TS2314 to TS2315, so the targeted gate is not fully green and
  R6/922 was intentionally not run.** Candidate logic and existing test assertions were not
  edited. No commit, push, release, tag, version, deployment, network, subagent, goal,
  cross-thread message, cleanup/deletion of prior evidence, or full xUnit run occurred; no
  performance claim is made.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Evidence root: `artifacts/night/jointD/` with separate `inputs/`, `baselines/`,
  `outputs/`, `test-results/`, `comparisons/`, `scripts/`, `work/`, and
  `logs/` paths. Candidate snapshots are frozen under
  `baselines/candidate-files/` plus `baselines/combined-tracked.patch`.

## Conflict and overlay check

- Starting point: clean day7 HEAD `3996e7e95a05c670de0c2284afd7b3a21ebe258f`. Day7 made no
  `src/TypeScriptCS.Core/Semantic` changes after day6, so the expComboD semantic delta and
  the day7 incremental delta are disjoint.
- Overlaid expComboD final working-tree state (7 source files and 2 regression test files)
  after its recorded fixes for TypeNeg 018/021. Four unchanged source files
  (`Checker.ClassDiagnostics.cs`, `Checker.Classes.cs`, `Checker.Robustness.cs`,
  `TsType.cs`) and both test files are byte-identical to the expComboD source snapshot.
  The pre-existing `NegativeD1231RegressionTests.cs` differs only by expComboD's trailing
  blank line at EOF; `git diff --check` reports only that blank line.
- Overlaid blindPairD's 3 source-file delta and 2 test files. Its source patch applies
  cleanly to the expComboD final state; a reverse `git apply --check` against the combined
  tree also passes, and both test files are byte-identical to blindPairD. No new merge
  conflict was found.

## Build and targeted validation

- Single-node offline Release build (`-m:1 -nr:false`, shared compilation/build servers
  disabled) exited 0 with 0 warnings / 0 errors. Candidate
  `TypeScriptCS.Core.dll` SHA-256
  `E14D5BCEBC13F7799DC53322C520D80A7CF60CCC37B9117416413871BCBB971E`;
  CLI `tscs.dll` SHA-256
  `307CF5AC8CAD56034E9CF5BC893CDEC8AC7B20042B41D1E5C3CD172738BED791`;
  apphost `tscs.exe` SHA-256
  `8340AB5C96466FF870F1F37BB66D9287239A12545E8AD7EF0FAFE087E74B692F`.
  Version remains `0.5.0`.
- Targeted cohorts (13 cohort runs, 809 executions including overlapping filters):
  diagnostic-order-stack **4/4**; optional-property-iter1 **28/28**;
  project-loader-snapshot **112/112**; spread-heritage **104/105**;
  semantic-context **19/19**; cache-regression **90/90**; threadstatic **15/15**;
  cross-file-global **72/72**; new D1231 regression classes **30/30**;
  expectDday cohort **128/128**; negative/heritage cohort **73/74**;
  blind-related cohort **69/69**; incremental targeted cohort **63/63**.
- The two cohort failures are the same existing test:
  `ClassHeritageAssignabilityWaveTests.ChecksResolvedHeritageArgumentsOnceWithoutProjectDiagnosticNormalization`.
  It asserts TS2314 for `class Inner {}` used as `Inner<number>`, while the combined
  candidate reports TS2315. Minimal repro is frozen at
  `inputs/repro-ts2315/`; day7 baseline stdout SHA-256
  `CCFDA90DB37206D63CB91B35D736E832CDFEED04CF36FDBCF9BA6B6141672496`
  reports TS2314. Both the combined candidate and pinned Go produce three identical
  diagnostics (TS2304, TS2315, TS2739), exit 2, and byte-identical stdout SHA-256
  `D89CA88FAA901FD75FB06BF000168B89CCE105C0D0A3064AA64BA02E06752083`.
  The TS2315 path comes from blindPairD's `checkNoTypeArguments` change in
  `TypeResolver.cs`; it is Go-correct for the repro but conflicts with the existing
  day7 test assertion. No candidate logic or test assertion was modified.

## Per-case conformance

- Blind105 per-case run: **73 pass / 16 fail / 16 skip**, raw stdout exact Go
  **80/89 executed** (0 one-sided/missing stdout), versus day7 baseline
  **70/19/16** and **77/89**. Four cases changed: three fail-to-pass
  (`classabstractimportinstantiation`, `parsergenericsintypecontexts2`,
  `tsxintrinsicattributeerrors`) and one fail-to-fail fidelity change
  (`mergesymbolreexportedtypealiasinstantiation`, diagnostic codes
  `2305,2314,2314` -> `2305,2315,2315`; Go is `2300,2300`). Zero regressions.
  Audit SHA-256 `D6C3E2A98F82EEBD4023855D9E152A62CDFBAD512BC58D2ABEBED01420757726`.
- TypeNeg60 per-case run: **49/60** Go-exact, **60/60** identical to day7 reference,
  +0/-0 diagnostics, zero exact regressions; the 11 non-exact cases are unchanged.
  Cases 018 and 021 retain no false TS7053 and are identical to day7. Summary SHA-256
  `56B9F4F65807C15682ED42942D16C5E1FEA5E8E2DE0D9A0F2662578A62D7A6AA`.

## Real-project cold/warm observations

- Vue six-generation: five updates all `Incremental` with `LocalReuseApplied=true`;
  actual checker callbacks **14, 14, 28, 28, 14** (cold 163 each), shadow **0**,
  diagnostics **33** each with cold/warm equality and equal library order, 123 reused
  sources per update. Compared with day7's 41 diagnostics, 8 diagnostics are removed while
  callbacks and reuse stay unchanged. Summary SHA-256
  `7398D05CCDAD36A22569250136F71391163B794BCB054E9435D9CF70F1EB3027`.
- Vue API break/recovery: diagnostics **33, 50, 33, 141, 33, 37, 33** (day7:
  41, 58, 41, 149, 41, 45, 41; 8 fewer in every generation); each of seven generations
  has actual = stats = **163** callbacks, cold 163, shadow **0**, diagnostic equality and
  equal library order. Summary SHA-256
  `770284301FFD443F80B8D4167D80E9C4C6BC22B76833EC515DD6EA4C5642DEC2`.
- Hono six-generation: **6/6 PASS**; diagnostics **39, 39, 39, 39, 40, 39** (day7:
  40, 40, 40, 40, 41, 40; 1 fewer each), cold callbacks **204** each, warm callbacks
  **204 -> 63 -> 32 -> 12 -> 203 -> 203**, callbacks consistent, 47-library order equal,
  diagnostic content equal. Report SHA-256
  `DE260A841E3ED314A8DCD84ECB905B203BCDC805AD9A01D065A328CE48370DE6`.
- Invalidation counterexample matrix: 7 shapes / 37 generations, all diagnostic,
  library-order and initial-library checks equal, total shadow **0**. Summary SHA-256
  `6387CE574BE60D82F24998A957D2AE0D59E04B889A3CBEC6736746B1AAD93229`.

## Residuals

- R6 check/emit and the direct-Go 922-byte audit were **not run**, because the combined
  targeted gate is not fully passing; no R6 count or byte-parity claim is made.
- Integration is blocked on resolving the existing TS2314 assertion versus Go-correct
  TS2315 behavior in an explicitly authorized change. This preflight did not alter the
  candidate logic or weaken/update the test.
- Historical residuals remain: TypeNeg 49/60, blind105 32 non-passing configurations
  (16 fail, 16 skip) with 9 raw stdout mismatches among 89 executed, and the duplicate EOF
  blank line from expComboD. No performance claim is made.
