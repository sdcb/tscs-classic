# Experiment 0063: LSP external watched-input incremental refresh fix

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `171979f` (hostPack integration checkpoints `591f14c`, `5359e4b`,
  `7f31281` and Experiment 0062). Fix commit: `782154d`
  (`fix: refresh LSP incremental sessions for external watched inputs`, 3 files,
  +148/-4).
- Read-only review input: `../tscs-day-hostpack-1230` Experiment 0063 and independent
  reviewer counterexample surfaced during int6 integration. Pinned Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF…936E5`.
- Status: **Accepted targeted fix**. The pre-fix hostPack round `round-int6` and its
  evidence are retained unchanged; the final combined gate on `782154d` is
  `round-int6-r2` (below).

## Confirmed regression and contract

The counterexample has `ws/project/tsconfig.json` and `ws/project/src/main.ts` importing
`../../shared/dep` from `ws/shared/dep.ts`. After changing `shared/dep.ts` from number to
string and sending an explicit `workspace/didChangeWatchedFiles` event, cold compile and
fixed Go both report `TS2322` in `main.ts`. The initial hostPack handler only scheduled
sessions when the changed path was inside the tsconfig directory, so the external imported
input was dropped.

An explicit watched-file notification now refreshes an open opt-in incremental session
when the changed path is:

1. inside the project directory (existing project-local behavior),
2. a path currently known to the published snapshot (`ProjectPath`, captured `Files`, or
   `ModulePaths`), or
3. inside a configured workspace root.

Matched sessions schedule with `refreshFromDisk: true`. Default LSP mode remains unchanged:
watched-file handling is disabled and no incremental telemetry is emitted.

## Fix and tests

- `tools/Lsp/ProjectSession.cs`: added `IsKnownInputPath`, normalizing the path and checking
  the published snapshot's project path, captured file table and module paths under the
  session gate. This covers external imports even when `rootUri` points at the project
  directory and the dependency lies outside the client workspace.
- `tools/Lsp/LspServer.cs`: added `IsRelevantWatchedFile` (project directory, known input,
  containing workspace root) and schedules matched opt-in sessions with disk refresh.
- `tests/TypeScriptCS.Tests/LspIncrementalDiagnosticsTests.cs`: added real stdio theory
  `RealStdioProtocol_IncrementalModeRefreshesExternalImportedInputOnWatchedFileNotification`
  for both `rootUri = ws` and `rootUri = ws/project`; each verifies `TS2322` after the
  external edit, clean recovery after repair, and opt-in checked/skipped/observed/recovery
  telemetry. The existing `DOTNET_HOST_PATH ?? "dotnet"` CI hardening is retained.
- `tools/Lsp/LspServer.cs` and `tools/Lsp/ProjectSession.cs` are byte-identical to the
  sibling fix; the new test case is identical except for the retained CI hardening.

## Verification

- After-fix offline single-node Release test project build (`-m:1 -nr:false`): 0 warnings /
  0 errors (47.28 s).
- After-fix LSP category suite: **60/60** passed, including both new external-input
  theory cases (the prior hostPack LSP baseline was 58/58).
- Final complete round `artifacts/day/int6/runs/round-int6-r2` on `782154d` against int5
  `7fd4398` exited 0 on every stage:
  - Full serial xUnit: **4,252/4,252** passed (TRX SHA-256
    `8037D21FE1BF091F036F0DA7DEB9A7B258F48F6B3354648A13E36F4DA9A8AD1C`);
    incremental targeted host cohort **56/56**.
  - Native AOT: `F757AD6099B08FABCDD8C3F8DBEC257D4659CA2DD282B895FF23ABE29ED9120C`,
    17,825,792 B, Version 0.4.0.
  - Probes: matrix 9/9, emit 3/3, alias 6/6 equivalent.
  - TypeNeg 60: **45/60** candidate Go-exact, **60/60** candidate int5-exact, 0 added /
    0 removed.
  - Frozen 105: **61/28/16**, 105/105 projections identical to int5.
  - Official 949: **749/70/130**, 949/949 projections identical to int5, 944 stdout exact
    fixed Go.
  - r6 check/emit: Vue **53**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
    v3 `noNewRegressions=true`; direct-Go **922/922** byte-identical (461 JS + 461 maps),
    0 changed or regressed vs int5.
  - HostSmokes: LSP and Watch PASS; independent audits PASS
    (`audits/round-audit-summary.json` all gates true).
- Pre-fix hostPack targeted evidence remains valid and retained: Watch 37/37, LSP 58/58,
  original LSP smoke 8/8 groups, completion 23, signatureHelp 20, Watch smoke PASS,
  observer syntax 295/295 and semantic short 56/56.
- `git diff --check 7fd4398..HEAD` exits 0.

## Use and boundaries

Enable with `tscs-lsp --incremental`; default `tscs-lsp` remains on the full
`ProjectSession`/`SyntaxReuseSession` path with watched-file notifications ignored. The fix
is scoped to explicit watched-file notifications in opt-in sessions; inc2's narrow
eligibility envelope, graph-only fail-closed query boundary, diagnostics-only incremental
contract, Watch emit/incremental opt-in behavior and all frozen residuals remain unchanged.
No formal performance claim, push, release, version or deployment change is made. Linux CI
was not executed on this Windows host; process tests launch repository-contained DLLs and
honor `DOTNET_HOST_PATH` without external-tree or network dependencies.

## Evidence

- Final round: `artifacts/day/int6/runs/round-int6-r2/`.
- After-fix targeted LSP: `artifacts/day/int6/runs/finish-targeted/lsp-60/`.
- Retained pre-fix hostPack round/evidence: `artifacts/day/int6/runs/round-int6/`,
  `runs/targeted-tests/`, `runs/lsp-protocol/`, `runs/smokes/`, `observer/`.
- Final hashes: `artifacts/day/int6/baseline/evidence-sha256-final.json` and
  `baseline/sibling-source-hashes-final.json`.
