# Experiment 0093: CLI Watch `--checkers`, identity manifests and packaging exploration

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night4

- Status: **Accepted hostD review-fix round — retained provenance.** This is the night4 renumbering of read-only source hostA Experiment 0081. It preserves the `--checkers 2` TS6370 rejection, the identity-manifest tamper regressions and the rejected low-risk MSBuild paging probes that motivated the shared-engine split (Experiment 0094).
- Source provenance: `../n31-hostA/docs/history/experiments/0081-cli-watch-checkers-identity-package-review.md` and read-only source evidence under `../n31-hostA/artifacts/night/hostC/`. Cross-references renumbered; technical content preserved. The historical intermediate runtime dependency `tscs-watch.dll` was replaced by `TypeScriptCS.Watch.Core.dll` in final hostD; night4 independently verifies the final four-tool identity manifests and tamper sensitivity in Experiment 0095.
- Night4 integration context: `CommandLineOptions.CheckersSpecified` and the four payload manifests/tests are migrated exactly in `c903cd4`; Conformance selfcheck **37/37** includes `tool-payload-includes-managed-watch-assembly`.
- Independent night4 targeted verification: offline single-node restore/build 0 warnings / 0 errors; CLI Watch/WatchFollowup/HostSyntaxReuse/HarnessSafety cohort **36/36** TRX `artifacts/night/night4/runs/targeted-hostD/trx/hostD-targeted.trx` SHA-256 `87EFD490A69B57AA71D30A16C456DE6E0DFE3FE899898ABAFF5B294C1CE87249`; Conformance selfcheck **37/37** log `runs/targeted-hostD/conformance-selfcheck.log` SHA-256 `DA126FAD3574C33597E5810C5948D36B9C72DC80C2DD0BE9AB841B01D9968F91`; final hostD source/code integrated as `c903cd4` (docs commit follows without code change). Combined night4 gate and independent CLI/identity/package/Ctrl+C/AOT probes are recorded in Experiment 0095.

## Retained source record (read-only provenance)

Date: 2026-12-30 night 1231 (Asia/Shanghai)

- Worktree / branch: `n31-hostA` / `night/n31-hostA`; hostC review/fix pass over the uncommitted
  0091/0092 candidate.
- Starting HEAD: `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; fixed Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## HOLD review blockers reproduced

1. `--checkers 2` was parsed and discarded, so `WatchCommand` could not reject it. On a clean
   project the 0092 AOT stayed in Watch, printed snapshot 1 and wrote `out/a.js` instead of
   exiting 1 with TS6370.
2. The candidate identity lists in `eng/real-projects.ps1`, `eng/vscode-check.ps1`,
   `tools/Conformance/ConformanceRunner.cs` and `tools/Harness/RobustnessRunner.cs` omitted the
   newly required runtime assembly `tscs-watch.dll`. Tampering only that DLL left all four
   `payloadDigest` values unchanged; real-projects fresh-build comparison would also miss it.

Evidence: `outputs/pre-fix/checkers-2/checkers-result.json` and
`outputs/pre-fix/identity-3/identity-result.json` under the hostC evidence root below.

## Fixes

- `CommandLineOptions.CheckersSpecified` records `--checkers`; `WatchCommand` returns TS6370 for
  it while non-Watch CLI behavior remains accepted/no-op. Tests cover both paths.
- All four payload manifests include `tscs-watch.dll`. Conformance selfcheck exercises
  `BuildToolPayload` inclusion and tamper detection; `HarnessSafetyTests` adds the matching
  robustness payload regression.
- No Core semantics, Watch incremental modes, CLI option contract or public APIs changed in this
  round.

## Verification

- Offline single-node Release builds: **0 warnings / 0 errors**.
- Targeted new/related tests **7/7**; Conformance selfcheck **37/37**; original relevant cohort
  **59/59**; complete Watch smoke **WATCH_SMOKE_PASS** (`snapshots2500=4`, `snapshots100k=2`,
  `peakGrowthMiB=16.0`, including `ctrlc-initial-exit`).
- Post-fix identity probe: all four tools include `tscs-watch.dll` and every digest changes on
  a watch-DLL-only tamper.
- Final hostC AOT: `19,456,512 B`, SHA-256
  `6E9C3F5D0D34FC241739EC5766F0B34636600B08B48F5E0C7AE108A153579FD9` (same size as 0092,
  hash changed by `--checkers` rejection). Real AOT `--checkers 2` exits 1 with TS6370, empty
  stderr and zero writes.
- Installed-tool check: no `tscs` on PATH, no global/local dotnet tool named `tscs`; pinned SDK
  11.0.101 is present. No network installation was attempted.

## AOT/package exploration and rejected experiments

An ILCompiler map probe at `outputs/aot-map-probe/` measures only 66,398 B of Watch assembly
method code and 77,894 B of incremental-related Core method code (185/321 methods) while the
AOT delta versus the pre-Watch 17,899,008 B baseline is 1,557,504 B (`+8.702%`). Most growth is
the reachable Core capture/observation/emit closure plus metadata and dispatch tables; a full
shared-library/minimal-engine split has bounded code-size upside and high layout risk because
`tools/Watch/Program.cs` contains the nested watcher/loop, reflection tests load
`tscs-watch.dll`, and smoke paths assume the current output layout.

Two low-risk MSBuild metadata attempts to drop the independent `tscs-watch.exe`/deps/runtimeconfig
from CLI publish are retained under `outputs/msbuild-filter-probe/` and were rejected:
`Private=false` also removed the runtime `tscs-watch.dll`; an explicit reference/publish include
did not propagate that DLL to a fresh publish output. No brittle SDK target was retained.

Recommended follow-up design: extract minimal project-watch engine (`WatchEmitter`, watcher
reconcile, snapshot/emit/diagnostic loop) into a library project, keep standalone incremental
modes in a thin `tscs-watch` wrapper, and call a dedicated non-incremental entry from CLI so
Native AOT can trim incremental-only code; measure actual AOT delta and rerun all Watch/smoke
processes before adopting.

## Evidence and boundaries

Independent evidence is separated under
`artifacts/night/hostC/20261231-cli-watch-review2/{inputs,baselines,outputs,scripts}`; see
`README.md`, `summary.json`, `outputs/aot-map-probe/method-size-summary.json` and the two probe
JSON pairs. Prior hostA/hostB evidence was read-only and untouched. No full xUnit, non-Windows
AOT, formal performance, commit, push, release, network, version or deployment change occurred.
