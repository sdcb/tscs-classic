# Experiment 0197: day1231 tailMemNew bounded snapshot-layer memory observation

Date: 2026-12-31 (Asia/Shanghai), day1231 / tailMemNew
- Migration note: migrated from read-only sibling `d31-dayProofD`; renumbered 0189→0197. Documentation-only allocation/lifecycle observations; renumbered 0189→0197, no performance claim.

- Audit note: docs-only record of frozen sibling evidence `artifacts/night/tailMemNew/`;
  no product, test, tracked-document or evidence file was changed by this audit.
- Status: **Focused memory/protocol observation PASS, with R6 gate evidence; no
  performance claim.** The candidate bounded warm snapshot layers to two in a synthetic
  LSP fixture, while the control grew and reset after GC. Product source remains an
  uncommitted working-tree change in the evidence workspace.

## Actual version

- Base HEAD: `9ca0cf7bddacf7581c6fb85502fcd7ba6663c970`, with one modified tracked source,
  `src/TypeScriptCS.Core/Session/ProjectSnapshot.cs`; its working blob is
  `e43891125b38954c18dda2f685d64aa7f553fadd` (exact match to the sibling migration blob),
  with diff blob `fe5985bad1b987d122769d35f49feba596979ba1`.
- Candidate AOT: `Version 0.5.0`, SHA-256
  `0ED72DBDE68F36A5BD0392C5B81A9536DC48F239562B655DBB435A02F692531D`; candidate Core DLL
  `0BD3B9E9544B0F7C7F996B9B424D481EF103C91DE33C7AEBA7FD5B4C82706319`, versus prepatch
  Core DLL
  `CFB6EC02930A980F65BE3869A3F584B72AD92B3E4C0B37E113296519BAD1D591`.
- Fixed oracle: clean `typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe`
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Run host: actual CPU is AMD Ryzen 9 5950X.

## Inputs

- Synthetic minimal LSP fixture: `tsconfig.json` (167 B), `src/main.ts` (100 B) and
  `src/extra.ts` (32 B). It is not a real Vue project.
- Each 320-edit stdio run sent `didOpen=1`, `didChange=320`, watched-file events `=2` and
  `didClose=1`; both arms recorded 654 protocol lines, 328 sent and 326 received messages.
- Inputs, baselines/prepatch control, candidate outputs and analysis remain in separate
  evidence paths; each workspace compared unchanged after the run.

## Limits and layer distinctions

- The stdio run is a serialized LSP host check of published diagnostics, lifecycle and
  checkpoint layer counts; it does not measure checker callback totals. The direct probe
  inspects live layer depth and GC collection of snapshots separately. Neither `heapBytes`
  value is process RSS or peak working set, and candidate/control heap ranges overlap.
- This establishes bounded layer retention and GC reachability for the synthetic fixture;
  it does not establish a general memory or speed improvement, real-Vue behavior, or
  coverage outside this fixture. No timing claim is made.

## Failures and rejected attempts

- Layer-probe r2-r4 passed semantic/layer assertions but their weak-reference collection
  check was rooted in the instrumentation JIT frame. r5 moved disposal and GC observation
  into separate no-inline frames and passed. All rejected probe outputs are retained.
- The first targeted xUnit TRX reused a combined Restore/Build output before test SDK
  imports were available. A clean Build to a fresh r2 path passed `137/137`.
- The first AOT launch inherited an overlong `PATH`, so `cmd` rejected vcvars expansion.
  A trimmed-path r2 launch built successfully.

## Observations

- Targeted xUnit result: `137/137` passed, `0` failed, `0` skipped (not a full xUnit run).
  All protocol, counter, clean-exit, unchanged-workspace, layer-bound, cold-reset and GC
  checks passed.
- Candidate stdio run: all ten warm checkpoints held exactly `2` layers, initial cold was
  `1`, later cold resets were `1`, close was `0`, and warm GC heap readings ranged
  `7,094,495-7,438,159` B. Control warm layers grew through
  `4,14,54,104,161,162,41,80,64,81`, resetting to `1` on cold and `0` on close, with warm
  heap range `7,218,055-7,746,019` B. Both exited `0`, left no new LSP PID, had zero server
  errors and preserved the workspace.
- Direct probe: candidate warm layer count was `[2]`; control warm depth ranged `2-162`;
  both returned to layer depth `1` in cold phases with zero fallback diagnostics, then
  restored the expected TS2322/empty diagnostics. Initial, current and retired snapshot
  collection checks passed, fresh-snapshot-after-release passed and the workspace was
  restored.
- R6 check/emit after the focused pass: four projects had zero added or same-position
  changed diagnostics; check/emit counts moved Vue `42->41` (one removed TS2353) and Hono
  `45->40` (five removed), with `0` diagnostics in routing-controllers and ts-essentials.
  All `922` emitted artifacts (`461` JS + `461` maps) were byte-identical to both fixed Go
  and the preserved baseline, with no new regression.

## Remaining

- The snapshot-layer change is recorded as an independent uncommitted candidate, not as a
  merged release or performance result. No full xUnit suite or performance claim is made.
