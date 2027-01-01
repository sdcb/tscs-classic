# Experiment 0254: day0101 LSP-WATCH review counterexamples and hardening

> Integration provenance (2027-01-01): migrated from the `j03-host` uncommitted final change; originally Experiment 0250 on that branch, renumbered to 0254 to resolve the cross-branch history collision. Combined integration is Experiment 0255.

- Date: 2027-01-01 (Asia/Shanghai), tscs holiday sprint / `j03-host`.
- Status: **Accepted targeted hardening of the Experiment 0253 candidate.** The prior
  0253 record and its evidence are retained unchanged. This follow-up changes only
  `tools/Lsp/LspServer.cs`, the two owned LSP regression files, this record, and the
  documentation index. No commit, push, tag, version change, AOT, full-suite run,
  frozen-corpus run, or performance sample was performed.
- Provenance pins checked read-only: base HEAD
  `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`; fixed Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen
  rc6-g2 baseline `tscs.exe` SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  Pre-fix candidate `tscs-lsp.dll` SHA-256 was
  `9436233B3C1E7568B13D5AA365B27FCAF3DB6C0EB810281AC0A31E7EF8302601`; the fixed
  candidate is `D9B3E210F18038088EDEBF57C1539BB535E1DC305DAD31C63846DC217C317FF5`.

## Independent review outcome

The prior independent review was correct on all three direct counterexamples. They were
reproduced against the actual pre-fix Release LSP process before any code change; none was
a static false positive or an accepted old boundary.

| Counterexample | Actual pre-fix candidate result | Actual post-fix candidate result |
|---|---|---|
| Matching pending registration, client sends `error: "boom"` or `error: []` | Process exits with `InvalidOperationException` from indexing the non-object `JsonNode`; hover connection reaches EOF | Process remains alive, consumes the malformed response, logs `Ignoring malformed JSON-RPC error response`, answers hover, exits 0 |
| Initialize with an existing file URI as `rootUri` and declare dynamic capability | Registers nine recursive globs with the file's parent directory as `baseUri`, watching undeclared siblings | No registration at all for the file root; declaring a real directory later registers only that directory |
| `workspace/didChangeWorkspaceFolders` arrives after initialize response but before `initialized` | Sends `client/registerCapability` immediately before `initialized` | Sends nothing before `initialized`; after `initialized` registers the current first + second directory roots once |

Raw candidate evidence (ignored): `artifacts/jan/lsp2/run-candidate-pre-fix-r2/summary.json`
SHA-256 `75CA81EF1ABB8BC900EF171AF80F75EA95790DE99B41C6B02C31A5CBC554D118` and
`artifacts/jan/lsp2/run-candidate-post-fix/summary.json` SHA-256
`C16EBB65B46F429E431C696BAFBD05354DC57D038CC771457A929DB522B1757B`.
The fixed Go probe (`run-go-oracle-r4/summary.json`, SHA-256
`12930505EBF2BB1D91359A25E116DA5636B69BD85ABD457166C36B0E43B68EA0`) was retained
as read-only reference only: its registration cadence differs (configuration registration
first and project watchers after document load), and pinned Go reports
`workspace/didChangeWorkspaceFolders` as unknown, so it was not used to accept or reject these
tree-specific watch registrations. The three defects are directly established by the actual
candidate before/after runs and the LSP lifecycle/security contract.

## Fixes

- `HandleClientResponse` now requires the matched `error` value to be a `JsonObject` before
  reading `code`/`message`. Non-object error values, null, missing both fields, or both
  fields together are consumed as malformed responses, logged, and clear the rejected
  registration state without crashing or emitting a response to a response.
- Added a dedicated `_initializedNotificationReceived` gate set only by the `initialized`
  notification and reset at initialization/cleanup. Workspace-folder changes before that
  notification update the remembered roots but do not register; the first `initialized`
  registration uses the then-current roots.
- `GetDynamicWatchRoots` skips existing file roots instead of replacing them with
  `Path.GetDirectoryName`. Directory roots keep the existing root/extension-bounded
  registration; no parent promotion, `**/*`, external path, or server-side watcher fallback
  was added.

## Permanent tests and verification

- Existing 0253 real-stdio tests are retained: five methods / six cases covering default
  and `--incremental`, overlay, delete/recreate, rapid refresh, capability gating, workspace
  folder updates, error/unknown responses, and pending shutdown.
- Added one five-case `[Theory]` for malformed matched responses (`error` string, array,
  number, null, missing fields) and two real-stdio facts for file-root non-promotion and
  pre-`initialized` workspace-change gating. The dynamic-watched-files filter now executes
  **13/13 passed**, 0 failed, 0 skipped.
- Targeted LSP cohort (`LspProtocolRegressionTests`, `LspIncrementalDiagnosticsTests`,
  `LspSnapshotConsistencyRegressionTests`, `LspIncrementalTextSyncTests`): **47/47 passed**,
  0 failed, 0 skipped. TRX under ignored `artifacts/jan/lsp2/results/lsp2-targeted.trx`,
  SHA-256 `57A9FA0F07B00779D2B5BB218FA3EB1BB592C1EFC3A3A6A7AF076B3AA66C4197`.
- Offline single-node Release build with local package cache only and
  `-m:1 -nr:false -p:UseSharedCompilation=false`: **0 warnings, 0 errors**.
- Release LSP smoke (`tools/Lsp/test-lsp-smoke.ps1 -NoBuild`): all eight printed groups PASS.
- `git diff --check`: clean.

## Rejected alternatives and retained harness corrections

- Rejected: promoting an existing file `rootUri` to its parent directory. A file root is
  skipped for registration; only explicitly declared directory roots are watched.
- Rejected: using `_lifecycleState == Initialized` as proof that the `initialized`
  notification arrived. A separate notification flag is required because the lifecycle
  state advances when the initialize response is sent.
- Rejected: assuming any present `error` member is an object or replying `-32600` to a
  response. Response frames are consumed separately; malformed error shapes are logged and
  never indexed as objects.
- Retained harness corrections (not product failures): probe r1 was superseded by r2 after
  making the pre/post-`initialized` message window explicit; Go probe r3 omitted
  `initializationOptions` and panicked before exercising the target behavior, corrected in
  r4. Previous evidence directories remain untouched.
- No changes were made to references, completion, hover, watch CLI, frozen baselines, or
  publication/version files. Broadening dynamic watchers to undeclared or external roots
  remains rejected.

## Boundaries

Full xUnit, AOT, blind105, official949, TypeNeg, Vue/Hono, 1,104-artifact freeze, and other
frozen gates were not rerun under this task's limits; their frozen acceptance numbers are
unchanged. No performance claim is made. All new generated evidence remains under ignored
`artifacts/jan/lsp2/`.
