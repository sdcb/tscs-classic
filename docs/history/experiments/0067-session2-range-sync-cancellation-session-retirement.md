# Experiment 0067: session2 range sync, cooperative cancellation and session retirement

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `bc8bc58` (int8 final, Experiment 0066). Pinned behavioral oracle:
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; frozen
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only source: `../tscs-day-sessionpack-1230` cumulative uncommitted
  cancel1/retire1/retire2/sync1/session2 work based on `752fca6`. Thirteen non-overlapping
  modified/new files were migrated byte-identically with `apply_patch`; three overlapping
  files (`LspServer.cs`, `ProjectSession.cs`, `LspIncrementalDiagnosticsTests.cs`) were
  3-way merged against `752fca6`, preserving int8 incremental-local and WarmLab support per
  the sibling port manifest.
- Commits:
  - `c6f745e` `feat: add cooperative cancellation checkpoints across parse bind and analysis`
    (10 files, +826/-5).
  - `9fc3f51` `feat: add opt-in LSP range sync and session retirement lifecycle`
    (6 files, +2,003/-94).
  - `2aee38f` `fix: preserve syntax cache when early module graph checkpoints fire`
    (1 file, -2) after the first full round exposed a cache-pruning regression.
- Status: **Accepted after fix**. No test was weakened or removed. Sibling experiment
  numbering was not copied; this record is our 0067 entry.

## Real modes and preserved behavior

- **Default LSP remains Full sync:** `tscs-lsp` without flags still advertises
  `textDocumentSync = 1`; the existing full-document `didChange` path and all default
  behaviors are unchanged.
- **Range sync in both opt-in incremental modes:** both `tscs-lsp --incremental` and
  `tscs-lsp --incremental-local` advertise `textDocumentSync = 2` and accept sequential
  LSP content changes (ranged edits and whole-document replacements) through
  `TextDocumentChangeApplier`, with UTF-16 positions, CRLF/lone-CR line mapping, surrogate
  rounding, advisory `rangeLength`, monotonic versions and atomic rejection of malformed
  changes.
- **Preserved int8 modes:** `--incremental` and `--incremental-local` remain mutually
  exclusive; `_enableExperimentalLocalReuse`, local telemetry markers, graph-only query
  projection, completion/signatureHelp/cross-file rename, external watched-input refresh
  and WarmLab `--incremental-local` plumbing all remain intact. Watch and CLI defaults were
  not changed.

## Integrated implementation

- **Cooperative cancellation:** `ModuleGraph`, `Parser` (every 64 statements),
  `ModuleLinkContext`/`ModuleBinder` binding phases, `BundledLibraryCatalog`/loader and
  `ProjectAnalysis` query-index construction now observe ambient cancellation checkpoints.
  `ProjectAnalysis` installs its token in `CompilationFileSystem.Use` and passes it to the
  background worker and `SemanticQueryRecorder.BuildIndex`, restoring outer scopes on
  cancellation or failure. `ModuleGraph` parallel parsing receives the ambient token and
  rethrows `OperationCanceledException` correctly.
- **Session retirement and weak-reference release:** `ProjectSession` gains terminal
  retirement (`RetireAfterCompile` sets stopping state), `TryRequestCompile`, `IsStopping`,
  `KnownPaths`, safe exit callback and `_onExited` cleanup. `LspServer` serializes session
  creation/removal under `_sessionGate`, checks stopping sessions, retries reopen on a fresh
  session, removes retired sessions from `_activeSessions`/`_allSessions` and prunes stale
  document URI mappings so closed sessions/documents can be collected while other sessions
  remain live.
- **External watched input / retire2 preservation:** `IsRelevantWatchedFile` keeps the
  known-input check with pinned-Go relevant watched extensions
  (`.js/.jsx/.mjs/.cjs/.ts/.tsx/.mts/.cts/.json`) before the first snapshot, while
  irrelevant extensions do not schedule a refresh; external imported inputs still refresh
  with `refreshFromDisk: true`.
- **Range sync:** `TextDocumentChangeApplier` implements sequential LSP change events
  translated from pinned Go line-map/overlay semantics; `HandleIncrementalDidChange` is used
  for both opt-in modes while default mode retains its Full path. The new tests cover
  multi-change coordinates, UTF-16/CRLF, surrogate boundaries, malformed atomic rejection,
  stale versions, diagnostics and multi-document state.
- **Cache/cancellation interaction fix:** the first complete round failed because two
  early `ModuleGraph` checkpoints fired before syntax-cache lookup, so a failed generation
  touched no entries and pruned the reusable cache. `2aee38f` removes those two premature
  checks while retaining pre-cancel token checks in file reads and post-parse/loop/bind
  checkpoints. The existing cache-retention test and heavy parse cancellation tests pass
  unchanged.

## Verification

- Offline single-node Release builds (`-m:1 -nr:false`): solution **0/0** (53.22 s),
  observer **0/0** (1.89 s), WarmLab **0/0** (1.81 s); post-fix test build **0/0**
  (57.55 s).
- Combined targeted xUnit cohort: **133/133** passed on final code, covering:
  ProjectAnalysisCancellation (5), BundledLibraryIndexCache (8), LspProtocol (6),
  LspSnapshotConsistency (13), LspIncrementalDiagnostics (9), LspIncrementalTextSync (4),
  HostSyntaxReuse (6), ProjectAnalysisCoreQuery (21), int8 LocalReuse Core (21),
  SemanticIncrementalSession (12), WatchIncrementalMode (6), WatchSafeEmit (11),
  ProjectAnalysisLifecycle (8), ProjectAnalysisQuery (3).
- Real cancellation/cache cohort after the fix: **29/29**, including parse/bind cancellation,
  heavy `didChange` cancellation, pre-canceled analysis, observer-exception cache retention
  and weak-reference retirement tests.
- Real LSP stdio tests verify both full-document and range-edit cancellation of an in-flight
  cross-file rename, external watched-input refresh, default-mode Full sync, range-sync
  UTF-16/CRLF/atomic-version/multi-document behavior, and incremental-local preservation.
- Observer cold differentials (final code, fresh roots):
  - semantic-local 320-step: **7 scenarios / 351 generations / 2,842/2,842 assertions**
    passed (long sequence 321 generations/2,574 assertions, skip 2,624/check 1,900/
    fallbacks 104).
  - existing semantic 320-step: **6 scenarios / 345 generations / 2,787/2,787 assertions**
    passed (skip 1,015/check 2,814/fallbacks 170).
  - default syntax validate 56-step: **7 scenarios / 79 generations / 589/589 assertions**
    passed.
- WarmLab (final code): self-test **11/11**, conflicting flags exit 2 without a run,
  `int9-final-warmlab-3p1-inc` and `int9-final-warmlab-3p1-local` both **PASS** with
  `--rounds 3 --warmup-rounds 1 --server-order go-first`: one PID/server for 4/4 rounds,
  4/4 health checks, 0 critical / 38 informational differences, 0 errors/timeouts,
  timeout-guard PASS; both tscs and Go negotiate syncKind 2/incremental with 40 incremental
  `didChange`s each. tscs uses push diagnostics (86 pushes/0 pulls) vs Go pull (2/86).
- Original LSP smoke **8/8 groups**, completion **23** checks and signatureHelp **20**
  checks passed.

## Failed round and retained fix evidence

- First round `artifacts/day/int9/runs/round-int9` passed Build and Targeted, then failed
  IncrementalTargeted **55/56**: `IncrementalSyntaxReuseVerifierTests.
  SyntaxReuseSession_CancellationAndObserverExceptionsLeaveCacheReusable` expected cache
  `EntryCount=2`, observed `0` (TRX `0DFB65B6…62FE2DE`). The failure, logs and post-mortem
  of the too-early checkpoint are retained unchanged.
- Fix `2aee38f` changed only the two premature checkpoint locations; no assertion changed.
  Final complete round `artifacts/day/int9/runs/round-int9-r2` on `2aee38f` against int8
  exited 0 on every stage:
  - Full serial xUnit: **4,302/4,302** passed (TRX SHA-256
    `A25DEFF038DDE12AE13333047DEF904BEDEF2CB0DCB8C315E5557932EDFED5B3`); incremental
    targeted host cohort **56/56**.
  - Native AOT: `D7DE61C28BA38EF84AE0411848952FE43870AC724C5275F5C3D898597CB6BC4E`,
    17,885,696 B, Version 0.4.0.
  - Probes: matrix 9/9, emit 3/3, alias 6/6 equivalent.
  - TypeNeg 60: **45/60** Go-exact, **60/60** int8-exact, 0 added/removed.
  - Frozen 105: **61/28/16**, 105/105 projections identical to int8.
  - Official 949: **749/70/130**, 949/949 projections identical to int8, 944 stdout exact
    fixed Go.
  - r6 check/emit: Vue **53**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
    v3 `noNewRegressions=true`; direct-Go **922/922** byte-identical artifacts (461 JS +
    461 maps), 0 changed or regressed vs int8.
  - HostSmokes LSP/Watch PASS; independent audits all true.
- `git diff --check 983e214..HEAD` exits 0.

## Boundaries and compatibility

- Default LSP remains Full sync (kind 1); range sync is opt-in with `--incremental` or
  `--incremental-local`. tscs still uses push diagnostics where Go uses pull.
- Local semantic reuse remains experimental, default-off and fail-closed; cancellation
  checkpoints are cooperative at bounded strides and do not change diagnostic semantics.
- Path comparers and tests remain OS-aware and use temporary workspaces,
  `DOTNET_HOST_PATH ?? "dotnet"`, and repo-contained DLLs without local sibling dependency;
  Linux CI was not run on this Windows host, and WarmLab's Linux `/proc` fallback remains
  unexercised. Existing frozen residuals (105 28/16, 949 70/130, r6 Vue 53/Hono 67) remain.
- No formal performance claim, push, release, version, deployment, network or old-evidence
  modification was made.

## Evidence

- Ignored root: `artifacts/day/int9/` with `baseline/`, `inputs/`, `scripts/`, `observer/`,
  `warmLab/` and `runs/` including retained failed `round-int9`, `fix1-build`, `fix1-tests`,
  final `round-int9-r2`, final observer roots and both final WarmLab runs.
- Summary and hashes: `artifacts/day/int9/README.md`, `baseline/int8-baseline-verification.json`,
  `baseline/pins.json`, `baseline/source-hashes.json` and `baseline/evidence-sha256.json`.
