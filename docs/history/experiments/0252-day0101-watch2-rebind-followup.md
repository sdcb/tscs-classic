# Experiment 0252: day0101 watch2 rapid external-config rebind follow-up

> Integration provenance (2027-01-01): migrated from the `j03-watch` uncommitted final change; originally Experiment 0250 on that branch, renumbered to 0252 to resolve the cross-branch history collision. Combined integration is Experiment 0255.

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-watch` watch2 follow-up.
- Status: **Accepted uncommitted follow-up** on Experiment 0251 and base HEAD
  `8500b3e`. It fixes the independently reviewed HOLD: after an external watched
  directory was replaced and one snapshot refreshed, the watcher table reused the
  retired handle and missed subsequent edits to the replacement directory's config.
  No commit, push, tag, release, version, configuration, network, subagent, goal,
  cross-thread, AOT, full xUnit, or performance work was performed. No performance
  claim is made.
- Provenance: pinned oracle commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` were untouched
  and not invoked. Experiment 0251 and all prior evidence were retained; new baseline,
  candidate, inputs, harness, and outputs are isolated under `artifacts/jan/watch2/`.

## Independent-review counterexample confirmed

- Preserved prefix: Experiment 0251 final binaries under
  `artifacts/jan/watch2/baselines/candidate-watch1/` (`tscs.dll` SHA-256
  `BB9B8886453934368A79E4676BFFFE707F442294B44B02920EB8F4CD75A2824E`,
  `TypeScriptCS.Watch.Core.dll`
  `1E789E926FBEF01B699C7C1ECB7DCAF4FF871C899B244AA93D8AF1711A0966FD`,
  `tscs-watch.dll`
  `C3C33789C6B295F3D693C144CBE1B06CDD7F85B2BF3D74EB0C5CD4758BE9EDF6`).
- Probe sequence (`artifacts/jan/watch2/harness/rebind-followup-probe.ps1`):
  start with external `shared/base.json` selecting `strict: false` (snapshot 1);
  immediately move `shared` to `shared-moved`, recreate `shared`, and write
  `strict: true`; confirm snapshot 2 reports TS2322; then edit only the replacement
  `shared/base.json` to `strict: false` and wait for snapshot 3.
- Prefix result: both CLI and standalone hosts produced snapshot 2, then stayed at
  `snapshots=2` for the full 4 s follow-up window with empty stderr. Evidence:
  `artifacts/jan/watch2/outputs/rebind-followup/prefix-cli-1/summary.json` (SHA-256
  prefix `E7F42F2BA15121B1`) and `prefix-standalone-1/summary.json`
  (`A845ED2697069F0C`). The independent HOLD was valid.
- Root cause: the parent identity guard from Experiment 0251 enqueued the replacement
  refresh, but `RebuildExternalWatchers` saw the same directory key and unchanged leaf
  filter and reused the non-invalidated watcher whose native handle still followed
  `shared-moved`. Snapshot 2 read the new config correctly, but the new `shared` had no
  child watcher; the old integration test then edited project source, which masked the
  missing external watcher.

## Accepted fix and permanent positive/negative tests

- `tools/Watch/Program.cs`: created/deleted/renamed external watcher events now call
  `InvalidateExternalWatchersAtPath` for the affected full/old paths synchronously
  before enqueueing the refresh. `RebuildExternalWatchers` treats an invalidated entry
  as retired: it removes and disposes the old handle, then creates a fresh watcher for
  the current directory. Access to the external watcher table, cleanup, and disposal is
  protected by a private gate. No periodic polling or broad watcher recreation was
  added.
- `WatchFollowupRegressionTests.ProjectWatchers_Reconcile_DetectsExternalConfigDirectoryReplacement`
  now keeps the unrelated-sibling negative control, waits for rename and replacement
  events, reconciles the replacement snapshot, drains pending notifications, and then
  asserts that editing the new `shared/base.json` enqueues a change. A reused stale
  handle fails this final assertion.
- `CliWatchIntegrationTests.WatchExternalExtendedConfig_DetectsDirectoryReplacementAndKeepsWatching`
  now edits the new external config after replacement and requires snapshot 5
  (`exit=0 diagnostics=0`), then performs the source edit as snapshot 6 and asserts six
  snapshots with empty stderr. This locks both the rapid replacement window and continued
  monitoring of the replacement directory.
- The two updated target tests pass after the fix (**2/2**); fixed probes on both hosts
  report `replacementSnapshot=true`, `followupExternalEdit=true`, and 3 snapshots.

## Rejected hypotheses and scope control

- Treating the prior snapshot-4 success as proof that the replacement was monitored was
  rejected by the preserved-prefix probe above: it produced snapshot 2 but failed the
  follow-up external edit. The source-only final edit in the old test was insufficient
  evidence and was replaced with the external-edit assertion.
- Recreating every external watcher on every reconcile was rejected without code change
  as an overbroad design: it would discard healthy handles and widen event gaps for
  unrelated external changes. Invalidation is limited to paths whose identity events
  actually occurred.
- Experiment 0251's rejected dependency/package/emit probes and the Windows ancestor-lock
  finding remain unchanged; this follow-up does not alter emit output retention or
  expand watcher coverage beyond the existing parent identity guard.

## Verification and evidence map

- Offline single-node Release build with `-m:1 -nr:false` and shared compilation disabled:
  **0 warnings / 0 errors**.
- Final fixed binaries: `tscs.dll` SHA-256
  `47BAEC1D13C60AA209D01800A02285902019C4722D2494E21D9CAA6619669847`,
  `TypeScriptCS.Watch.Core.dll`
  `CA19755347EA81A22336BB48B6E7D73163E0E20410AB82C56443BE9577CDB1A6`,
  `tscs-watch.dll`
  `BC76517379665D64537781A62EE8105AE64D739271481AFB413570F415541BA9`.
- Fixed probe summaries: `artifacts/jan/watch2/outputs/rebind-followup/fixed-cli-1/summary.json`
  (`04F602E3D941BDA5`) and `fixed-standalone-1/summary.json` (`A2574BC02B9496CE`),
  both with 3 snapshots and empty stderr.
- Directed six-class Watch cohort: **48/48 passed, 0 failed, 0 skipped**. TRX:
  `artifacts/jan/watch2/outputs/tests/final-1/watch-cohort-final.trx`, SHA-256
  `084195F3D34DFE4FB955DB2F7DCBD711429920DAF7CBAC78408ADB86A9DEF5D4`.
- The harness is `artifacts/jan/watch2/harness/rebind-followup-probe.ps1`; isolated
  inputs, baseline, fixed summaries, and logs stay under `artifacts/jan/watch2/`.

## Boundaries

- Verification is the two target regressions plus the directed Watch cohort only; full
  xUnit, AOT, oracle sweeps, and performance sampling were not run.
- The existing idle-only root-watcher loss boundary and Windows native watcher semantics
  are unchanged. Raw generated logs retain host-local paths and are not quoted here.
