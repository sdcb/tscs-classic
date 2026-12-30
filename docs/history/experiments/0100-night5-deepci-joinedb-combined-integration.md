# Experiment 0100: night5 deepCI + joinedB combined integration gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5

- Status: **Accepted combined gate — PASS.** Clean authoritative short-path round
  `artifacts/night/night5/runs/r5b` exited 0 with adjacent audit **25/25**.
- Base / adjacent: started from night4 final `886a39e`; clean source/docs/code HEAD at the
  authoritative gate was `e7964882ffe4925c283f93839d940fb5bf0ccd0d` (this Experiment 0100
  docs commit follows without source change). Adjacent reference: night4
  `artifacts/night/night4/runs/r4c`, AOT
  `8C8980109E51A421E7B83BC0DBA46BE0C4FC47E06EB6EDE35209F172302E8BCD`.
- Fixed inputs: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Isolated night5
  inputs: 270 files (frozen fixtures/legacy tools + 42 deepCI matrix inputs + joinedC sequences
  and library-order/library-shrink fixtures); pins set xUnit minimum **4,393**, R6 Vue **42** /
  Hono **53** / routing 0 / ts-essentials 0.

## Integrated commits and records

- `01512c1` — deepCI binding-pattern logical depth guard in `Parser.cs` plus five new Facts in
  `ParserDeepRecursionWaveTests.cs`; Experiment
  [0096](0096-binding-pattern-logical-depth-guard.md) renumbers read-only source deepCI
  Experiment 0090.
- `6fd1727` — Experiment 0096 docs/index.
- `a43da6f` — joinedB: exact byte-identical migration of 8 Core files and 2 existing test files
  from read-only `../n31-stressA` plus new `SemanticIncrementalJoinedBRegressionTests.cs` and
  `SemanticIncrementalStressAProbeTests.cs`. `ProjectSnapshot.cs` was manually merged per
  joinedC migration notes: all hostD `applyCommandLine` fields/overloads/forwarding and both
  `ProjectLoader.Load(projectInputPath, applyCommandLine)` calls are preserved while
  `CaptureIncrementalGraph` gains pinned-global eligibility, `Compiler.CaptureProjectGraph`,
  source reference-library directive rejection, `ReplayMissingQueries`, reference type edges,
  and the combined constructor arguments (`captureMode, applyCommandLine, graphOnlyCapture: true`).
- `e796488` — Experiments 0097–0099, index and `docs/developer-guide.md` semantic sections;
  formal hostD `TypeScriptCS.Watch.Core`/CLI watch, README Watch contract and the night4 guide
  remain intact. `../n31-stressA` records 0080/0083/0084 are renumbered to
  [0097](0097-hono-residual-cycle-local-reuse.md),
  [0098](0098-joinedA-incD-leafB-combination.md) and
  [0099](0099-joinedB-library-order-skipped-diagnostics.md) without modifying source records;
  developer-guide Experiment 0083 reference updated to 0098.

## deepCI evidence (Ubuntu deep recursion, 513 boundary, Go compatibility)

- Root cause/fix retained in Experiment 0096: physical stack headroom varies by OS/thread/JIT,
  so 50,000 nested binding patterns could either hit TS1109 recovery or parse clean depending on
  stack. `Parser.cs` now counts logical binding-pattern nesting across all three entry paths
  (`ParseParameterName`, speculative function-type parameter lookahead, and
  `ParseBindingNameOrPattern`), caps at **512**, and throws into the existing TS1109 recovery
  path at **513** before the physical guard. Normal grammar/syntax paths are unaffected.
- Offline single-node Release build 0 warnings / 0 errors; `ParserDeepRecursionWaveTests`
  **15/15** TRX `artifacts/night/night5/runs/targeted-deepCI/trx/parser-deep.trx` SHA-256
  `F088E71B9EB0ABA5CF85E21E3A04F11E074A96E064AFF7CD37DC3705150DD24D` (original 50,000-depth
  and TS1109 expectations unchanged; five new Facts cover 512 valid / 513 guards across 1 MiB
  and 64 MiB stacks and variables/parameters/function types).
- Independent 42-input Go compatibility matrix (`inputs/deepCI/oracle-depth-matrix`, Go
  baselines under `baseline/deepCI/oracle-depth-matrix`, candidate outputs under
  `outputs/deepCI/tscs-depth-matrix`): normal depths 1/16/64/128/256/512 in array/object ×
  variable/parameter/function-type **36/36 exact** exit+stdout to pinned Go; depth **513** in
  all six contexts is the deliberate tscs safety boundary (Go exit 0/no diagnostics, tscs exit 2
  with one TS1109 `Expression expected.`). Summary SHA-256
  `C60A652F767288F56943B7F227A9EA2884EF6496C19E8E6BEB9EDE7C7CB5E187`.

## joinedB targeted and joinedC real incremental acceptance

- Offline single-node Release solution build 0/0 (including Watch.Core/CLI); semantic
  local/session/probe/plan cohort **88/88** TRX
  `runs/targeted-joinedB/trx/joinedB-targeted.trx` SHA-256
  `C88476B00AC1B92B7C994B70AE57E31E311452E174B0D7F72F9FBACDB616F321`; hostD
  Watch/CLI/Harness cohort **36/36** TRX
  `runs/targeted-joinedB/trx-watch/hostD-watch-targeted.trx` SHA-256
  `24C6323E5A36246F604710E1A6D5026AD8D9655D1F826E3CCD3E84DE5EDAB3D3`.
- Real incremental acceptance `artifacts/night/night5/joinedC/hono6-vue2` (Driver
  `semantic-local`, copied joinedC probe, cold vs warm full diagnostics, full ordered library
  list and actual `SemanticCheckEntryCounter` callbacks cross-checked with session stats),
  summary JSON SHA-256
  `7F3E78FF857E7704A177BFD1EA30451FA9584F45CC1664F3E8BE590E286DFA4D`:
  - Hono **6/6** generations PASS: cold/warm diagnostics exact (53 each, gen4 breaking-export
    54), full **47**-library order identical every gen (order SHA-256
    `c1191c9f…032569b`), cold checker callbacks `157/47/204`; warm callbacks gens 1–5
    `21/42/63`, `1/31/32`, `1/11/12`, `156/47/203`, `156/47/203`; checked/skipped
    `21/245`, `1/265`, `1/265`, `156/110`, `156/110`; local reuse applied gens 1–3.
  - Vue **2/2** generations PASS: **42** diagnostics each, full **36**-library order identical
    (SHA-256 `8a96e3c6…f6612edd`), real cold/warm checker callbacks `127/36/163` both gens;
    gen0 `unresolved-or-dynamic-edge` (`babelUtils.ts`), gen1
    `FullRebuild / SessionIneligible:1`, checked 259 / skipped 0 — conservative fallback with
    exact cold parity and no false incremental skip.
- `observations/library-order` (report SHA-256
  `3C301238D157D9171B677948241070DB1D067BB13D66F2E41DED2F4D0DB7D191`): **2 generations,
  20/20 assertions**; same-library-set order change fails closed with
  `LoadedLibraryClosureChanged:1`, checked 6 / skipped 0, cold/warm diagnostic content and
  library order equal, real checker callbacks cold/warm both 20 (project 4 + bundled 16).
- `observations/library-shrink` (report SHA-256
  `87750119E3C9BC9EF16F50791350B99BC2E7B318C204F2ADE30B5E1334F2AEC6`): **3 generations,
  30/30 assertions**; Baseline + Incremental×2, 0 fallbacks, skipped 4 / checked 11, cold/warm
  exact, real checker callbacks consistent (cold total 28 / warm 18); no-query library shrink
  remains admissible.
- `observations/default-validate` (SHA-256
  `93202FD582A318C8D92FF86D55A7AB9C010BCD9A9A7579E9BC299F100C173A3C`): **7 scenarios / 37
  generations / 369/369 assertions** (SyntaxReuseSession default).
- `observations/semantic-suite-320` (SHA-256
  `520EAFF15E260DF57372083A1F5A37EE6B589ACF949E74013393720945E32AF2`): **6 scenarios / 345
  generations / 3,477/3,477 assertions**, skipped **1,015**, checked **2,814**, fallback
  generations **170**.
- `observations/semantic-local-suite-320` (SHA-256
  `C74922069171750082605165087DB2BC8AC9119DB955613A076A3E64807B9182`): **7 scenarios / 351
  generations / 3,544/3,544 assertions**, skipped **2,626**, checked **1,898**, fallback
  generations **102**.

## Authoritative combined gate — `artifacts/night/night5/runs/r5b`

- Build: offline single-node Release solution 0 warnings / 0 errors on clean `e796488`.
- Full serial xUnit: **4,393/4,393** passed (0 failed/skipped), outcome `Completed`, TRX
  `test-results/full-serial/full.trx` SHA-256
  `1283FF6C7BD1941EC621614C236E320AC416FCCD96B1F24F0202D2876A7DFE22`.
- IncrementalTargeted: **56/56**, TRX SHA-256
  `5E064ABF9BDECDDF8D4CE62A0AADC0606FAB5292ACACF86F8CADE297C08CF46E`.
- Native AOT: `artifacts/night/night5/runs/r5b/publish/win-x64-aot-r5b/tscs.exe`,
  SHA-256 `084960DA69ADF4FB368B5356BE4FE4DE461E5C3CFD1271866E172C7BAB3E062D`,
  **18,844,160 B**, Version **0.4.0**, exit 0, head `e796488`, binary unchanged through R6.
  Size vs night4 18,805,760 B: **+38,400 B (+0.204%)**.
- Probes: matrix 9/9 adjacent-exact, emit 3/3 adjacent-exact, alias 6/6 equivalent/outputs
  match/inputs unchanged.
- TypeNeg: 60 cases, Go-exact **45**, reference Go-exact 45, night4-exact **60/60**, 0
  added/removed, no regressions.
- Blind105: **105/105** candidate/oracle projections/statuses identical to night4; **61 pass /
  28 fail / 16 skip**; 0 changed.
- Official949: **949/949** candidate full projections/stdout/diagnostics/status identical to
  night4 and oracle projections identical; **944** stdout exact Go; totals **749/70/130**;
  0 changed/added/removed.
- R6 four projects: Vue **42→42**, Hono **53→53**, routing-controllers **0→0**,
  ts-essentials **0→0**; check and emit each **0 added / 0 changed / 0 removed**; v3
  `noNewRegressions=true`, anchors clean, completed, inputs identical, no added diagnostics,
  artifacts identical. Direct-Go **922/922** byte-identical (**461 JS + 461 maps**), 0
  missing/extra/changed/regressed.
- HostSmokes: LSP and Watch passed; `WATCH_SMOKE_PASS` includes `ctrlc-initial-exit` and
  `ctrlc-broken-pipe`, metrics `snapshots2500=5 snapshots100k=3 peakGrowthMiB=20.2`.
- Audits: `audits/round-audit-summary.json` SHA-256
  `3F5FCE571B3D09A0644666E0192F9FC605071A4EAC14D070477000AD311AAD86` all gates true;
  `audits/adjacent-round-audit.json` SHA-256
  `23920FB179B48DE19088D8F9A457256275C76A9417B09B041E76A84EE3107748` passed **25/25**
  checks with 0 failures.

## Retained failure/retry and boundaries

- `runs/r5` full xUnit **4,392/4,393** failed once in existing
  `WatchSafeEmitTests.EmitOptIn_OutputParentIsInputFile_KeepsSourceEventsAndRecoversAfterConfigFix`
  (`main.ts/generated` theory): Watch exited after snapshot 1 under its 700ms
  `--idle-exit-ms` window before the test edit was observed. Night5 changed no Watch safe-emit
  code; exact theory cases passed **6/6** over three consecutive targeted reruns
  (`runs/flake-check-watch-safe-emit/run-{1,2,3}`), and fresh authoritative `r5b` passed all
  4,393 tests. Both failure and reruns are preserved; no test was weakened.
- `runs/script-validation-01` passed 0 parse/static/forbidden failures, 15/15 guards and host
  smoke dry-run. `artifacts/night/night5/{README,USAGE,RESULTS}.md` document repeatable
  commands, layouts and hashes; inputs/outputs/baselines are separated.
- R6 residuals remain Vue **42** / Hono **53**; Hono 156-module cycle and Vue
  `unresolved-or-dynamic-edge` conservative fallback remain; library-order change with skipped
  bundled queries fails closed while no-query shrink stays admissible.
- deepCI Windows/stack matrix covers the cross-platform contract; native Ubuntu CI rerun is
  final confirmation; other recursive grammar families retain physical guards.
- VueIncB is deliberately deferred to the next round. No project-name special case, push,
  release, version/deployment change, network, subagent, cross-thread message, goal,
  cleanup/deletion, old-evidence rewrite, unrelated worktree, or formal performance claim.
