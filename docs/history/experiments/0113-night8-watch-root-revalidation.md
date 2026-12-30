# Experiment 0113: Watch root observation revalidation and idle race fix

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5 (`watchRace`)
- Night8 migration: **Accepted and integrated as part of `57912b3`** together with follow-up Experiment 0114. Source evidence remains read-only under `../n31-watchRace/artifacts/night/{watchRace,raceB}/`; fresh night8 probes are under `artifacts/night/night8/raceB/`; combined acceptance is Experiment 0117.

- Status: **Accepted targeted fix candidate (source record; integrated in night8 as part of `57912b3`).** Fixes intermittent missed Watch
  events at the snapshot/watcher and idle-wait boundaries, adds deterministic root/queue
  regressions and a CLI shared-engine regression, and preserves the existing 700 ms idle window.
- Worktree / branch: `n31-watchRace` / `night/n31-watchRace`; starting HEAD
  `886a39eb70f959af0c69784f3f1b2725b4b00dc3`.
- Fixed Go checkout: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Incident and investigation

Night5 `runs/r5/test-results/full-serial/full.trx` had one failure out of 4,393:
`WatchSafeEmitTests.EmitOptIn_OutputParentIsInputFile_KeepsSourceEventsAndRecoversAfterConfigFix`
with `outputParent: "main.ts/generated"`. The child printed snapshot 1 and then
`=== watch stopped snapshots=1 ===`; snapshot 2 never appeared (TRX SHA-256
`EF9D4DF9802B6A1D9E12F529E9240EF0C14F259198287ECC02793DAFEB64B838`). The same case passed in
night4 `r4c` (1.54 s per row).

The initial output-filter hypothesis was rejected. When `main.ts` exists as a file,
`WatchEmitter.AddMissingDirectories` returns before registering either `main.ts` or
`main.ts/generated` as an owned output directory; reflection on the baseline DLL confirmed zero
registered directory entries for `AGENTS.md/generated`. The recorded filter only contained the
planned `main.ts/generated/main.js` output path.

Two real gaps remained:

1. **Capture-to-watcher coverage race for root inputs.** The normal startup path creates the root
   watcher before initial capture, but `ProjectWatchers.Reconcile` only rechecked external
   observations after installing/rebuilding watcher coverage. If the root watcher was first
   installed or rebuilt after capture (including after invalidation), a root input change in that
   interval was not re-enqueued. The new deterministic regression failed on baseline:
   `ProjectWatchers_Reconcile_ReenqueuesWhenRootInputChangesAfterCapture` (queue version remained
   `0`).
2. **Idle-timeout event loss.** `WatchEventQueue.WaitForChangeAsync` checked `_version` and cleared
   `_waiter` in separate critical sections, leaving a last-instant lost-wakeup window. More
   importantly, both watch loops immediately exited when the idle wait returned `false`; a
   committed source edit whose native watcher callback was delayed past the timer (for example
   after a scheduler/GC stall) therefore produced `snapshots=1` even though the filesystem had
   changed. Extending the timeout or adding a fixed sleep would only narrow this race.

The first diagnostic probe (`harness/suspend-race-probe.ps1`) suspended the whole watch process
for 900 ms around the edit. Both baseline and fixed completed snapshot 2 in that ordering, so
that probe was rejected as a deterministic reproducer and retained under
`inputs/suspend-race-*` / `outputs/suspend-race-*`. `harness/rebind-missed-event-probe.ps1`
detaches the watched directory handle at the same path and commits the source edit in the
replacement directory, which reproducibly gives baseline `snapshots=1` and fixed `snapshots=2`
without changing the 700 ms timeout.

## Fix

`tools/Watch/Program.cs`:

- `WatchEventQueue.WaitForChangeAsync` now checks the version and clears `_waiter` under one lock
  on timeout; cancellation clears the waiter before rethrowing.
- `ProjectWatchers.SetRoot` reports whether root coverage was created/rebuilt. `Reconcile`
  propagates that flag so root inputs are included in the capture-to-watcher observation recheck.
- `RecheckSnapshot` runs after initial compilation/reconciliation/emission and before the host
  waits for events, closing the initial publication/readiness window. Both the minimal shared
  `RunProjectWatchAsync` (standalone default/emit and CLI `--watch`) and the standalone
  incremental loop are covered.
- On idle timeout both loops verify that no queued version arrived and that the current snapshot
  still matches disk before exiting. A mismatch resumes normal debounce/refresh instead of treating
  the timeout as quiescence.
- `SnapshotMatchesDisk` reuses the snapshot's captured queries and file observations. Current
  generation owned output files/directories are filtered from both captured and live enumeration
  answers, so newly written artifacts cannot manufacture a false refresh.

Tests added in `WatchFollowupRegressionTests` and `CliWatchIntegrationTests` cover the root
capture-to-watch race, snapshot-vs-disk root change detection, timeout/cancellation waiter cleanup,
and the same input-file output-parent error/recovery journey through `tscs --watch` on the shared
engine.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, shared compilation disabled): **0 warnings /
  0 errors**.
- Baseline deterministic red: `baseline-new-regression.trx` 0/1 (root reconcile test, failed).
- Deterministic missed-event rebind probe, 700 ms timeout unchanged: baseline **0/6** produced
  snapshot 2 (`snapshotCount=1` all six rounds); fixed **6/6** produced snapshot 2
  (`snapshotCount=2`, `stderrLength=0` all six rounds).
- Fixed directed Watch cohort (`WatchSafeEmitTests`, `WatchFollowupRegressionTests`,
  `WatchIncrementalModeTests`, `WatchInternalInferenceRegressionTests`,
  `WatchComponentCastRegressionTests`, `CliWatchIntegrationTests`): **43/43**,
  `fixed-watch-cohort-1.trx`; final post-documentation rerun also **43/43**,
  `final-directed.trx` (`TypeScriptCS.Watch.Core.dll` SHA-256
  `CC4F4D64C44799C449134FFDBA8FA0449866EC0FC2FC81E9F75FB37D4E46A683`).
- Standalone failing theory: baseline normal-load 12 rounds **24/24** passed (rare race not hit);
  fixed 12 rounds **24/24** passed. Baseline class sweep 3 x 11 = **33/33** passed.
- CLI shared engine: baseline existing process recovery 6 rounds **6/6** passed; fixed two CLI
  scenarios (edits/error recovery and input-file output-parent recovery) 6 rounds **12/12** passed.
- No full xUnit run, commit, push, release, version, deployment, network, profiling, or formal
  performance claim was made.

## Evidence map

All new evidence is under `artifacts/night/watchRace/`, with inputs, outputs and baseline build
separated:

- Baseline build copy: `baselines/build-original-886a39e/` (`TypeScriptCS.Watch.Core.dll` SHA-256
  `B0934B8C6F8585D63F6210E2E877F7BF65D6F8CCFC24C88DEF3EFE7874EF740E`).
- Deterministic baseline red TRX: `outputs/baseline-new-regression/baseline-new-regression.trx`.
- Rebind probe harness and formal 6+6 JSONL/stdout/stderr:
  `harness/rebind-missed-event-probe.ps1`,
  `inputs/rebind-probe-{baseline,fixed}/formal-1/`,
  `outputs/rebind-probe-summary/{baseline,fixed}-formal-1.jsonl`, and
  `outputs/rebind-probe-{baseline,fixed}/formal-1/`.
- Rejected suspend probe (retained): `harness/suspend-race-probe.ps1`,
  `inputs/suspend-race-{baseline,fixed}/diag-1/`, `outputs/suspend-race-{baseline,fixed}/diag-1/`.
- Fixed/green TRX cohorts: `outputs/fixed-smoke-1/`, `outputs/fixed-safe-emit/`,
  `outputs/fixed-unit-cli/`, `outputs/fixed-watch-cohort-1/`, `outputs/fixed-rounds/`,
  `outputs/cli-fixed-rounds/`, `outputs/final-directed/`.
- Baseline normal-load cohorts: `outputs/baseline-probe-1/`, `outputs/baseline-rounds/`,
  `outputs/baseline-class/`, `outputs/baseline-stress/`, `outputs/baseline-stress-real/`,
  `outputs/cli-baseline-rounds/`.

## Remaining boundaries

- Continuous watch (`idleExitMs=0`) still relies on native FileSystemWatcher notifications after
  initial/coverage revalidation. A forced mid-run loss of the root watcher handle is repaired at
  the next idle boundary when idle exit is enabled; no periodic polling was added for
  `idleExitMs=0`.
- Windows host only; non-Windows watcher behavior and a full integration gate remain for the
  integrator. Changes are intentionally left uncommitted in `n31-watchRace`.


