# Experiment 0244: night0101 hostGate pre-release LSP/watch host audit

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0243; it is assigned anchor Experiment 0244 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 night shift / `hostGate`.
- Status: **Accepted verification-only pre-release preflight.** Based on `490d8abf7b9af4d235575e1c32c1845279243611`;
  exactly nine product files from read-only `../p06-a5Prep` and six version files from
  read-only `../p06-releasePrep` were overlaid with `apply_patch`. No compiler logic
  was authored or changed in this round, no test expectation was weakened, and no test files
  were copied from `p06-a5Prep`. No commit, push, release, tag, deployment, configuration
  edit outside the six requested version files, subagent, goal, cross-thread message, network
  access, or performance claim was used.
- Scope: verify the composed pre-release product's host surfaces: LSP `--incremental-local`
  and watch `--incremental-local` API-change reuse/fallback, cancellation, disk refresh,
  hostApi shapes, 33-version completion, and snapshot query-order/fallback isolation around
  the memory optimization. r6 check/emit, the 922-byte comparison, full xUnit, and the frozen
  corpora were intentionally not rerun.

## Provenance and exact composition

- Base commit: `490d8abf7b9af4d235575e1c32c1845279243611`.
- Pinned `typescript-go`: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, clean and
  read-only. Fixed oracle `tsgo.exe`: 29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Tracked changes are exactly 15 files: nine `src/TypeScriptCS.Core/Semantic/*.cs` product
  files plus `Directory.Build.props`, `eng/real-projects.ps1`,
  `eng/vscode-check.ps1`, `src/TypeScriptCS.Core/CompilerVersion.cs`,
  `tests/TypeScriptCS.Tests.OomProbe/Program.cs`, and `tools/Lsp/LspServer.cs`.
  Full base, sibling, and candidate hashes are in
  `artifacts/night/hostGate/inputs/source-snapshot.json`; all 15 source/candidate pairs
  match byte-for-byte and `git diff --check` is clean.
- Candidate SHA-256 values (uppercase):

```text
041B227E02BEE38EA5EF058F53C6E7D9DE8DEA90E7CE40F00F8FF6E0BE610CEF src/TypeScriptCS.Core/Semantic/BundledLibraryLoader.cs
7733C0390A4D58222C8174CCF8C8F2B6CA970C584515E65B8CBDA9F8434C941B src/TypeScriptCS.Core/Semantic/Checker.Classes.cs
80316641A2E25334A6FEBF992786F6152B624E25267F5AC7E16EFB43CA8CF032 src/TypeScriptCS.Core/Semantic/Checker.Flow.cs
366FD564DE68CE5CCA1436E9DCAAF8F319B95BA2A4A41CFC1791DC29A1BB5EFB src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs
ECF3B41403EC778B2E7A8976EF6B34683E13A9567BB496B9E4172637A5E09579 src/TypeScriptCS.Core/Semantic/Checker.cs
A373F4961AD57D49D04FB73C855DC179CCB3492A8E54AE72A7F6E34647A97EB8 src/TypeScriptCS.Core/Semantic/DeferredTypes.cs
A1323954AA832C4C9F86A6F37FCEDFEEC23E9DDCED3192C7A74D063A4FEA510A src/TypeScriptCS.Core/Semantic/Symbols.cs
DE4294B0AF73E11BE0380FA5133695353FFD353DB7FAF3524184F63A715B2856 src/TypeScriptCS.Core/Semantic/TsType.cs
763F5E7ED2A73B04EBABB96BC7AF12B35B3D163EB860590358693C78C391C11C src/TypeScriptCS.Core/Semantic/TypeResolver.cs
5661F30BFF306FE4BC6073703B665D9002F1E42C397545B5C074497CDE6D9FE8 Directory.Build.props
6C5068777F71DFD3D38E4FEC0447E540F0B65A71A8CB8DEC04E61115D1AD30AD eng/real-projects.ps1
823FA3A943F1361420800E7BE1BA5A15082DD61FFFDE3966913BD715A34F9962 eng/vscode-check.ps1
8F21EC39B0F89BD5BD3B6DC1256181AF40DF3297E7912310D27A5732A2B72F8A src/TypeScriptCS.Core/CompilerVersion.cs
4EA16DC3146607FE2DDEF69B1BA6EEFA32B3DC4DD8DC5F26DD40F1F746685FE5 tests/TypeScriptCS.Tests.OomProbe/Program.cs
A40824D464D0F01652981AD5311F47390015D78D898A7D491BAECEA33A297426 tools/Lsp/LspServer.cs
```

## Offline serial build and version surfaces

- Restores used only the local SDK package directory; all commands used `-m:1 -nr:false`,
  shared compilation/build servers disabled, and `NuGetAudit=false`. Accepted logs are
  `artifacts/night/hostGate/build/logs-r4` and metadata is
  `artifacts/night/hostGate/build/metadata-r4.json`.
- CLI, LSP, OomProbe, and tests: four restores and four Release builds exited 0 with zero
  warnings/errors. Eleven product/test outputs were hashed and product versions were
  `0.6.0+490d8abf7b9af4d235575e1c32c1845279243611`; file versions were `0.6.0.0`.
- `tscs.exe --version` and `tscs-oom-probe.dll --version` both returned
  `Version 0.6.0`; every real LSP `initialize` response returned
  `serverInfo={name:tscs-lsp,version:0.6.0}`. All six requested version literals are
  present in source.

## Targeted correctness

- Targeted xUnit: 15 selected methods expanded to **16/16 executed test cases passed**,
  0 failed, 0 skipped; console stdout excluding skips also reports 16/16. TRX and logs are in
  `artifacts/night/hostGate/outputs/targeted-tests-r2/`.
- Coverage includes both real stdio LSP and watch process API changes; watch cancellation /
  exception full fallback and recovery; LSP local syntax-error cancellation; close/cancel/query
  leases; external disk refresh; `ProjectSnapshotLifecycleTests.OverlayOnlyUpdates_KeepLayerDepthBoundedAndIsolateFallbackState`;
  `ProjectSnapshotLifecycleTests.Diagnostics_CountsDistinctCapturedObservationsAndKeepsFallbackStatePerView`;
  and the three hostApi semantic shapes (stable export partial reuse, unreferenced/direct API
  narrow scope, and inferred/re-export conservative fallback).
- Long-session real stdio LSP (independent probe plus matching Fact): v1-v33 = 33 document
  versions, 32 overlay changes after initial `didOpen`, completion queried at every version
  (33 results) with `active/id/name` present and `nickname` absent. A repeated completion
  preserved overlay-only disk text; watched writes to unopened `model.ts` and open
  `main.ts` refreshed the model, exposed `nickname`, kept the open overlay topmost,
  and preserved disk-only main text. A v34 1,200-line filler cancelled with JSON-RPC error
  `-32800`, published expected TS1003, then recovered a completion containing
  `nickname` and exited 0 after shutdown with no `Compilation failed` stderr.

## Real hostApi shapes and cold baselines

- Fresh small-program cold baseline: five scenarios / 30 generations / 60 invocations
  (Go + candidate), 0 skipped. Exits 30/30, diagnostics 30/30, LF-normalized stdout 30/30,
  raw stdout 20/30 (the 10 diagnostic pairs differ only by CRLF vs LF), input tree unchanged
  30/30. Evidence: `baselines/summary.json` and per-generation files.
- Real CLI watch `--watch --noEmit --incremental-local`: four scenarios / 24 snapshots.
  `watch-core` (5) and `narrow-scope` (8) show stable/direct narrow reuse with
  `localReuseApplied=true` on incremental updates. `api-scope` (8) rebuilds gens 2-4
  with `FullRebuild` and `fallbacks=LoadedLibraryClosureChanged:1`, then returns to
  `Incremental` for gens 5-8. `reexport-fallback` (3) conservatively rebuilds gens 2-3.
  Every snapshot matches Go and fresh candidate cold diagnostics, exits 0, stderr empty, no
  extra workspace files, no residual process.
- Real stdio LSP `--incremental-local`: `lsp-core` (6), `narrow-scope` (8), and
  `reexport-fallback` (3) = 17 generations. All report version 0.6.0, match Go and candidate
  cold diagnostics, preserve initial input files with no extras, emit no non-telemetry stderr,
  and exit 0. Narrow/direct updates report incremental local reuse; re-export updates report
  conservative `FullRebuild`.

## Query order, memory optimization, and fallback observations

- The two targeted snapshot lifecycle tests pass, covering bounded overlay layer depth,
  distinct captured-observation counts, per-view lazy fallback state, sorted query/fallback
  behavior, and non-sharing between generations.
- The long LSP session directly exercises open-overlay-over-disk precedence, fresh disk
  refresh, fallback query visibility after refresh, cancellation, and completion recovery.
- The accepted evidence records fallback behavior rather than inferring causes from empty
  telemetry: `api-scope` names `LoadedLibraryClosureChanged:1`; `reexport-fallback`
  and the targeted conservative cases remain fail-closed even where telemetry
  `fallbacks=none`.

## Rejected harness attempts (preserved, not counted)

- `build/logs-r1`: legacy Windows PowerShell 5.1 lacked wrapper APIs; no build started.
- `build/logs-r2`: all four builds passed; wrapper used the wrong OomProbe assembly filename.
- `build/logs-r3`: all four builds passed; wrapper resolved evidence build outputs under the
  repository root during hash collection.
- `outputs/targeted-tests`: all 16/16 cases passed; first summary matcher mishandled the
  two-case Theory display names.
- `outputs/long-completion`: v2-v33 assertions passed, then the probe omitted v1 completion
  and miscounted 32 overlay changes as 33 generations before its count assertion.
- `outputs/summary.json`: summarizer treated an omitted zero-valued TRX skipped counter as
  null; corrected aggregation is `outputs/summary-r2.json` with **19/19 checks passed**.
- These were harness/accounting corrections only; no product logic, test expectation, oracle
  baseline, or input was changed or weakened.

## Evidence map and boundaries

- Evidence root: `artifacts/night/hostGate/`; immutable inputs are in `inputs/`,
  generated cold baselines in `baselines/`, real host/test outputs in `outputs/`,
  build logs/binaries in `build/`, and harnesses in `scripts/`.
- Shared frozen hostApi inputs were read at their absolute read-only path; 170 files remained
  unchanged (hash recorded in `inputs/source-snapshot.json`).
- The named `../d31-anchor/artifacts/night/day11/门禁` directory was absent in the
  read-only layout; `../d31-scopePatchD/artifacts/night/scopePatchD/runs/g1/` and
  `../d31-anchor/artifacts/night/scope-audit-v2/` were inspected read-only. No r6 or 922
  claim depends on them because those runs were explicitly not repeated.
- Remaining: this audit validates only the exercised small-program host paths and targeted
  tests. r6 check/emit, direct-Go 922-byte comparison, full xUnit, frozen corpus baselines,
  and any performance conclusion remain outside this round.
