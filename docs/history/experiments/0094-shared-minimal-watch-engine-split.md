# Experiment 0094: shared minimal Watch engine split

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night4

- Status: **Accepted final hostD packaging/size split — integrated as `c903cd4`.** This is the night4 renumbering of read-only source hostA Experiment 0082. It extracts the existing Watch host into library `tools/Watch/Core/TypeScriptCS.Watch.Core.csproj`, makes `tools/Watch` a thin `tscs-watch` wrapper, makes the CLI reference only the shared library, adds minimal non-incremental `RunProjectWatchAsync`, updates all four identity manifests/tests and documentation, and preserves standalone `--incremental`/`--incremental-local` behavior.
- Source provenance: `../n31-hostA/docs/history/experiments/0082-shared-minimal-watch-engine-split.md` and read-only source evidence `../n31-hostA/artifacts/night/hostD/20261231-watch-shared-engine/`. Cross-references renumbered; technical content preserved. HostD source changes were applied byte-for-byte (new files and modified sources/tool/tests identical to read-only sibling working tree, except developer-guide links renumbered to 0091–0094).
- Night4 integration context and contract documentation: `README.md` and `docs/developer-guide.md` now document the official CLI `-w/--watch` project contract (tsconfig-only options, TS6370 conflicts, safe default emit, `--noEmit`, Ctrl+C last-snapshot exit code, single-project boundary, no incremental/build/.tsbuildinfo) and the shared Watch.Core assembly backing it while standalone Watch extra modes remain tools-only.
- Independent night4 targeted verification: offline single-node restore/build 0 warnings / 0 errors; CLI Watch/WatchFollowup/HostSyntaxReuse/HarnessSafety cohort **36/36** TRX `artifacts/night/night4/runs/targeted-hostD/trx/hostD-targeted.trx` SHA-256 `87EFD490A69B57AA71D30A16C456DE6E0DFE3FE899898ABAFF5B294C1CE87249`; Conformance selfcheck **37/37** log `runs/targeted-hostD/conformance-selfcheck.log` SHA-256 `DA126FAD3574C33597E5810C5948D36B9C72DC80C2DD0BE9AB841B01D9968F91`; final hostD source/code integrated as `c903cd4` (docs commit follows without code change). Combined night4 gate and independent CLI/identity/package/Ctrl+C/AOT probes are recorded in Experiment 0095.
- HostA historical boundaries: the remaining `+887,808 B` over pre-Watch comes from required snapshot/watcher/syntax-reuse/safe-emit closure; Windows AOT only, no Linux/macOS AOT or formal performance claim. Night4 measures the new combined AOT in Experiment 0095.

## Retained source record (read-only provenance)

Date: 2026-12-30 night 1231 (Asia/Shanghai)

- Worktree / branch: `n31-hostA` / `night/n31-hostA`; hostD packaging/size follow-up to 0091–0093.
- Starting HEAD: `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; fixed Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Change

- Extracted existing Watch code into library `tools/Watch/Core/TypeScriptCS.Watch.Core.csproj`
  (same `TypeScriptCS.Watch` namespace and type names). `tools/Watch` is now a thin
  `tscs-watch` Exe wrapper; CLI references only the library.
- Added `Program.RunProjectWatchAsync` for CLI and standalone default/emit modes. Its reachable
  graph has no incremental-session references, so Native AOT trims those standalone-only paths;
  `RunAsync` retains `--incremental`/`--incremental-local` behavior.
- Updated the four candidate identity lists/tests to the new runtime dependency
  `TypeScriptCS.Watch.Core.dll`; reflection tests load the shared library while process/smoke tests
  continue to launch the `tscs-watch` wrapper.

## Verification

- Offline single-node Release builds: **0 warnings / 0 errors**.
- Targeted Watch/CLI/Harness cohort **60/60**; Conformance selfcheck **37/37**; complete Watch
  smoke `WATCH_SMOKE_PASS` (`snapshots2500=3`, `snapshots100k=2`, `peakGrowthMiB=17.8`, including
  `ctrlc-initial-exit`). All default, emit, incremental, fallback, reflection watcher and
  cancellation tests retained.
- CLI publish/package contains `TypeScriptCS.Watch.Core.dll` but no `tscs-watch.exe`, `tscs-watch.dll`,
  `tscs-watch.deps.json` or `tscs-watch.runtimeconfig.json`; local nupkg is `3,095,927 B` and
  DotnetToolSettings still registers only `tscs`.
- Native AOT: **18,786,816 B**, SHA-256
  `852F39287375ABC53BBCEFFA35D6EB1948CC565DA35392C7242D3E4EC3D1999F`; versus hostC
  `19,456,512 B`, **-669,696 B (-3.442%)**; versus pre-Watch `17,899,008 B`, **+887,808 B
  (+4.960%)** (improved from +8.702%).
- Local offline `dotnet tool install --tool-path ... --source <local packages> --no-http-cache`
  installed only into the hostD artifact path. Installed tool `--version` (0.4.0), `--help`
  (contains `-w/--watch`), single compile (out/a.js) and real `tscs --watch` edit -> TS2322 ->
  recover -> Ctrl+C exit 0 all passed; no global tool installed.
- Candidate identity probe passed for both PowerShell scripts, Conformance and Harness:
  `TypeScriptCS.Watch.Core.dll` is listed and every digest changes when only that DLL is tampered.

## Evidence and remaining boundaries

Independent hostD evidence is separated under
`artifacts/night/hostD/20261231-watch-shared-engine/{inputs,baselines,outputs,scripts}`; see
`README.md`, `summary.json`, `outputs/identity-shared/identity-result.json` and
`outputs/tool-runs/installed-watch/probe-result.json`. HostC baseline evidence remains untouched.

The remaining `+887,808 B` over pre-Watch comes from required snapshot/watcher/syntax-reuse/safe
emit closure. Windows AOT was exercised; Linux/macOS AOT, full xUnit and formal performance claims
were not run. No commit, push, release, version, deployment or network change was made.
