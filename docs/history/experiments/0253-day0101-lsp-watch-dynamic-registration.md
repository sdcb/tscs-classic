# Experiment 0253: day0101 LSP-WATCH dynamic watched-file registration and default refresh

> Integration provenance (2027-01-01): migrated from the `j03-host` uncommitted final change; originally Experiment 0249 on that branch, renumbered to 0253 to resolve the cross-branch history collision. Combined integration is Experiment 0255.

- Date: 2027-01-01 (Asia/Shanghai), tscs holiday sprint / `j03-host`.
- Status: **Accepted targeted host fix.** Based on `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`.
  Product and regression-test changes are confined to `tools/Lsp/LspServer.cs`,
  `tests/TypeScriptCS.Tests/LspIncrementalDiagnosticsTests.cs`, and
  `tests/TypeScriptCS.Tests/LspProtocolRegressionTests.cs`. No commit, push, tag,
  version change, AOT, full-suite run, frozen-corpus run, or performance sample was made.
- Scope: implement LSP watched-file dynamic registration when declared by the client,
  strict JSON-RPC response routing/lifecycle handling, and dependency refresh in both
  default and incremental LSP modes while preserving open overlays and the existing
  workspace/known-input path filter. LSP references and other query semantics were not changed.
- Provenance: implementation was authored in this repository. Read-only oracle checks
  confirmed pinned `typescript-go` commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
  uses capability-driven dynamic `client/registerCapability` requests and that the LSP
  `UnregistrationParams` JSON field is spelled `unregisterations`.

## Accepted implementation

- `tools/Lsp/LspServer.cs`: parse the client declaration
  `capabilities.workspace.didChangeWatchedFiles.dynamicRegistration`. Only when true, and
  only after the `initialized` notification, send `client/registerCapability` for
  `workspace/didChangeWatchedFiles`.
- Registration scope is limited to client-declared workspace roots and the existing
  `RelevantWatchedFileExtensions` filter (`.js/.jsx/.mjs/.cjs/.ts/.tsx/.mts/.cts/.json`),
  each as a `RelativePattern` under that root with watch kind `7` (create/change/delete).
  No `**/*` watcher, undeclared directory, or server-side recursive scan was added.
- `workspace/didChangeWorkspaceFolders` updates the registration when the normalized root
  set changes: send `client/unregisterCapability` for the prior registration id, then a
  new `client/registerCapability` for the current roots only. Empty roots send no register.
- Added pending server-request tracking with distinct request ids. Method-less JSON-RPC
  messages with an id are routed as client responses before lifecycle checks: matching
  success/error responses are consumed, error details are logged, malformed or unknown
  responses are ignored without emitting an error response, and late responses during
  shutdown cannot become `-32600 Invalid Request` echoes. A rejected registration error
  response clears the locally assumed active registration so a later root update registers
  fresh instead of unregistering a nonexistent id.
- `HandleDidChangeWatchedFiles` no longer exits when `_incrementalDiagnostics` is false.
  Both default and opt-in modes filter relevant paths, then schedule the existing session
  with `refreshFromDisk: true`; open overlays remain authoritative and deletion/recreation
  use the existing refresh/rebuild machinery.
- Pending outbound requests and registration state are cleared at RunAsync cleanup.

## Permanent real-stdio regressions

Five new methods expand to six executed cases in `LspIncrementalDiagnosticsTests`:

1. `RealStdioProtocol_DynamicWatchedFilesRefreshDependenciesRespectingOverlayAndRebuild`
   (default and `--incremental`): verifies registration shape, TS2322 on a disk dependency
   change, open-model overlay precedence during watched refresh, overlay close revealing
   disk TS2322, delete -> TS2307, recreate -> TS2322, rapid bad/good watched notifications
   settling to the fresh hover/diagnostics state, clean exit 0.
2. `RealStdioProtocol_DynamicWatchedFilesRegistrationConsumesErrorAndUnknownResponses`:
   no request before `initialized`; one registration after it; duplicate `initialized` does
   not duplicate registration; error response for the registration and an unknown response
   are consumed without server error frames; stderr records the matched registration error,
   and a following workspace-root replacement sends a fresh register directly instead of
   unregistering the failed id.
3. `RealStdioProtocol_DynamicWatchedFilesRegistrationRequiresDeclaredCapability`: false
   capability plus workspace-folder change emits no registration request.
4. `RealStdioProtocol_DynamicWatchedFilesRegistrationTracksWorkspaceFolderChanges`:
   verifies old-id unregister and new-root-only re-register.
5. `RealStdioProtocol_DynamicWatchedFilesPendingRegistrationDoesNotBlockShutdown`: shutdown
   succeeds with an unresolved registration request and a late error response during
   `ShutdownRequested` is consumed without an error frame.

`LspProtocolRegressionTests` now also asserts `_pendingServerRequests` is cleared after
RunAsync returns. The real-stdio helper gained server-request capture, consumption, and
response sending without changing existing test expectations.

## Verification

- Offline serial Release build of `tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj`
  with local package cache only, `-m:1 -nr:false -p:UseSharedCompilation=false`:
  **0 warnings, 0 errors**.
- New dynamic-watched-files filter: **6/6 passed**, 0 failed, 0 skipped.
- Targeted LSP cohort (`LspProtocolRegressionTests`, `LspIncrementalDiagnosticsTests`,
  `LspSnapshotConsistencyRegressionTests`, `LspIncrementalTextSyncTests`):
  **40/40 passed**, 0 failed, 0 skipped. XUnit TRX under ignored
  `artifacts/jan/lsp/results/lsp-watch-targeted.trx`, SHA-256
  `8D335AB720346ED69F1EEF25286FDEB6F3BCF86FE6614237EF2C9F38910AB160`.
- Existing `tools/Lsp/test-lsp-smoke.ps1 -Configuration Release -NoBuild` using the new
  Release `tscs-lsp.dll`: all eight printed smoke groups PASS (overlay/diagnostics,
  lifecycle, hover/query/cancel, EOF/framing, close/reopen, duplicate ids).
- `git diff --check`: clean.

## Rejected alternatives and retained attempts

- Rejected: sending registration before `initialized`, sending it for missing/false
  `dynamicRegistration`, or sending it again on duplicate `initialized`.
- Rejected: routing every method-less frame through the request error path. That treats a
  client's error/result response as an invalid request and emits `-32600` back to a
  response; responses are now consumed/ignored separately and before lifecycle rejection.
- Rejected: registering `**/*` or undeclared/external paths. This would widen the watched
  security boundary; only declared workspace roots and the existing relevant extensions are
  registered. Explicit notifications for existing known external inputs keep the old filter.
- Rejected for this round: an in-process watcher fallback when a client does not declare
  dynamic registration. Such clients receive no registration request and are not claimed to
  auto-refresh from disk, though explicit `workspace/didChangeWatchedFiles` notifications
  are accepted in both modes.
- Initial new-test fixture imported `./leaf` while the fixture file was `model.ts`, so the
  clean baseline correctly produced TS2307 and timed out waiting for zero diagnostics. The
  fixture import was corrected to `./model`; no product behavior or expectation was relaxed.

## Boundaries

- Dynamic registration is bounded to the initial declared workspace roots and later
  explicit `workspace/didChangeWorkspaceFolders` updates; no native watcher fallback and no
  recursive file scanning were added.
- Full xUnit, AOT, blind105, official949, TypeNeg, Vue/Hono, 1,104-artifact freeze, and all
  other frozen gates were intentionally not rerun under this task's limits. Existing frozen
  acceptance numbers remain unchanged and this record makes no performance claim.
- Evidence generated during this task stays under ignored `artifacts/jan/lsp/`; inputs,
  baselines, and candidate build outputs remain separate.
