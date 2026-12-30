# Experiment 0062: hostPack Watch incremental/emit and LSP incremental integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `7fd4398` (int5, Experiment 0061). Pinned behavioral oracle:
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Adjacent baseline: int5 final AOT
  `artifacts/day/int5/runs/round-int5-r2/publish/win-x64-aot-round-int5-r2/tscs.exe`,
  SHA-256 `81CA2D05F266A331CB81B0C65649E486F466D7AD2ADC2A7212749023CFDADFE6`
  (17,825,792 B), evidence `artifacts/day/int5/runs/round-int5-r2`.
- Read-only source: `../tscs-day-hostpack-1230` on `day/hostpack-1230`, cumulative
  uncommitted `hostPack` delta based on `cc4a90f` (correct1–correct3, life3, lsp4 and inc2
  already present in our tree). Seventeen source/tool/test files were migrated with
  `apply_patch`: 11 modified and 6 new. Sixteen are byte-identical to the sibling;
  `tests/TypeScriptCS.Tests/LspIncrementalDiagnosticsTests.cs` carries one deliberate
  CI-portability hardening (`DOTNET_HOST_PATH ?? "dotnet"` instead of a hard-coded
  `dotnet` executable). Sibling experiment numbering was not copied; this record is the
  integrated hostPack checkpoint as Experiment 0062.
- Local commits:
  - `591f14c` `feat: add host incremental disk refresh and query snapshot projection`
    (4 files, +193/-23).
  - `5359e4b` `feat: integrate opt-in LSP incremental diagnostics` (7 files, +1934/-57).
  - `7f31281` `feat: integrate opt-in Watch incremental diagnostics and safe emit`
    (6 files, +3482/-55).
- Status: **Accepted**. No new regression found; no fix/revert required. No push, release,
  version, deployment, cleanup, network or performance claim is part of this record.
- Follow-up: the sibling added the external watched-input fix during integration; commit
  `782154d` and final round `round-int6-r2` are recorded in [Experiment 0063](0063-lsp-external-watched-input-fix.md).
  The 58/58 LSP, 4,250 xUnit and `43FCD5FB…334BD2F` AOT results below remain the retained
  pre-fix hostPack checkpoint.

## Real opt-in usage

- **LSP default** stays on the existing `ProjectSession` / `SyntaxReuseSession` path:
  `tscs-lsp` (or `dotnet tools/Lsp/bin/Release/net11.0/tscs-lsp.dll`) without arguments.
  Default mode publishes no incremental telemetry and ignores
  `workspace/didChangeWatchedFiles`.
- **LSP incremental diagnostics** is explicit opt-in:
  `tscs-lsp --incremental` (or `dotnet tools/Lsp/bin/Release/net11.0/tscs-lsp.dll --incremental`).
  Unknown arguments exit 2. Opt-in sessions own a `SemanticIncrementalSession`, publish
  detached incremental diagnostics, project a closed-world query snapshot for queries, log
  one `incremental:decision=...` telemetry line per generation to stderr, and accept
  explicit watched-file notifications.
- **Watch default** stays full-snapshot diagnostics-only:
  `tscs-watch <project-or-tsconfig>` performs full `ProjectSnapshot` diagnostics on every
  change, emits no files, and does not delete outputs.
- **Watch incremental diagnostics** is explicit opt-in:
  `tscs-watch <project-or-tsconfig> --incremental`. It is diagnostics-only, refreshes from
  disk on every update, prints incremental counters in each snapshot header, and commits to
  conservative full rebuilds at unsupported boundaries.
- **Watch safe emit** is a separate explicit opt-in:
  `tscs-watch <project-or-tsconfig> --emit`. It writes only outputs whose bytes changed,
  matches the cold compiler byte-for-byte, keeps unchanged files untouched and retains
  stale/removed outputs. `--emit` and `--incremental` cannot be combined; the host exits 2
  before mutating outputs. `--events 0` compiles once and exits; `--help` documents the
  modes.

## Integrated behavior

- Core `SemanticIncrementalSession` accepts optional `refreshFromDisk` on update and full
  fallback; `ProjectSnapshot.UpdateForIncrementalGraph` bypasses the previous captured base
  when requested so physical edits, creations, deletions and config changes are observed.
- `ProjectSnapshot.CreateQuerySnapshot()` projects a graph-only generation into a
  query-visible snapshot with the same identity, generation, overlay, file table and
  closed-world observation without reading disk or advancing the generation.
  `ProjectAnalysis.CreateAsync` rejects graph-only snapshots directly, and query
  compilation fails closed if it reads an uncaptured file-system input.
- LSP `ProjectSession` preserves life3 disk-refresh/force-create/cumulative affected-path
  obligations and session-level cancellation, lsp4 completion/signatureHelp dispatch and
  query recovery, and inc2 generation ownership/disposal. Incremental query snapshots keep
  completed/cancelled cross-file rename and completion/signatureHelp on the exact published
  generation. Syntax-error generations fall back to `FullRebuild` while queries use the
  permissive recovery path, then return to `Incremental` after repair.
- Watch safe emit lives entirely in the standalone host (`tools/Watch/WatchEmitter.cs`),
  leaving the cold compiler path unchanged. It reproduces cold emit/collision/noEmitOnError
  semantics with a bounded 32 MiB stack guard, comparison-based skipped writes, output
  registration before mutation, and a per-generation output-path filter. The filter is
  reset on each watcher reconciliation so a former output becoming an input after an
  include/exclude change is observed, and only exact output files/directories are ignored
  so new source files under an overlapping include directory still trigger rebuilds.
- Watch incremental (`WatchIncrementalRunner`) requests disk refresh on each step. Session
  cancellation/exception falls back to a fresh full diagnostics snapshot and keeps the
  session recoverable; watcher overflow/error is an explicit full-rebuild boundary.

## Targeted verification

- Offline single-node Release solution build (`-m:1 -nr:false`, shared compilation and
  build servers disabled): 0 warnings / 0 errors (49.66 s).
- hostPack Watch process suite: **37/37** passed (WatchSafeEmit 11, WatchFollowup 7,
  Host WatchDiagnosticsPath 2, WatchIncrementalMode 5, SemanticIncrementalSession 12).
- hostPack LSP category suite: **58/58** passed (protocol 6, snapshot consistency 6,
  incremental real-protocol 3, host syntax reuse 6, core query 21, query 3, lifecycle 8,
  cold differential 5). Real stdio tests cover close/disk refresh, cancellation, in-flight
  cross-file rename, completion/signatureHelp, error recovery and default-mode isolation.
- Original LSP smoke: **8/8 groups** PASS; completion protocol **23** checks PASS;
  signatureHelp protocol **20** checks PASS; Watch smoke `WATCH_SMOKE_PASS`.
- Observer differentials: default syntax `validate` 7 scenarios / 37 generations /
  **295/295** assertions; `observe --driver semantic` short run 7 generations /
  **56/56** assertions, skipped 20, checked 58, fallbacks 2.
- Process tests are offline and repository-contained: they launch `tscs-lsp.dll` /
  `tscs-watch.dll` copied beside the test assembly (LSP also has a repo-relative fallback),
  honor `DOTNET_HOST_PATH` with `dotnet` fallback, use isolated temporary workspaces, and
  reference no sibling tree, Go oracle, network or absolute local path. Linux CI itself was
  not run on this Windows host; the Windows process runs above passed.

## Combined full gate

Round `artifacts/day/int6/runs/round-int6` against int5 exited 0 on every stage:

- Offline single-node solution restore/build: 0/0, frozen runner restored and verified.
- Full serial xUnit: **4,250/4,250** passed (TRX SHA-256
  `8A171BFAC4E2F7BDB4E00429DA9DBB35E9D854F94AEFB49F2E5E9DDA08980EFB`);
  incremental targeted host cohort **56/56**.
- Native AOT: `43FCD5FB19DA582D8B98A3F1AA681F72B0ABF12C393113E3F9E4F1482334BD2F`,
  17,825,792 B, Version 0.4.0.
- Probes: matrix 9/9, emit 3/3, alias-repro 6/6 equivalent with inputs unchanged.
- TypeNeg 60: **45/60** candidate Go-exact, **60/60** candidate int5-exact, 0 added /
  0 removed.
- Frozen 105: **61/28/16** pass/fail/skip, 105/105 candidate/oracle/status projections
  identical to int5 and 0 changed.
- Official 949: **749/70/130**, 949/949 complete projections identical to int5,
  944/949 stdout exact fixed Go; the 5 legacy differences are unchanged.
- r6 check/emit: Vue **53**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
  authoritative full-stdout v3 `noNewRegressions=true`; direct-Go audit **922/922**
  artifacts byte-identical (461 JS + 461 maps), 0 changed and 0 regressed vs int5.
- Host smokes: LSP and Watch PASS; independent audits PASS
  (`audits/round-audit-summary.json` all gates true).
- `git diff --check 7fd4398..HEAD` exits 0.

## Boundaries

- inc2 retains its narrow eligibility envelope: parse/configuration/global/declaration or
  unsupported graph shapes conservatively request `FullRebuild`. Graph-only snapshots with
  uncaptured check-time inputs fail closed rather than reading current disk.
- `workspace/didChangeWatchedFiles` is handled only in opt-in LSP incremental mode and
  requires the client notification; default LSP behavior is unchanged.
- Incremental query projection still compiles analysis on demand; skip counters describe
  diagnostic generations, not every query. No formal performance claim is made.
- Watch emit is byte-parity and write-skipping over the current generation; it intentionally
  does not remove stale outputs. Watch incremental remains diagnostics-only and is not
  combined with emit.
- Existing frozen residuals remain: 105 retains 28 fail/16 skip, official 949 retains
  70 fail/130 skip, and r6 retains Vue 53 / Hono 67 diagnostics.

## Evidence

- Ignored evidence root: `artifacts/day/int6/` with separate `baseline/`, `inputs/`,
  `scripts/`, `runs/targeted-build`, `runs/targeted-tests`, `runs/lsp-protocol`,
  `runs/smokes`, `runs/observer-build`, `observer/` and `runs/round-int6`.
- Summary and key hashes: `artifacts/day/int6/README.md`,
  `baseline/int5-baseline-verification.json`, `baseline/pins.json` and
  `baseline/evidence-sha256.json`.
