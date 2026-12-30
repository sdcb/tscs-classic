# Experiment 0092: CLI Watch review counterexamples and fixes

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night4

- Status: **Accepted hostD review-fix round — retained provenance.** This is the night4 renumbering of read-only source hostA Experiment 0080. Both HOLD blockers (the `--noEmit` loader merge/TS5096 miss and Ctrl+C returning 0 after an initial failing snapshot) are fixed in final hostD commit `c903cd4`.
- Source provenance: `../n31-hostA/docs/history/experiments/0080-cli-watch-review-fixes.md` and read-only source evidence under `../n31-hostA/artifacts/night/hostB/`. Cross-references renumbered 0079–0082→0091–0094; technical content preserved.
- Night4 integration context: the optional `applyCommandLine` plumbing through `ProjectSnapshot`/`SyntaxReuseSession` and `steadyExitCode = initialExitCode` are included exactly in `c903cd4`; `CliWatchIntegrationTests` six Facts pass in the night4 targeted cohort.
- Independent night4 targeted verification: offline single-node restore/build 0 warnings / 0 errors; CLI Watch/WatchFollowup/HostSyntaxReuse/HarnessSafety cohort **36/36** TRX `artifacts/night/night4/runs/targeted-hostD/trx/hostD-targeted.trx` SHA-256 `87EFD490A69B57AA71D30A16C456DE6E0DFE3FE899898ABAFF5B294C1CE87249`; Conformance selfcheck **37/37** log `runs/targeted-hostD/conformance-selfcheck.log` SHA-256 `DA126FAD3574C33597E5810C5948D36B9C72DC80C2DD0BE9AB841B01D9968F91`; final hostD source/code integrated as `c903cd4` (docs commit follows without code change). Combined night4 gate and independent CLI/identity/package/Ctrl+C/AOT probes are recorded in Experiment 0095.

## Retained source record (read-only provenance)

Date: 2026-12-30 night 1231 (Asia/Shanghai)

- Worktree / branch: `n31-hostA` / `night/n31-hostA`; review/fix pass over the uncommitted
  [Experiment 0091](0091-cli-inprocess-watch-minimal-loop.md) candidate.
- Starting HEAD: `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Fixed Go checkout: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## HOLD review and real-AOT counterexamples

The independent review found two contract blockers in the 0091 candidate, both reproduced with
the pre-fix AOT (`19,454,976 B`, SHA-256
`33B29B5DE792DA0DAD9D326AC8B912219ACF0A062708C39BDE265DC071A7A198`):

1. `--watch --noEmit` only disabled the Watch emitter; `ProjectSnapshot` still called
   `ProjectLoader.Load(projectPath)` without merging `NoEmit=true`. On a fixture with
   `allowImportingTsExtensions: true`, ordinary CLI, pre-watch CLI and pinned Go all exited 0
   for `-p . --noEmit`, but `tscs --watch -p . --noEmit` emitted TS5096 and `exit=2`.
2. After an initial failing snapshot (`exit=2`), Ctrl+C returned the pre-loop
   `steadyExitCode=0` instead of the last published snapshot's exit code.

`artifacts/night/hostB/20261231-cli-watch-fix/outputs/pre-fix/probes-20261231-7/probe-result.json`
records `preFixCounterexamplesReproduced=true`, including eight conflict-argument cases that
already exited 1 with zero writes and the allowed default-Watch path writing `out/a.js`.
Earlier probe attempts (`probes-20261231-{2..6}`) remain under the same output root as harness
development evidence.

## Fixes

- `ProjectSnapshot` gains an optional `applyCommandLine` callback, forwarded to
  `ProjectLoader.Load` and preserved across refresh/update/query projection/incremental graph
  capture. Existing public overloads and `null` default keep prior behavior. `SyntaxReuseSession`
  accepts and forwards the same optional callback.
- The official CLI passes a `NoEmit=true` callback only when `--noEmit` is true; false/null
  remains rejected with TS6370, and all other accepted/rejected options keep the 0091 contract.
- `tools/Watch/Program.cs` sets `steadyExitCode = initialExitCode` after the first snapshot is
  published, so Ctrl+C after an initial failed snapshot returns 2 (or the matching snapshot exit
  code), and guards option-override entry points against incremental Watch modes.
- No compiler checking/emitting or Watch fallback semantics changed.

## Verification

- Offline single-node Release test-project build (`-m:1 -nr:false`,
  `UseSharedCompilation=false`): **0 warnings / 0 errors**.
- `CliWatchIntegrationTests` **6/6**, including new noEmit merge/refresh, default-watch TS5096
  negative, and conflict no-write regressions.
- Original relevant cohort **59/59**; affected Core snapshot/syntax/incremental cohort **63/63**.
- Complete `tools/Watch/test-watch-smoke.ps1`: **WATCH_SMOKE_PASS**, adding
  `ctrlc-initial-exit`; burst metrics `snapshots2500=3 snapshots100k=2 peakGrowthMiB=15.3`.
- Post-fix AOT: `19,456,512 B`, SHA-256
  `15ACD5A6E0DFC10AA86C50C9480F199C941DD79B1F9B8A8B81BED7BC15415736` (`+1,536 B` vs
  pre-fix; `+1,557,504 B` / `+8.702%` vs pre-watch).
- `outputs/post-fix/probes-20261231-1/probe-result.json` records `contractPassed=true`:
  `--noEmit` initial snapshot clean, edit gives TS2322 with no TS5096 and no writes, Ctrl+C gives
  exit 2; initial-error Ctrl+C gives exit 2; all eight conflict cases give exit 1 and zero
  writes; allowed default Watch writes `out/a.js`; dotnet was absent from PATH and `DOTNET_ROOT`.

## Evidence and boundaries

Independent hostB evidence is separated under
`artifacts/night/hostB/20261231-cli-watch-fix/{inputs,baselines,outputs,scripts}`; see its
`README.md` and `summary.json`. Pre-existing hostA evidence was left untouched. The official
CLI retains the 0091 boundaries: single tsconfig project, no CLI compiler overrides,
no incremental/build/`.tsbuildinfo`, no source-file Watch or LSP. No full xUnit, Linux/macOS AOT,
formal performance, commit, push, release, network or deployment change was performed.
