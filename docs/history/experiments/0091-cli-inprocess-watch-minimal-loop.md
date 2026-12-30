# Experiment 0091: official CLI in-process Watch minimal loop

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night4

- Status: **Accepted hostD round 1 — retained provenance.** This is the night4 renumbering of read-only source hostA Experiment 0079; its narrow project-only CLI watch contract is retained in final hostD commit `c903cd4`.
- Source provenance: `../n31-hostA/docs/history/experiments/0079-cli-inprocess-watch-minimal-loop.md` and read-only source evidence `../n31-hostA/artifacts/night/hostA/`. Source cross-references 0079–0082 were renumbered to 0091–0094; technical content is preserved. The historical implementation detail that CLI referenced `tscs-watch.dll` was superseded by Experiment 0094's shared `TypeScriptCS.Watch.Core.dll`.
- Night4 integration context: applied after vueMore Experiment 0090 on night3 `c771659`; hostD adds the official CLI `-w/--watch` single-project mode, tsconfig-only compiler options, TS6370 conflict rejection, - safe byte-compare emit by default, `--noEmit` diagnostics-only, no incremental/build/TS5023 options, and no `.tsbuildinfo`.
- Independent night4 targeted verification: offline single-node restore/build 0 warnings / 0 errors; CLI Watch/WatchFollowup/HostSyntaxReuse/HarnessSafety cohort **36/36** TRX `artifacts/night/night4/runs/targeted-hostD/trx/hostD-targeted.trx` SHA-256 `87EFD490A69B57AA71D30A16C456DE6E0DFE3FE899898ABAFF5B294C1CE87249`; Conformance selfcheck **37/37** log `runs/targeted-hostD/conformance-selfcheck.log` SHA-256 `DA126FAD3574C33597E5810C5948D36B9C72DC80C2DD0BE9AB841B01D9968F91`; final hostD source/code integrated as `c903cd4` (docs commit follows without code change). Combined night4 gate and independent CLI/identity/package/Ctrl+C/AOT probes are recorded in Experiment 0095.

## Retained source record (read-only provenance)

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `n31-hostA` / `night/n31-hostA` (fifth-priority task).
- Starting HEAD: `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Fixed Go checkout: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: wire the official `tscs` CLI to the existing standalone Watch host in-process with a
  narrow project-only, safe-emit contract. No Core compiler semantics, version/deployment
  configuration, commits, push, release, network or cleanup changes.

## Design

- `CommandLineOptions` gains a tristate `Watch` option parsed from `--watch` and `-w`, preserving
  existing `--version`, `--help`, unknown-option and explicit `true`/`false`/`null` behavior.
  `--watch false`/`null` continues through the original single-shot CLI path.
- `WatchCommand.TryPrepare` resolves exactly one tsconfig project using the CLI's current-directory
  and `-p/--project` rules, retaining TS5058/TS5081 errors and exit code 1. It rejects source-file
  mode, CLI compiler option overrides and `--noEmit false|null` with TS6370 before any output
  mutation because Standalone Watch loads compiler options from `tsconfig.json` only. It passes
  `--emit` to the shared host when `--noEmit` is absent, so normal CLI default emit becomes safe
  byte-compare emit and `--noEmit` remains diagnostics-only.
- `--incremental`, `--incremental-local`, `--build`, `--emit` and `--tsBuildInfoFile` remain
  unaccepted by the official CLI (TS5023 where parsed); help explicitly states that Watch writes
  no `.tsbuildinfo` or persistent build state.
- `src/TypeScriptCS.Cli` references `tools/Watch/TypeScriptCS.Watch.csproj`; Watch exposes an
  internal `RunAsync(args, diagnosticPrefix)` entry and a diagnostic-prefix-aware watcher path,
  while retaining `Main` and the original single-argument `ProjectWatchers` constructor for
  standalone behavior and reflection tests. Runtime call is in-process: no `dotnet` child process.
- No Core files changed; Watch safe emit, byte-compare no-rewrite policy, watcher reconciliation,
  standalone incremental modes and fallback paths remain the existing implementation.

## Verification

- Offline single-node Release test-project build (`--source C:/Users/sdfly/.nuget/packages`,
  `-m:1 -nr:false -p:UseSharedCompilation=false`): **0 warnings / 0 errors**.
- New `CliWatchIntegrationTests` **3/3**: parser/help/error/exit-code surface, real process edits
  with `noEmitOnError` suppression and rollback, unchanged output timestamps/bytes, and
  `--noEmit` diagnostics-only snapshots.
- Initial relevant cohort found five failures in `WatchFollowupRegressionTests` because a
  reflection test constructs `ProjectWatchers` with one argument. Retaining the original
  one-argument constructor cleared the focused suite **7/7**; final relevant cohort **56/56**
  passed with 0 failures (new CLI Watch + existing CLI parser/exit-code + Watch safe emit,
  incremental/fallback/cancellation, component/inference, syntax reuse and follow-up tests).
- Pre-change AOT baseline: `17,899,008 B`, SHA-256
  `E599DE2C36947F6FCAD8974FEC4FC92DD086510306E2A9CDD7C7EC4CC0969B70`.
- Final AOT: `19,454,976 B`, SHA-256
  `33B29B5DE792DA0DAD9D326AC8B912219ACF0A062708C39BDE265DC071A7A198`; delta
  `+1,555,968 B` (`+8.693%`), still below 20 MB. No full xUnit run or formal performance claim.
- Local framework-dependent `.NET tool` pack succeeded (`3,132,369 B` nupkg);
  `DotnetToolSettings.xml` exposes only `tscs`, with `tscs-watch.dll` packaged as the shared
  in-process implementation dependency.
- Real final-AOT probe under a stripped PATH with `DOTNET_ROOT` removed passed: initial output
  matched the baseline cold compile; invalid edit preserved both outputs via `noEmitOnError`;
  rollback resumed emit with `written:1,unchanged:1`; identical rewrite reported
  `written:0,unchanged:2`; real `CTRL_C_EVENT` exited 0 with `=== watch stopped snapshots=4 ===`
  and empty stderr. The only child process was OS `conhost.exe`; no `dotnet` or `tscs-watch`
  child existed.

## Evidence and remaining boundaries

Independent evidence is under `artifacts/night/hostA/20261230-cli-watch/` with separated
`inputs/`, `baselines/`, `outputs/`, `baseline/` and `logs/`: see
`artifacts/night/hostA/20261230-cli-watch/README.md`, `summary.json`, and final probe
`outputs/watch-project/run-20261230-220616/evidence/probe-result.json`. Failed probe-harness
attempts and the initial pre-fix cohort failure remain preserved in place.

The integration intentionally does not expose standalone Watch's `--incremental`,
`--incremental-local`, `--emit`, `--events` or `--debounce-ms` switches through the official CLI,
nor source-file watch, output deletion or `.tsbuildinfo`. AOT growth is a measured release-budget
consideration (`+1.56 MB`, `+8.69%`); Linux/macOS AOT was not run. Standalone Watch keeps its
existing incremental fallback and safe-emit behavior.
