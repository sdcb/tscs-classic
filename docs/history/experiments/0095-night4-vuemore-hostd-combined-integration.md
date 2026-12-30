# Experiment 0095: night4 vueMore + hostD combined integration gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night4

- Status: **Accepted combined gate — PASS.** Authoritative clean short-path round
  `artifacts/night/night4/runs/r4c` exited 0 with adjacent audit **25/25**.
- Base / adjacent: started from night3 final `c771659`; clean source/docs/code HEAD at the
  authoritative gate was `c70bfeee5df64f0a17525ba38d9b3716d951b8b6` (this Experiment 0095 docs
  commit follows without source change). Adjacent reference: night3
  `artifacts/night/night3/runs/r3`, AOT
  `DD2C7ADB070375C01B5986208BEB7A7E5A65E7E012F07767FBDC2699B3621C6D`.
- Fixed inputs: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Isolated night4
  inputs: 212 frozen fixture/legacy-tool files plus hostD compile/watch fixtures under
  `inputs/hostD/`; pins under `artifacts/night/night4/baseline/` set xUnit minimum 4,360,
  R6 removal-only Vue 42 / Hono 53 / routing-controllers 0 / ts-essentials 0.

## Integrated commits and records

- `7e82a09` — vueMore: `Checker.Helpers.cs` object-property contextual value widening uses
  shallow `WidenMutableLiteralType` with pinned-Go provenance; byte-identical
  `VueArrayConditionalSpreadRegressionTests.cs` adds 2 Facts; Experiment
  [0090](0090-vuemore-array-conditional-spread-context.md) renumbers read-only source vueMore
  Experiment 0082.
- `7107987` — Experiment 0090 docs/index.
- `c903cd4` — hostD: exact source/tool/test migration of shared
  `tools/Watch/Core/TypeScriptCS.Watch.Core.csproj`, thin `tscs-watch` wrapper
  (`WatchHostEntry.cs`), CLI `-w/--watch` (`WatchCommand.cs` + `Program.cs`),
  optional `applyCommandLine` plumbing through `SourceSyntaxCache`/`ProjectSnapshot`,
  `CliWatchIntegrationTests` (6 Facts), Watch smoke `ctrlc-initial-exit`, and identity
  manifest/test updates for all four payload tools. Read-only source Experiments 0079–0082
  are preserved/renumbered as [0091](0091-cli-inprocess-watch-minimal-loop.md),
  [0092](0092-cli-watch-review-fixes.md),
  [0093](0093-cli-watch-checkers-identity-package-review.md) and
  [0094](0094-shared-minimal-watch-engine-split.md), including both review HOLD fixes, rejected
  MSBuild filter probes and the shared-engine split rationale.
- `ffe5e90` — README.md and `docs/developer-guide.md` Watch contract/boundaries plus
  Experiments 0091–0094/index: official CLI accepts `-w/--watch` for one tsconfig project
  in-process; compiler options come only from tsconfig.json; CLI overrides/source-file/
  `--noEmit false|null`/Watch `--checkers` reject with TS6370; default emit is safe
  byte-compare (only changed bytes written, stale/removed outputs retained); `--noEmit`
  diagnostics-only; Ctrl+C returns last published snapshot exit code, runtime errors 1; no
  `--incremental`/`--incremental-local`/`--build`/`.tsbuildinfo`/LSP or source-file watch;
  standalone extra modes remain tools-only.
- `c70bfee` — integration fix: add `tools/Watch/Core/TypeScriptCS.Watch.Core.csproj` to
  `TypeScriptCS.slnx`. Without the solution entry, `dotnet build TypeScriptCS.slnx -c Release`
  compiled the shared Core project as Debug (126,464 B) and copied it into Release outputs;
  with the entry the Release solution build emits Release Watch.Core (113,664 B), matching
  hostD's intended CI/Release configuration. No behavior/version/deployment change.

## Targeted and functional verification

- vueMore: offline single-node Release build 0 warnings / 0 errors;
  `VueArrayConditionalSpreadRegressionTests` **2/2**, TRX
  `artifacts/night/night4/runs/targeted-vueMore/trx/vueMore-targeted.trx` SHA-256
  `26D2336F568DF681228109BE4EEEC35E4DE1C5F4A8DBB4AD7CC11EA95599FA6F`.
- hostD: offline single-node restore/build 0/0; CLI Watch/WatchFollowup/HostSyntaxReuse/
  HarnessSafety cohort **36/36**, TRX `runs/targeted-hostD/trx/hostD-targeted.trx` SHA-256
  `87EFD490A69B57AA71D30A16C456DE6E0DFE3FE899898ABAFF5B294C1CE87249`; Conformance selfcheck
  **37/37** (includes `tool-payload-includes-managed-watch-assembly`), log SHA-256
  `DA126FAD3574C33597E5810C5948D36B9C72DC80C2DD0BE9AB841B01D9968F91`.
- Script validation: `runs/script-validation-01` retained as a failed adaptation record
  because r6's pinned `eng/real-projects.ps1` SHA-256 was stale after hostD's identity-list
  update; both `run-round-gates.ps1` and `run-r6-check.ps1` now pin
  `C423BE70C747A6062CD0CF0986E8D46161B2800ECFC657178696CD0BE12E7C43`; fresh
  `runs/script-validation-02` passed with 0 parse/static/forbidden failures, 15/15 refusal
  guards and host-smoke dry-run.
- Failed/retried rounds retained: `runs/r4` passed all code gates except the final adjacent
  audit because pinned oracle `tsgo.exe` timed out at 15000 ms on curated official949 case
  `emit/node-modules-conditional-exports(module=node18)`; candidate full projection,
  diagnostics, stdout and artifacts were identical to night3 (oracle-side timeout, recorded
  in `r4/audits/adjacent-round-audit.json`). `runs/r4b` passed on the same source before the
  CI Release-configuration fix; authoritative evidence was regenerated as `runs/r4c` at
  `c70bfee`.

## Authoritative combined gate — `artifacts/night/night4/runs/r4c`

Serially run on clean worktree `c70bfee` against night3 `runs/r3`; all stages exit 0.

- Build: offline single-node Release solution 0 warnings / 0 errors; Watch.Core Release
  113,664 B included; build metadata `exitCode=0`, clean `worktreeStatus=[]`.
- Full serial xUnit: **4,360/4,360** passed (0 failed/error/timeout/skipped), outcome
  `Completed`, TRX `test-results/full-serial/full.trx` SHA-256
  `EAB9CF65D2295715D8EE7445619247FC243D798A3669BDC86FE08178CE7459F2`; night3 4,351
  + vueMore 2 + CliWatchIntegrationTests 6 + HarnessSafety 1.
- IncrementalTargeted: **56/56**, TRX SHA-256
  `7D480F7E22A2A5887BE41810AC213359538939718165816943355392589EC5AD`.
- Native AOT: `artifacts/night/night4/runs/r4c/publish/win-x64-aot-r4c/tscs.exe`,
  SHA-256 `8C8980109E51A421E7B83BC0DBA46BE0C4FC47E06EB6EDE35209F172302E8BCD`,
  **18,805,760 B**, Version **0.4.0**, exit 0, head `c70bfee`, binary unchanged through R6.
  Size: vs night3 17,917,440 B **+888,320 B (+4.958%)**; vs hostC 19,456,512 B
  **−650,752 B (−3.345%)**; vs pre-Watch 17,899,008 B **+906,752 B (+5.066%)**.
- Probes: matrix 9/9 match night3 adjacent (inherited legacy Go difference unchanged),
  emit-check 3/3 match night3 adjacent, alias-repro 6/6 `allOutputsMatch=true
  allInputsUnchanged=true allEquivalent=true`.
- TypeNeg: cases 60, candidate Go-exact **45**, reference Go-exact 45, candidate
  reference-exact **60/60**, added/removed 0/0, no regressions.
- Blind105: **105/105** candidate/oracle projections/statuses identical to night3; statuses
  **61 pass / 28 fail / 16 skip**; 0 changed.
- Official949: **949/949** candidate full projections/stdout/diagnostics/status identical to
  night3 and oracle projections identical; **944** stdout exact Go; totals **749/70/130**;
  0 changed/added/removed.
- R6 four projects: Vue **45→42**, Hono **53→53**, routing-controllers **0→0**,
  ts-essentials **0→0**. v3 full-stdout report flags `noNewRegressions=true`, anchors clean,
  completed, inputs identical, `allNoAddedDiagnostics=true`, `allArtifactsIdentical=true`;
  check and emit each **0 added / 0 changed / 3 removed** Vue diagnostics, identical removed
  sets and count conservation, 0/0/0 for Hono/routing/ts-essentials. Exact removed Vue
  positions (both variants):
  `packages/compiler-core/src/parser.ts(999,9)` TS2322,
  `packages/compiler-core/src/utils.ts(172,13)` TS2322,
  `packages/compiler-core/src/utils.ts(208,13)` TS2322. The pre-existing runtime-core/compat
  diagnostics remain unchanged; no new diagnostic was added or changed.
- Direct-Go R6 artifacts: **922/922** byte-identical (**461 JS + 461 maps**), 0 missing,
  0 extra, 0 changed vs night3, 0 regressions; `allArtifactsMatchGo=true`,
  `zeroRegressionsVsBaseline=true`.
- HostSmokes: LSP and Watch passed. Watch smoke `WATCH_SMOKE_PASS` includes
  `ctrlc-initial-exit` and `ctrlc-broken-pipe`; metrics `snapshots2500=3 snapshots100k=2
  peakGrowthMiB=17.9`; standalone `tscs-watch` wrapper/default/incremental behavior retained.
- Audits: `audits/round-audit-summary.json` SHA-256
  `DD9465E903B7A6ED2BBCA6F43A61F0BD7641E5A76A2A6058F550602F571356BD` all gates true;
  `audits/adjacent-round-audit.json` SHA-256
  `8C2EE7F56B35D4CCC6649D498C7B7AB45FF1410018800D80C3F160A6114F8271` passed **25/25**
  checks with 0 failures.

## Independent hostD probes (`artifacts/night/night4/outputs/`)

- AOT CLI contract probe `cli-r4c/summary.json` SHA-256
  `BDC7019B5884FD597AD0606E6A74E0DB8F7B49FBEC0242C79B00841FB263139D`: **10/10** —
  version 0.4.0; help advertises `-w/--watch`, `--noEmit` and `.tsbuildinfo` boundary;
  ordinary single compile writes `out/a.js`; normal CLI `--checkers 2` stays accepted;
  Watch `--strict`, `--checkers 2`, `--noEmit false`, source-file mode exit 1 with TS6370;
  `--watch --incremental` exit 1 TS5023; no `.tsbuildinfo` written.
- Identity probe `identity-shared/identity-result.json` SHA-256
  `86AE31F799BC90745E751940EF45E56C2E73E3CA1C2A4037EF2CD07B4D655C68`: real-projects,
  vscode, Harness and Conformance payloads all include `TypeScriptCS.Watch.Core.dll`, omit
  standalone `tscs-watch.dll`, and each digest changes on Watch.Core-only tamper (**4/4**).
- Local packaging: `packages/Sdcb.TypeScriptCS.Cli.0.4.0.nupkg` **3,101,114 B**, SHA-256
  `A354DCCDC840197049B84CD06A36122B77736F713024DAF19CA73878A8FEE40C`; package contains
  `tools/net11.0/any/TypeScriptCS.Watch.Core.dll`, no `tscs-watch.exe/dll/deps/runtimeconfig`;
  `DotnetToolSettings.xml` exposes only command `tscs`.
- Isolated offline temp install under `installed-tool/` (no global install): installed
  `tscs.exe` reports Version 0.4.0, help contains `-w, --watch`, single compile produces
  `out/a.js`; installed real Watch Ctrl+C probe
  `tool-runs/installed-watch/probe-result.json` SHA-256
  `9C073EA7BFC490CF9EC4E33F1A03F8671F340610DB8A187100CB4F4BCACB6E6D` passed with
  `initialOutput=true recoveredOutput=true attached=true signaled=true exited=true
  exitCode=0 stoppedMarker=true stderrEmpty=true pass=true`; summary
  `tool-runs/installed-summary.json` SHA-256
  `445AC238C9872C1033A30B078D26AC403ADAF8197ECE129D2DC2B6B94D30E324`.
- CI compatibility: `TypeScriptCS.slnx` now includes Watch.Core so solution Release/CI builds
  use Release config; cross-platform tests avoid hardcoded drive paths and use
  `DOTNET_HOST_PATH` fallback/temp workspaces, while Windows-only real-console Ctrl+C probes
  remain explicitly guarded. Full serial xUnit and Conformance selfcheck passed.

## Diff and boundaries

- `git diff --check c771659..HEAD` is clean (0 errors) after this docs commit; no source
  changes after the clean `r4c` build.
- No new regression/timeout remains; no test weakened, no vueMore/hostD item was quarantined
  or reverted. Residual R6 Vue **42** / Hono **53** and inherited 105/949/typeNeg gaps remain.
- README and developer-guide now state the official CLI Watch contract and boundaries,
  including no `.tsbuildinfo`, no incremental/build/source-file watch/LSP, safe byte-compare
  emit default and tsconfig-only options; standalone extra modes stay tools-only.
- Evidence layout: `artifacts/night/night4/{inputs,baseline,outputs,runs,scripts}` with
  separated inputs/outputs/baselines; `artifacts/night/night4/RESULTS.md` indexes hashes.
  Earlier night/gate/previous and sibling trees remained read-only.
- No push, release, version/deployment change, network, subagent, cross-thread message, goal,
  cleanup/deletion, old-evidence rewrite, unrelated worktree, or formal performance claim.
