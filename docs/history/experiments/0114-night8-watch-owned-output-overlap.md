# Experiment 0114: owned output-directory overlap revalidation

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5 (`raceB`)
- Night8 migration: **Accepted as the raceB follow-up in `57912b3`**; references to source Experiment 0096 are renumbered as Experiment 0113. Source evidence remains read-only under `../n31-watchRace/artifacts/night/raceB/`; fresh night8 probes are under `artifacts/night/night8/raceB/`; combined acceptance is Experiment 0117.

- Status: **Accepted follow-up fix candidate (source record; integrated in night8 as part of `57912b3`).** Closes the independent-review
  counterexample against Experiment 0113: a new source file under an owned output directory that
  overlaps the project include was hidden by idle-mode disk revalidation. Preserves Experiment
  0113's root-change recovery, waiter cleanup, 700 ms idle window, and output self-suppression.
- Worktree / branch: `n31-watchRace` / `night/n31-watchRace`; starting HEAD
  `886a39eb70f959af0c69784f3f1b2725b4b00dc3`.
- Fixed Go checkout: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Independent-review counterexample

Configuration: `outDir: "src/gen"`, `include: ["src/**/*.ts"]`, `exclude: []`, with initial
`src/a.ts`. Snapshot 1 emits `src/gen/a.js` and registers the newly created `src/gen` as an owned
output directory. If the native watcher handle is lost (modeled by moving the project directory
away, recreating the same path with unchanged `tsconfig.json`/`src/a.ts`, and adding
`src/gen/b.ts`), Experiment 0113's `SnapshotMatchesDisk` skipped the exact `src/gen` query and
removed `src/gen` from the parent directory enumeration on both the captured and live sides.
Because `src/gen` did not exist at capture, no query inside it was recorded, so `b.ts` was
invisible and the idle host exited with `watch stopped snapshots=1`.

The counterexample was reproduced before changing source against the preserved candidate-prefix
binary (`TypeScriptCS.Watch.Core.dll` SHA-256
`CC4F4D64C44799C449134FFDBA8FA0449866EC0FC2FC81E9F75FB37D4E46A683`): **0/6 rounds** produced
snapshot 2; all six stopped at snapshot 1 with `outputAExists=false`, `outputBExists=false`, and
empty stderr.

Rejected approaches:

- Extending the 700 ms idle window or adding a fixed sleep only narrows the race and violates the
  task contract; the timeout was left unchanged.
- Dropping output suppression for every owned directory would make the normal self-emission of
  `src/gen` look like an input change and add a useless rebuild (or worse, invite a write loop).
- Periodic polling of the project tree was not added for persistent `idleExitMs=0` watch.

## Fix

`tools/Watch/Program.cs`:

- Owned output paths remain exempt only while quiescent. `IsQuiescentOwnedOutput` recursively
  checks an existing owned output directory: every descendant must itself be a current-generation
  owned output. Any non-owned file/directory invalidates the observation; reparse points and
  repeated visited directories fail closed to prevent symlink/junction loops.
- `CollectUnignoredEntries` filters an owned directory from live enumerations only after that
  quiescence check. Exact owned query paths use the same check before being skipped.
- A per-check directory-state cache bounds repeated scans; captured files and the normal watcher
  event path are unchanged.

`tests/TypeScriptCS.Tests/WatchFollowupRegressionTests.cs` adds
`ProjectWatchers_SnapshotMatchesDisk_OwnedOutputDirectoryDoesNotHideNewInput`: after a real
`WatchEmitter` write, touching the exact owned `src/gen/a.js` still matches disk (no false
refresh), while adding non-owned `src/gen/b.ts` makes `SnapshotMatchesDisk` return false.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, shared compilation disabled): **0 warnings /
  0 errors**.
- New positive/negative regression passes; final Watch-core SHA-256
  `CEB28C56747884330C291A3994069B1C9A31304C5C6105F250C30390E49ED377`.
- Deterministic overlap counterexample probe (700 ms timeout unchanged): candidate-prefix **0/6**
  produced snapshot 2; final fixed **6/6** produced snapshot 2 with both `src/gen/a.js` and
  `src/gen/gen/b.js` written, exit 0, empty stderr.
- Retained Experiment 0113 root-change benefit probe: candidate-prefix **6/6** and final fixed
  **6/6** produced snapshot 2 for the `main.ts/generated` recovery path.
- Original directed Watch cohort plus the new regression: **44/44** (`directed-final.trx`).
- Complete `tools/Watch/test-watch-smoke.ps1`: **WATCH_SMOKE_PASS**,
  `snapshots2500=4 snapshots100k=2 peakGrowthMiB=15.4 workingSetGrowthMiB=15.4`; both burst
  counts remain within the script's bounded 2..24 coalescing range.
- No full xUnit run, commit, push, release, version, deployment, network, profiling, cleanup, or
  formal performance claim was made.

## Evidence map

All new evidence is under `artifacts/night/raceB/`; inputs, outputs, and `candidate-prefix`
baseline build are separated. Prior `artifacts/night/watchRace/` evidence was left untouched.

- Preserved pre-fix candidate build: `baselines/candidate-prefix-CC4F4D64/`.
- Probes: `harness/overlap-rebind-probe.ps1`, `harness/root-rebind-probe.ps1`;
  `inputs/overlap-rebind-{candidate-prefix,fixed}/formal-1/` (plus `fixed/formal-2/`),
  `inputs/root-rebind-{candidate-prefix,fixed}/formal-1/`.
- Counterexample summaries and per-round logs:
  `outputs/overlap-rebind-summary/candidate-prefix-formal-1.jsonl`,
  `outputs/overlap-rebind-summary/fixed-formal-2.jsonl`, and matching
  `outputs/overlap-rebind-{candidate-prefix,fixed}/` logs.
- Retained-benefit summaries: `outputs/root-rebind-summary/*.jsonl` and
  `outputs/root-rebind-{candidate-prefix,fixed}/` logs.
- TRX: `outputs/new-unit-smoke/new-unit-smoke.trx`,
  `outputs/directed-final/directed-final.trx`.
- Complete smoke log: `outputs/watch-smoke/smoke-1.log`.

## Remaining boundaries

- Persistent watch (`idleExitMs=0`) still relies on native FileSystemWatcher notifications after
  startup/coverage revalidation; the forced mid-run handle-loss model is recovered at the idle
  boundary when idle exit is enabled.
- Windows host only; the full integration correctness gate remains for the integrator. Changes
  remain uncommitted in `n31-watchRace`.


