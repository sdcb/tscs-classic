# Experiment 0149: day1231 lspNext overlay-only captured-base reuse

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted narrow LSP-host optimization integrated** from the read-only
  `d31-lspNext` uncommitted delta at base `72f6fe787ae566251707f9b1b1e8b2cb8f143c2a`
  (`v0.5.0` preview). Tool and test match that sibling byte-for-byte; this record is
  renumbered from the sibling's conflicting 0147. Combined validation is in Experiment 0150.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Prior records read:
  Experiments 0129 and 0145 plus the read-only latency3 evidence.
- No version, tag, release, deployment, network, subagent, goal or cross-thread change; no
  checkpoint or performance claim beyond deterministic compiler-callback/snapshot-layer counts.

## Problem and change

The incremental branch of `tools/Lsp/ProjectSession.cs` received the request's overlay and
force-create state but always called `UpdateForDiagnosticsAsync(..., refreshFromDisk: true)`.
Every `didChange` overlay update therefore bypassed the session's immutable captured file-system
base and re-captured config and uncut files from physical disk even though `didClose` and
`workspace/didChangeWatchedFiles` already carry an explicit refresh flag.

- Pass the effective `refreshFromDisk` (`request.RefreshFromDisk || _refreshFromDiskRequired`,
  preserving the sticky close/watcher obligation across supersession) into
  `CreateIncrementalOutcomeAsync` and forward it to
  `IncrementalSemanticSession.UpdateForDiagnosticsAsync`.
- Overlay-only edits layer over the same session's previous-generation captured base; explicit
  close/watch refreshes and force-create paths still read disk.
- No snapshot, syntax, binder, checker, query index or analysis object is shared across sessions
  or generations; bind/check/query callbacks remain fresh and the generation guard is intact.
- `tests/TypeScriptCS.Tests/HostSyntaxReuseTests.cs`: add
  `LspProjectSession_OverlayUpdatesReuseCapturedBaseWithCallbacksIsolationAndCancellation`, using
  real compiler checkpoints and asserting cold/warm parity, repeated-completion zero compiler
  callbacks, captured-base behavior after physical mutation, explicit watched-files refresh,
  second-session isolation, semantic-checkpoint cancellation with supersession, and old
  snapshot/analysis stability. The existing incremental diagnostic test now passes
  `refreshFromDisk: true` on the external disk write, matching the real watcher boundary rather
  than relying on the removed implicit refresh bug.

## Rejected/intermediate iterations retained

- The first new Fact used a two-module single weak component; a warm valid overlay correctly
  returned `FullRebuild` instead of `Incremental`, so the Fact was rejected until an unrelated
  standalone module made the partial plan observable. The passing revision adds
  `src/standalone.ts` and expects two checked plus one skipped module.
- The first targeted cohort failed 26/27 because the existing incremental diagnostic test
  mutated a physical file without `refreshFromDisk: true` and observed `NoChanges`. The retained
  failing TRX files in the sibling's `artifacts/night/lspNext/outputs/trx/` are
  `lsp-next-targeted.trx` and `existing-incremental-fail-recheck.trx`; the test was corrected
  to model the watcher refresh boundary, not relaxed. The final sibling cohort passed 27/27.
- Probe v1 lacked the explicit cancellation result-null field; probe v2 adds it and is the
  accepted candidate evidence. Pre-fix baseline JSON was never modified.

## Deterministic evidence

The sibling kept immutable fixture/probe inputs, pre-fix baselines, candidate outputs and
comparison/TRX logs separated under `artifacts/night/lspNext/`; its comparison report passed
27/27 checks.

| Observation | Pre-fix baseline | Candidate |
| --- | ---: | ---: |
| Overlay edit+completion new snapshot layer (`files/exists/dirs/fileEnums/dirEnums`) | `2/2/13/1/12` (30) | `0/0/0/0/0` (0) |
| Overlay completion labels | `active,id,name,nickname` | `active,id,name` |
| Overlay compiler checkpoint callbacks | 48 | 48 (`BundledLibraryLoad=7`, `ModuleBind=28`, `ModuleGraph=8`, `SemanticCheckEntry=3`, `TopLevelStatements=2`) |
| Repeated completion added checkpoints / publish callbacks | 0 / 0 | 0 / 0; `completedQueriesDelta=1`, compile sequence unchanged |
| Forced watched-files refresh layer / checkpoints | 30 / 92 | 30 / 92; sees disk `nickname` |
| Cancellation supersede+recover layer / checkpoints | 30 / 92 | 0 / 92; superseded query result `null`, final diagnostics version 5, one publish callback |
| Isolation | distinct sessions/owners | distinct sessions/owners (1 vs 2), main diagnostic version unchanged |
| Cold open layer / checkpoints | 30 / 494 | 30 / 494 |

These are deterministic JSON-RPC notification, real compiler-checkpoint, completion-label and
snapshot-layer counts. No elapsed-time sample or speedup claim is made.

## Integration verification in this tree

- Exact migration hashes: `tools/Lsp/ProjectSession.cs` SHA-256
  `DC2A74FE42A49D1318F507355BC206C540AD72E9818C45D21618F90E759A2469`; changed test SHA-256
  `4CC3227C81A2A602334366AD00F30B1684405C84A8033C78EDCFE619F5524117` (both equal to the
  read-only sibling).
- Offline single-node Release builds (`-m:1 -nr:false -p:UseSharedCompilation=false`) passed
  with 0 warnings / 0 errors for the test project and LSP tool.
- Targeted xUnit cohort `HostSyntaxReuseTests` + `ProjectAnalysisCancellationRegressionTests` +
  `LspSnapshotConsistencyRegressionTests`: **27/27** PASS, including the new overlay/captured-base
  Fact and existing watcher/cancellation Facts; TRX SHA-256
  `E86D4D6CBD20ABCBC01EE47FF4E0E772246C24911587A908284328E9D7951B97`.
- Real stdio `LspIncrementalDiagnosticsTests`: **10/10** PASS, including
  `RealStdioProtocol_IncrementalModeRefreshesExternalImportedInputOnWatchedFileNotification`
  for both project-directory and non-project-directory root URIs and real cancellation/rename/
  completion recovery; TRX SHA-256
  `68D853A670B627666A9A43EAEBE5C3DAF7F180D0024E215A837C2617C3477B2A`.
- This tree's outputs are under `artifacts/night/day1/runs/t-lsp/`, separated from
  `artifacts/night/day1/inputs/` and baseline `artifacts/night/anchor/runs/a0/`. Original probe
  evidence remains read-only in the sibling's `artifacts/night/lspNext/`.
- Core compiler, checker, emitter, CLI, Watch.Core and output artifact paths are unchanged by
  this item; combined R6/922 artifact comparison is recorded in Experiment 0150.

## Remaining

Each incremental update still performs `ProjectLoader.Load` and `CaptureProjectGraph`; unchanged
bytes are served from the same-session captured base and syntax reuse, but config/front-end
discovery, graph capture and candidate compilation callbacks remain. Cross-generation semantic
reuse, further project-load caching and formal performance measurement remain open. Legacy
Vue/Hono diagnostic residuals and prior rejected routes are unchanged. Full combined evidence
is in Experiment 0150.
