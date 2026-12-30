# Experiment 0089: night3 compC + honoC combined integration gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night3

- Status: **Accepted combined gate — PASS.** Clean single-node serial round
  `artifacts/night/night3/runs/r3` exited 0 with no new regression or timeout and no
  quarantine/repair needed.
- Base / adjacent: started from night2 final `d1deb059f66cb352f38a79e770796481024bea91`;
  clean source/docs HEAD at the gate was `c370da5f9231e994591112aba473c6dbd06bbee1`
  (Experiment 0089 docs commit follows without source change). Adjacent reference was night2
  `artifacts/night/night2/runs/round2`, AOT
  `5CBC2937BA67D97B5E7EE33753205029CD38A345E2BDFC8314331EF108734A5A`.
- Fixed inputs: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen runner
  `A31959A0…B8A5F`. Isolated night3 inputs: 218 files (frozen previous fixtures/legacy tools
  plus six fixed-Go guard fixtures under `inputs/generic-guard/`); pins under
  `artifacts/night/night3/baseline/` set xUnit minimum 4,351, typeNeg 60/>=45,
  blind105 105, official949 949/>=944, R6 Vue 45 / Hono 53 / routing 0 / ts-essentials 0.

## Integrated commits and records

- `03d3f7f` — compC completion query-recovery conditional fast path and decoded
  line-continuation guard: `Checker.cs`, `TypeResolver.cs` (`UnquotePropertyName` internal
  reuse), and `ProjectAnalysisCoreQueryTests.cs` (6 new Facts; empty-string/empty-key
  counterexamples, cross-file/global augmentation, LF/CRLF/getter decoded keys).
  Rejected first-round and corrected designs are preserved in Experiments
  [0085](0085-completion-query-recovery-empty-member-prototype.md),
  [0086](0086-completion-recovery-empty-key-review-fix.md) and
  [0087](0087-completion-recovery-line-continuation-decode.md); these renumber read-only
  compA source Experiments 0079–0081 without copying conflicting numbers.
- `8969df1` — allow `artifacts/night/night3` as an LspWarmLab evidence root.
- `769f5b5` — honoC overloaded union predicate flow: exact source diff for
  `Checker.Flow.cs`, `Checker.Helpers.cs`, `Checker.cs`, plus byte-identical
  `ArrayEveryOverloadFlowRegressionTests.cs` (6 Facts),
  `OverloadedUnionPredicateFlowRegressionTests.cs` (4 Facts), and
  `UnionTypePredicateFlowRegressionTests.cs` (3 Facts). Experiment
  [0088](0088-overloaded-union-predicate-flow-merged-hono-revisions.md) consolidates the
  three source honoA/honoB/honoC rounds (r1 Vue regression rejection, honoB union-predicate
  HOLD/correction, final honoC Go `getUnionSignatures/findMatchingSignatures` matching with
  explicit `this` preservation) without rewriting source evidence.
- `c370da5` — Experiments 0085–0088 and index entries. This Experiment 0089 and the index
  update are the final docs-only commit.

## Targeted and independent functional evidence

- compC (`artifacts/night/night3/runs/targeted-compC/`): offline single-node Release build
  0 warnings / 0 errors; `ProjectAnalysisCoreQueryTests` **27/27** TRX
  `core-query-27/core-query.trx` SHA-256 `718A55E493F025D7E71990F25F04693231D1047AA801AF682A10E15CBB6600A9`;
  `LspIncrementalDiagnosticsTests` **9/9** TRX
  `lsp-incremental/lsp-incremental.trx` SHA-256 `87EB56529E68D6CC143FD0645FBA0649229BE4E8018AD1D244462BC862CCBECF`;
  WarmLab/default functional checks **6/6 PASS** (self-test **26/26**, two-module plain/local,
  connected/components cold controls, timeout cleanup) summary
  `warmlab-check-summary.json` SHA-256 `7D8EEF2C7480EE429C9B359A8F0A9C1D9FA1AFEE1262E6D06C5C5416BB577E0B`.
- honoC (`artifacts/night/night3/runs/targeted-honoC/`): offline single-node Release build
  0 warnings / 0 errors; original cohort **80/80** TRX SHA-256
  `9BA343C6A94F3A64FE9EA31AF534EF040215BC77F942A951D1C639BF6749DD0B`; supplemental cohort
  **53/53** TRX SHA-256 `A75FF53E62189DE06DC10008DCF07CB83009CF7BFAA9109AA9612289D1DD948F`;
  new overloaded/union regression cohort **7/7** TRX SHA-256
  `619783165325CB1125343D8A73B30D48261B50B45F4C1FF86815D0AACC2FA100`.
- Fixed-Go guards after combined AOT on six fixtures under `inputs/generic-guard/`:
  **6/6 exact** exit/stdout (old positive/negative exit 0/2, union positive/negative exit 0/2,
  overloaded-union positive/negative exit 0/2), summary
  `artifacts/night/night3/outputs/generic-guard-r3/summary.json` SHA-256
  `BA2BC49C561DFBA8C89FEDC228B49EE48C50C9D506E077C9330B0463F39A3A90`; Go baselines separated
  under `artifacts/night/night3/baseline/generic-guard-r3/`.
- Combined WarmLab/default functional check under `artifacts/night/night3/warmLab-combined/`:
  **6/6 PASS**, report `artifacts/night/night3/runs/r3-warmlab/warmlab-check-summary.json`
  SHA-256 `9ED80F6433DA1476F1D957C24B1F0F99DC4864F08BF38F5DC23DABCE1B45B363`:
  self-test **26/26** (same SHA-256 as compC), default two-module plain/local, connected
  **13/13** validations + 8 cold controls, components **14/14** + 10 cold controls, expected
  timeout exit 1 with timeout guard passed and **0 residual descendants**.
- Night3 script validation (`runs/script-validation-01/`): `allPassed=true`, 0 parse/static
  or forbidden hits, 15/15 refusal guards and host-smoke dry run passed.
- Records and docs handoff: `artifacts/night/night3/{README,USAGE,RESULTS}.md` (ignored evidence
  only; no tracked tool/source changes in this docs commit).

## Combined full gate — `artifacts/night/night3/runs/r3`

Ran serially on a clean worktree at `c370da5` against night2 `round2`; all stages completed
with exit 0. Build restore/build used offline local NuGet cache, single node `-m:1 -nr:false`,
shared compilation/build servers disabled.

- Build: Release solution restore/build 0 warnings / 0 errors; frozen runner restored/pinned;
  build metadata `exitCode=0`, head `c370da5`, `worktreeStatus=[]`.
- Full serial xUnit: **4,351/4,351** passed (0 failed/error/timeout/skipped), outcome
  `Completed`, TRX
  `test-results/full-serial/full.trx` SHA-256
  `3E2AE3AC4B81E1C7649F70D1DABE8F55E9285DA8CE521830A35421CBBB26DAB4`; 4,332 night2
  + 6 compC + 13 honoC Facts.
- IncrementalTargeted: **56/56** passed, TRX SHA-256
  `BC358FE9051FC542B25BB6E6453548BBE62D0003BE8FE295976354B99F62AB7A`.
- Native AOT publish: `artifacts/night/night3/runs/r3/publish/win-x64-aot-r3/tscs.exe`,
  SHA-256 `DD2C7ADB070375C01B5986208BEB7A7E5A65E7E012F07767FBDC2699B3621C6D`,
  **17,917,440 B**, Version **0.4.0**, AOT metadata exit 0, head `c370da5`, binary hash
  unchanged through R6 runs.
- Probes: ordering matrix 9/9 cases match night2 adjacent (8/9 match Go; inherited
  file-order legacy difference unchanged), emit-check 3/3 match night2 adjacent (inherited
  legacy Go differences unchanged), alias-repro 6/6 rows `allOutputsMatch=true
  allInputsUnchanged=true allEquivalent=true`; report SHA-256 matrix
  `D5873E7AD4CC783DE361B48D3F6E69EB4E78EC5A7DBB4F469AD63266D2DCF866`, emit
  `7468CB6CAB62DC47A683E30954DA8829A9DA32F79B1D1D6602AF5449DBC5CEE5`, alias
  `0CCA175BEC0DB54F85D73EF7A239FA12E521CFFEA6801B5A48F628F82104168D`.
- TypeNeg: `type-neg/gate.json` SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`: `passed=true`,
  cases **60**, candidate Go-exact **45**, reference Go-exact 45, candidate reference-exact
  **60/60**, added/removed vs reference 0/0, no regressions.
- Blind105: `audits/blind105-per-case-audit-v2.json` SHA-256
  `DA8A5E37368EE9FA0E045A5709C9B01D31E729BBC4619FB3BECD3113FD651959`: **105/105**
  candidate full projections/oracle projections/statuses identical to night2; statuses
  **61 pass / 28 fail / 16 skip**; 0 added/removed/changed; allPerCaseIdentical true.
- Official949: `audits/official949-per-case-diagnostics-v2.json` SHA-256
  `1667445A9A0B3381CC187A762AF10F834FB342468BCD6893890EA6E0801EA67F`: **949/949**
  candidate full projections/stdout/diagnostics/statuses identical to night2 and oracle full
  projections identical; **944** stdout exact matches oracle; per-case totals **749 pass /
  70 fail / 130 skip**; 0 added/removed/changed; allCandidateFullProjectionsIdentical true.
- R6 four-project check/emit: `audits/r6-artifacts-direct-go-v2.json` SHA-256
  `E7FDB7448C56E566455FEE60BDFAAD3CFF43781B58882C6AF5C7361419582139` and full-stdout
  `comparisons/r6-check-emit-vs-night2-v3-full.json` SHA-256
  `7690D3C5A410A3B6972D9429D435DD4A6DA208076D755478973E1E2570AA16B0`. Residuals:
  Vue **45→45**, Hono **59→53**, routing-controllers **0→0**, ts-essentials **0→0**.
  Check and emit each had **0 added / 0 changed / 6 removed** Hono diagnostics (0/0/0 for
  other projects), with check/emit removed position sets identical and exact count
  conservation. v3 flags `noNewRegressions=true`, all anchors clean, all projects completed,
  all inputs identical, `allNoAddedDiagnostics=true`, `allArtifactsIdentical=true`.
  The six removed Hono diagnostics (identical in check and emit) are:
  `src/jsx/components.ts(206,16)` TS2339 `Property 'map' does not exist on type 'never'`;
  `(206,21)` TS7006 `html`; `(220,16)` TS7006 `c`; `(221,18)` TS7019 `args`;
  `(223,29)` TS7006 `content`; `(251,29)` TS7006 `error`. These are the linked
  `htmlArray.every` never false positive plus its implicit-any cascade; anchored oracle
  diagnostics are zero and all emitted artifacts are unchanged.
- R6 direct-Go artifacts: **922/922** byte-identical (**461 JS + 461 maps**), 0 missing,
  0 extra, 0 changed vs night2 baseline, 0 regressions; `allArtifactsMatchGo=true`,
  `zeroRegressionsVsBaseline=true`.
- HostSmokes: LSP and Watch both passed; `smokes/summary.json` SHA-256
  `5F34509DA64FF5CBEAAF25F6E52F8F56AE565BCCDBCD59A7225FFC8BF2916B7E`.
- Audits: `audits/round-audit-summary.json` SHA-256
  `7E37C50CAE1563EC83ACB3F166B9AAFEAA5190B5B61DB355BDE4C6C5BD1077B7` has all gates true;
  `audits/adjacent-round-audit.json` SHA-256
  `18C5E1437167F0F659CA55F6E011EF285C1D71938DD4302325BA9337EA937CCF` passed
  **25/25** checks with 0 failures, including isolated input manifest, previous evidence
  manifest, exact diagnostic positions, verified false-positive removals, typeNeg no
  Go-exact regression and oracle-zero proof.

## Diff and boundaries

- `git diff --check d1deb05..HEAD` is clean (0 errors) after this docs commit; no tracked
  source changes were made after the clean gate build.
- No new regression, timeout, memory-cap event, test weakening, or additional code fix was
  needed. Residual R6 diagnostics remain Vue **45** / Hono **53** and inherited 105/949/typeNeg
  gaps are unchanged.
- Evidence layout: `artifacts/night/night3/{inputs,baseline,outputs,runs,scripts,warmLab-combined}`
  with inputs/baselines/outputs separated; `artifacts/night/night3/RESULTS.md` contains the
  full hashes index. Previous/night1/night2/gateA and sibling trees were read-only.
- No push, release, version/deployment change, network, subagent, cross-thread message, goal,
  cleanup/deletion, old-evidence rewrite, or formal performance claim was made.
