# Experiment 0251: day0101 Watch external extended-config directory rebind

> Integration provenance (2027-01-01): migrated from the `j03-watch` uncommitted final change; originally Experiment 0249 on that branch, renumbered to 0251 to resolve the cross-branch history collision. Combined integration is Experiment 0255.

> Follow-up (2027-01-01): independent review confirmed a rapid-replacement watcher-handle
> reuse gap after the first refresh. Experiment 0251 is retained as the initial candidate
> record; Experiment 0252 records the reproduced counterexample and complete follow-up.

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-watch` sprint.
- Status: **Accepted uncommitted candidate** on base HEAD `8500b3e`. It fixes missed
  Watch refreshes after an external extended `tsconfig.json` directory is renamed and
  replaced, adds two permanent regression tests, and preserves the existing stale-output
  contract. No commit, push, tag, release, version, configuration, network, subagent,
  goal, cross-thread, AOT, full xUnit, or performance work was performed. No performance
  claim is made.
- Provenance: pinned behavioral oracle commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` were left
  untouched and were not invoked for this watch-only fix. All new inputs, baseline
  builds, harnesses, logs, and test evidence are isolated under `artifacts/jan/watch/`.

## Defect reproduced

- Input shape: a project whose `tsconfig.json` has `extends: "../shared/base.json"`,
  where `shared/` is outside the watched project root. The external config initially
  selects `strict: true` and produces one TS2322 in `project/src/main.ts`.
- Baseline procedure: wait for snapshot 1, move `shared/` to `shared-old/`, wait, then
  recreate `shared/base.json` with `strict: false`. The fixed host was expected to publish
  a change after the move (including TS5083 for the missing base config) and recover to
  exit 0 after recreation.
- Baseline result on the preserved pre-fix build: both CLI `--watch --noEmit` and the
  standalone watch host stayed at `snapshots=1` for the full 5 s observation window,
  produced no stderr, and never loaded the replacement config. Evidence:
  `artifacts/jan/watch/outputs/config-extends-rebind/prefix-cli-1/summary.json` (SHA-256
  prefix `159EAB9178DDA8D2`) and `prefix-standalone-1/summary.json` (`4E1099A61AD54B0C`).
- Control: editing the same external `base.json` in place did refresh the baseline
  (`snapshots=2`, diagnostics 1 to 0). This ruled out a general config-read or snapshot
  cache defect and isolated directory identity loss.
- Root cause: external config files were watched by a leaf-only `FileSystemWatcher` on
  `shared/` filtered to `base.json`. When the watched directory itself is renamed or
  replaced, the directory self-event does not match that leaf filter, the old handle
  follows the retired directory, and no watcher existed on `shared/`'s parent to notice
  recreation. Captured source-file directories already used `AnyChild`, and a separate
  external dependency-directory probe passed on baseline.

## Accepted fix and permanent tests

- `tools/Watch/Program.cs`: added `AddDirectoryIdentitySubscription` and call it for
  external watched directories and captured-file parents. When that directory's parent is
  outside the project root, the parent gets a leaf subscription for the watched
  directory's own name. Rename/delete/recreate now enqueues a refresh; the missing config
  query then re-resolves to a parent missing probe and recovers when recreated.
- The fix lives in the shared Watch engine, so both official CLI `--watch` and standalone
  `tscs-watch` receive it. It does not alter emit planning, stale-output retention, root
  validation, incremental modes, or CLI option contracts.
- `tests/TypeScriptCS.Tests/WatchFollowupRegressionTests.cs`:
  `ProjectWatchers_Reconcile_DetectsExternalConfigDirectoryReplacement` asserts the
  negative control (an unrelated sibling file does not enqueue) and the positive
  directory-rename enqueue.
- `tests/TypeScriptCS.Tests/CliWatchIntegrationTests.cs`:
  `WatchExternalExtendedConfig_DetectsDirectoryReplacementAndKeepsWatching` covers
  in-place external config edits (snapshots 2 and 3), external directory replacement
  (snapshot 4 TS2322), and a following source edit (snapshot 5 exit 0, empty stderr).
- Both new tests failed against the pre-fix source (the unit queue stayed at zero and the
  integration timed out waiting for snapshot 4) and pass after the fix.

## Empirical probes and rejected defect hypotheses

- `external-dir-rebind`: external dependency directory rename/recreate already yielded
  snapshots 2 and 3 on baseline, reporting TS2307 while absent and TS2322 for the new
  dependency type. Rejected as a defect; no source change was made.
- `package-json-change`: changing `node_modules/pkg/package.json` `types` from a numeric
  declaration to a string declaration refreshed on baseline and fixed hosts alike
  (snapshot 2 TS2322). Rejected as a defect; no source change was made.
- `dir-rename-emit`: standalone emit mode observed a source-directory rename and deletion,
  wrote `out/renamed/a.js`, exited 0, and kept stale old outputs byte-for-byte and
  timestamp-for-timestamp on both prefix and fixed builds. The existing retain-stale-output
  contract was deliberately left unchanged; rejected as a defect.
- `config-extends-edit`: in-place external config edits still refresh after the fix
  (snapshot 2 exit 0), confirming the parent guard does not replace leaf filtering or
  introduce duplicate snapshots.
- Ancestor-chain watcher expansion (rejected): guarding every external-directory ancestor
  up to the common ancestor with the project root was tried with a nested config path.
  On Windows, moving the open-watched directory's ancestor failed with an access-denied
  `IOException`; extra ancestor watchers only widen that lock footprint. The candidate was
  reverted to the single parent identity guard, which covers the reproducible watched
  directory replacement without changing Windows directory-rename semantics.

## Verification and evidence map

- Offline restore used an empty local package source; offline single-node Release build
  used `-m:1 -nr:false -p:UseSharedCompilation=false` with **0 warnings / 0 errors**.
- Permanent regression pair: **2/2 passed** after failing **0/2** on the pre-fix source.
- Directed Watch cohort (the six Watch test classes: SafeEmit, CliWatchIntegration,
  FollowupRegression, IncrementalMode, InternalInferenceRegression, ComponentCast):
  **48/48 passed, 0 failed, 0 skipped**. TRX:
  `artifacts/jan/watch/outputs/tests/final-2/watch-cohort-final.trx`, SHA-256
  `33CFBE9650BB10FACB11B5AE92F25CF4E9428901360BD9ADD852D18B658C7457`.
- Preserved pre-fix binaries: `artifacts/jan/watch/baselines/candidate-prefix/`;
  `TypeScriptCS.Watch.Core.dll` SHA-256
  `A9983477093757AB8056F665E6687965238814ED1807284731314EF406D29A25`,
  `tscs.dll` `47F31517AF35CF3245991462C92291E3086CD0C0E577134FA5652D6E3EAA6581`,
  `tscs-watch.dll` `2311835EDEA81566B2389BC557C49E9D2DD6EA196D55955AD4264A73D1B9D5FB`.
- Final fixed binaries: `TypeScriptCS.Watch.Core.dll` SHA-256
  `1E789E926FBEF01B699C7C1ECB7DCAF4FF871C899B244AA93D8AF1711A0966FD`,
  `tscs.dll` `BB9B8886453934368A79E4676BFFFE707F442294B44B02920EB8F4CD75A2824E`,
  `tscs-watch.dll` `C3C33789C6B295F3D693C144CBE1B06CDD7F85B2BF3D74EB0C5CD4758BE9EDF6`.
- Fixed rebind summaries: CLI `artifacts/jan/watch/outputs/config-extends-rebind/fixed-cli-1/summary.json`
  (`8690E2F95C26BB2F`, snapshots 3 with TS5083 then exit 0) and standalone
  `fixed-standalone-1/summary.json` (`9BF63BA92F7E377D`, snapshots 3). Directory
  rename/delete emit summary: `outputs/dir-rename-emit/fixed-1/summary.json`
  (`E126AC6804604072`, exit 0, stale bytes and stamps true).
- Harness: `artifacts/jan/watch/harness/watch-probe.ps1`. Inputs live under
  `artifacts/jan/watch/inputs/`, raw logs/summaries under `outputs/`, and baseline builds
  under `baselines/`; no old artifact was deleted or overwritten.

## Boundaries

- Verification is the directed Watch cohort only; the prohibited full xUnit gate, AOT,
  oracle sweeps, and performance sampling were not run.
- Raw generated logs retain host-local paths and are not quoted in this public record.
- The existing boundary that a lost root watcher is revalidated only at idle boundaries
  remains unchanged; this experiment covers external directory identity only.
