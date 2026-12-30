# Experiment 0065: warmLab long-lived single-process LSP differential

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `9971015` (libs1 checkpoint, Experiment 0064). Pinned Go
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only source: `../tscs-day-warmlab-1230` untracked `tools/LspWarmLab/` and
  `docs/history/experiments/0061-warmlab-long-lived-lsp.md`. The sibling experiment number
  conflicts with this tree's 0061 and was not copied; this record is our 0065 entry.
- Commit: `752fca6` (`feat: add long-lived LSP warm-lab differential harness`, 12 files,
  +5,511). Ten tool files are byte-identical to the sibling; `Program.cs` widens the safe
  artifact root to `artifacts/day` (default remains `artifacts/day/warmLab`) so int7 can
  use `artifacts/day/int7/warmLab`, and `README.md` documents that boundary. No product
  source, CLI/LSP defaults, `tools/LspScenarios` or its `run-formal.ps1` was changed.
- Status: **Accepted tooling checkpoint**. Functional small-sample verification only; no
  100-round formal sample and no performance claim.

## Tool behavior

- `tools/LspWarmLab/TypeScriptCS.LspWarmLab.csproj` builds standalone
  `tscs-lsp-warmlab`, linking the existing `tools/LspScenarios` JSON-RPC, PathTools,
  ProcessResources and Models source files without modifying them.
- Each server (`tscs-lsp` and pinned Go `tsgo --lsp --stdio`) starts once, initializes once,
  runs every configured round on the same process, receives a health check every round and
  shuts down once; tscs and Go sessions run serially. The fixture opens four files across two
  projects (`project-a`, `project-b`) and performs unsaved in-memory overlays only.
- Every round covers cross-file `TS2741`/`TS2353` propagation, unsaved definition lookup,
  completion, signatureHelp, project switches `A -> B -> A`, same-PID health and clean
  round boundaries. Push correlation rejects stale sequence/version/versionless batches;
  pull rejects `unchanged`/missing-item reports. Self-tests cover both guards.
- `--incremental` (alias `--tscs-incremental`) forwards `--incremental` to tscs-lsp. Current
  tscs still advertises full sync kind 1 and push diagnostics; the harness follows each
  server's actual capabilities, so a future sync-kind-2/pull server automatically receives
  minimal UTF-16 range edits. Summary separates `coldStart`, `first`, `subsequent`, `final`,
  `measuredAll`, memory drift and post-timing GC heap probe.
- Path guard: output root must stay under `artifacts/day` (default unchanged at
  `artifacts/day/warmLab`); `..`/absolute escapes and paths outside it exit 2 before
  creating directories or starting servers. `run-formal.ps1` verifies Go commit/oracle hash,
  checks no active `tscs-lsp`/`tsgo`, and defaults to a quiet 100-round formal run; it was
  migrated but no 100-round formal timing was run.

## Verification

- Offline single-node Release builds: solution 0/0 (55.63 s); `tools/LspWarmLab` offline
  restore + Release build 0/0 (3.62 s).
- `tscs-lsp-warmlab --self-test`: **11/11** checks PASS (percentiles, stale push/pull guards,
  minimal edit round-trip, fixture wiring).
- Path safety: `--artifact-root src\warmlab-evil` exited 2; traversal
  `artifacts\day\int7\..\..\warmlab-escape` normalized outside the root and exited 2;
  neither directory was created.
- Real same-process functional run `int7-warmlab-3p1-inc` with `--rounds 3`,
  `--warmup-rounds 1`, `--incremental`, `--server-order go-first`, artifact root
  `artifacts/day/int7/warmLab`: **PASS**. Each server used 1 process for all **4/4** process
  rounds (tscs PID 20540, Go PID 13380), 4/4 health checks with 0 failures, graceful
  shutdown; 3 measured + 1 warmup comparisons passed; **0 critical / 43 informational**
  differences; 0 client timeouts or server errors; timeout-guard self-check PASS with
  resource reclamation.
- Observed protocol modes: tscs syncKind 1 / push (86 push notifications, 0 pull requests)
  vs Go syncKind 2 / pull (2 pushes, 86 pull requests), with 40 `didChange` edits each;
  these transport/presentation differences are explicitly recorded as informational. The
  post-timing tscs GC probe succeeded (heap 5,314,089 B / 48,188 objects); Go marks the .NET
  probe non-applicable.
- Combined final gate on HEAD `752fca6` in `round-int7` against int6/r2: full serial xUnit
  **4,260/4,260**, AOT `0B4EDFA5…2A39E7`, frozen 105 61/28/16 and official 949 749/70/130
  identical to int6/r2, r6 Vue 53/Hono 67/routing 0/ts-essentials 0 with 922/922 Go-exact
  artifacts, typeNeg 45/60 Go-exact / 60/60 int6-exact, probes 9/9 + 3/3 + 6/6, HostSmokes
  LSP/Watch PASS and all audits true (details in Experiment 0064).
- `git diff --check 9e63ae8..HEAD` exits 0.

## Evidence

- Tool and usage: `tools/LspWarmLab/README.md`, `run-formal.ps1`.
- Inputs/outputs/baselines separated under
  `artifacts/day/int7/warmLab/{inputs,outputs,baselines}/int7-warmlab-3p1-inc/`;
  summary at `artifacts/day/int7/warmLab/outputs/int7-warmlab-3p1-inc/summary.json`.
- Self-test and guard logs: `artifacts/day/int7/runs/warmlab-selftest/`,
  `runs/warmlab-guard/`; run console: `runs/warmlab-run/`.
- Final hashes: `artifacts/day/int7/baseline/evidence-sha256.json` and
  `baseline/sibling-source-hashes.json`.

## Boundaries

No 100-round formal timing, dedicated-host benchmark or formal performance claim was made.
The Windows Job Object reclamation path was exercised; the Linux `/proc` fallback remains
unexercised. Current tscs still uses full-sync/push even when accepting `--incremental`;
CLI and LSP defaults are unchanged, and warmLab only compares protocol/functional outcomes
with pinned Go.
