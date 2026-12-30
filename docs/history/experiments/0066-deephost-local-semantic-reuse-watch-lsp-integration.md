# Experiment 0066: deepHost local semantic reuse Core, Watch/LSP opt-in, observer and WarmLab integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `983e214` (int7 final, Experiments 0064–0065). Pinned behavioral oracle:
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; frozen
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only source: `../tscs-day-deephost-1230` uncommitted `deepHost` delta based on
  `782154d`. All **42** non-documentation files (16 modified + 26 new, including 23
  LocalReuse fixture files) were migrated with `apply_patch` and are byte-identical to the
  sibling. The conflicting sibling experiment number was not copied; this record is our
  Experiment 0066.
- Commits:
  - `82412fe` `feat: add fail-closed local semantic reuse for connected modules`
    (5 files, +1,361/-5).
  - `af170da` `feat: add explicit incremental-local Watch and LSP modes`
    (7 files, +460/-27).
  - `90d902d` `feat: add semantic-local observer driver and fixtures`
    (30 files, +877/-11).
  - `a84f457` `feat: support incremental-local mode in WarmLab`
    (5 files, +62/-11).
- Status: **Accepted**. No new regression and no fix/revert required. No push, release,
  version, deployment, cleanup, network or performance claim is part of this record.

## Real opt-in usage

- Default paths remain unchanged: `tscs-lsp` (default), `tscs-lsp --incremental`,
  `tscs-watch` (full diagnostics), `tscs-watch --incremental`, and `tscs-watch --emit`
  retain their previous behavior.
- **Watch local reuse:** `tscs-watch <project-or-tsconfig> --incremental-local` is a
  separate explicit diagnostics-only opt-in. It cannot be combined with `--incremental`
  or `--emit` (exit 2 before output mutation), refreshes from disk, and prints
  `localReuse=experimental-enabled,localReuseApplied=true|false` in incremental headers.
- **LSP local reuse:** `tscs-lsp --incremental-local` enables
  `SemanticIncrementalSession(enableExperimentalLocalReuse: true)`, remains mutually
  exclusive with `--incremental` (exit 2), preserves watched-file refresh and graph-only
  query projection, and adds the same `localReuse` marker to its existing telemetry line.
- **Observer:** `--driver semantic-local` (aliases `semantic-local-reuse`/`local-reuse`) and
  `semantic-local-suite` explicitly select the local-reuse driver with isolated LocalReuse
  fixtures; default syntax and existing semantic drivers are unchanged.
- **WarmLab:** `--incremental-local` (alias `--tscs-incremental-local`) forwards
  `--incremental-local` to tscs-lsp in the long-lived same-process harness and is mutually
  exclusive with `--incremental`; default and existing `--incremental` invocations are
  unchanged.

## Integrated implementation

- **Core selective compilation:** `CompileProjectSelective` restricts checker entry to a
  caller-provided path set, records every module whose `Checker.Check` was actually entered
  (`CompilationResult.CheckedModulePaths`) and detects any diagnostic-bag mutation on
  unselected modules. `Checker.CheckEntered` exposes any on-demand check escape so local
  reuse fails closed when an unchanged dependency cannot remain link-only.
- **Local reuse planner:** `IncrementalLocalReusePlanner` admits only one directly changed
  module in an acyclic external-module component. Producer edits with dependents require a
  self-contained explicit primitive/literal export surface unchanged across generations;
  changed leaf consumers and safe named imports can check only the changed module while
  all other modules remain bound or skip. Cycles, multiple direct changes, inferred or
  unsafe exports/imports (default/namespace/deferred/attributes/import-equals), import-type
  references, expando mutations and on-demand checker entries fall back conservatively.
  The candidate carries no binder/checker/symbol/model across generations.
- **Session integration:** `SemanticIncrementalSession(enableExperimentalLocalReuse)`
  defaults to `false`; `SemanticIncrementalStats.LocalReuseApplied` reports actual
  application, and `LocalReuseGuardFailed` covers unselected-diagnostic mutation or
  checker-entry escape. Every local/fallback path propagates `refreshFromDisk`, preserving
  Watch/LSP disk refresh and existing Host hostPack behavior. Graph-only capture and
  closed-world query snapshot projection remain unchanged.
- **Observer extension:** `tools/IncrementalObserver` adds the semantic-local driver,
  LocalReuse Daily/Cycle/Expando fixtures, 320-edit scenario generator/assertions and
  real checker-entry/skip/fallback counters; inputs/baselines/outputs stay separated and
  existing path/overwrite guards remain active.
- **WarmLab extension:** the existing long-lived harness forwards `--incremental-local`,
  records `tscsIncrementalLocalFlag`, keeps `artifacts/day` safe-root validation and default
  `artifacts/day/warmLab`, and rejects conflicting flags before creating evidence.

## Targeted and functional verification

- Offline single-node Release builds (`-m:1 -nr:false`): solution **0/0** (58.14 s),
  observer **0/0** (2.29 s), WarmLab **0/0** (2.11 s).
- Targeted xUnit cohort: **75/75** passed (21 LocalReuse Core facts/theory cases,
  12 SemanticIncrementalSession, 6 HostSyntaxReuse, 6 WatchIncrementalMode,
  7 LspIncrementalDiagnostics, 11 WatchSafeEmit, 6 LspProtocolRegression,
  6 LspSnapshotConsistency).
- Real Watcher child process (`LocalReuseProcess_...`): stable export body edit runs local
  reuse (`checked=1,skipped=4,entries=1,observed=true,localReuseApplied=true`), export type
  change rechecks both modules (`checked=2,skipped=3`, `TS2345`), recovery resumes clean,
  and a later stable body edit returns to local reuse; every generation matches cold
  compilation. `--emit`+`--incremental-local` and
  `--incremental`+`--incremental-local` exit 2 without mutating outputs.
- Real LSP stdio child process (`RealStdioProtocol_IncrementalLocalMode...`): same
  connected component transitions through local body edit (`checked=1,skipped=4`), export
  type change (`checked=2,skipped=3`, consumer `TS2345`), consumer edit (local), export
  revert (consumer `TS2322`) and final local recovery; hover/completion/signatureHelp and
  cross-file rename remain on the published generation and every stage matches independent
  cold diagnostics. Conflicting flags exit 2.
- Observer cold differentials:
  - semantic-local 320-step: **7 scenarios / 351 generations / 2,842/2,842 assertions**
    passed (long sequence 321 generations/2,574 assertions, 320 reparses, 96 local
    applications, 128 component rechecks, 96 full fallbacks, 321/321 cold diffs; suite
    skipped 2,624, checked 1,900, fallbacks 104).
  - existing semantic 320-step: **6 scenarios / 345 generations / 2,787/2,787**
    assertions passed (skipped 1,015, checked 2,814, fallbacks 170).
  - default syntax validate 56-step: **7 scenarios / 79 generations / 589/589**
    assertions passed.
- WarmLab functional checks (not formal timing): self-test **11/11**; conflicting flags
  exit 2 without creating a run; `int8-warmlab-3p1-local` with `--rounds 3`,
  `--warmup-rounds 1`, `--incremental-local`, go-first **PASS** on one PID per server for
  4/4 rounds with 4/4 health checks, 3 measured + 1 warmup comparisons, 0 critical / 43
  informational differences, 0 timeouts/server errors and timeout-guard resource
  reclamation PASS. Current tscs still advertises syncKind 1/push vs Go syncKind 2/pull.
  Existing `--incremental` 1-round functional check also passed (0 critical / 13
  informational).
- Original LSP smoke **8/8 groups**, completion **23** checks and signatureHelp **20**
  checks passed; libs1 cache code and existing Watch/LSP modes remain intact.

## Combined full gate

Round `artifacts/day/int8/runs/round-int8` against int7 exited 0 on every stage:

- Full serial xUnit: **4,284/4,284** passed (TRX SHA-256
  `7CCD58083B5BF9501CF2B4FCC9D3E594AFD546C7D0600E356A2026FB0D799A15`); incremental
  targeted host cohort **56/56**.
- Native AOT: `CECC898834E7FFE2E21C90F00DDE8441C0E128F1EF949D825A931166FC6F94E8`,
  17,883,648 B, Version 0.4.0.
- Probes: matrix 9/9, emit 3/3, alias 6/6 equivalent with inputs unchanged.
- TypeNeg 60: **45/60** candidate Go-exact, **60/60** candidate int7-exact, 0 added /
  0 removed.
- Frozen 105: **61/28/16**, 105/105 projections identical to int7.
- Official 949: **749/70/130**, 949/949 projections identical to int7, 944 stdout exact
  fixed Go.
- r6 check/emit: Vue **53**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
  v3 `noNewRegressions=true`; direct-Go **922/922** byte-identical artifacts (461 JS +
  461 maps), 0 changed or regressed vs int7.
- HostSmokes LSP/Watch PASS; independent audits all true
  (`audits/round-audit-summary.json`).
- `git diff --check 983e214..HEAD` exits 0.

## Linux compatibility and boundaries

- Path comparers in Core local reuse and selective compilation are OS-aware; observer
  fixture text normalizes to LF; new process tests use per-test temporary workspaces,
  repository-contained DLLs and `DOTNET_HOST_PATH ?? "dotnet"` without local sibling-tree
  dependencies, and Watch/LSP conflict assertions are platform-neutral. WarmLab retains
  portable path validation; Windows Job Object reclamation was exercised while its Linux
  `/proc` fallback remains unexercised. No Linux job was run on this Windows host.
- Local semantic reuse is explicitly experimental and fail-closed: cycles, dynamic
  expando/global/third-party/config changes, non-stable inferred APIs and unsafe imports
  fall back to component/full rebuilds. It is off by default in CLI/LSP/Watch/observer; no
  formal performance claim is made. Existing frozen residuals remain 105 28 fail/16 skip,
  official 949 70 fail/130 skip, r6 Vue 53/Hono 67.

## Evidence

- Ignored root: `artifacts/day/int8/` with `baseline/`, `inputs/`, `scripts/`,
  `runs/targeted-build/`, `runs/targeted-tests/deephost-75/`, `runs/lsp-protocol/`,
  `observer/{semantic-local-320,semantic-existing-320,default-validate}/`,
  `warmLab/{inputs,outputs,baselines}/`, `runs/warmlab-*` and `runs/round-int8/`.
- Summary and hashes: `artifacts/day/int8/README.md`,
  `baseline/int7-baseline-verification.json`, `baseline/pins.json`,
  `baseline/sibling-source-hashes.json` and `baseline/evidence-sha256.json`.
