# Experiment 0195: day1231 vueRealD real Vue incremental raw observations

Date: 2026-12-31 (Asia/Shanghai), day1231 / vueRealD
- Migration note: migrated from read-only sibling `d31-dayProofD`; renumbered 0187→0195. Documentation-only reference observations; renumbered 0187→0195.

- Audit note: docs-only record of frozen sibling evidence `artifacts/night/vueRealD/`;
  no product, test, tracked-document or evidence file was changed, and no build or test was
  rerun while recording it.
- Status: **Descriptive protocol PASS (`formalClaim=false`), no performance claim.** The
  fixed build and three fixed Vue scenarios passed every correctness/protocol gate; the
  latency and allocation figures remain raw paired observations only.

## Actual version

- Product base: `3996e7e95a05c670de0c2284afd7b3a21ebe258f`, tracked worktree clean; 239
  Core source files, source-tree SHA-256
  `451C6278456E1D3A7B132010E247AFC0B309AFB879B7E7CE137445191A9D1E7C`, empty delta
  `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`.
- Fixed oracle: `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Observer payload: single-file probe SHA-256
  `7538A3FB74F48180EB2D3240A5F6C704AFBA027287A214DD5F93C3436856F453`; transport ZIP
  `A1C1A540166AB0D746D37481DB6BCEE248A78663D71F756B76D50BCF20ECFDB0` (`39,244,982` B).
- Run host: the record's machine label is `3800X`; the actual CPU reported by the worker
  precheck is AMD Ryzen 9 5950X 16-Core Processor.

## Inputs

- Frozen Vue R6 input: 615 files, tree SHA-256
  `F1E0576289D4BE987A742F0A5770BE303920CA13B347ACAFAC69D54ECF4A30F3`; deterministic
  edit sequence SHA-256
  `4B7D59B192A63B4FF86D7AC794CD99ECE5FF4921E54C57C205C01EE06EF71497`.
- Scenarios: `css-vars-stable`, `make-map-stable` and `make-map-api-break`. Edits are
  in-memory overlays over a copied input tree; the tree digest was unchanged before and
  after the worker run.

## Limits and statistical boundaries

- Protocol: 2 warmup pairs plus 7 measured pairs per scenario (6 warmup and 21 measured
  pairs total), seed `20261231`, single serial worker, alternating cold-first/local-first
  order with scenario-index offset; baseline certification precedes warmups.
- Only `SemanticIncrementalSession.UpdateForDiagnosticsAsync` is inside `Stopwatch`.
  Baseline setup/certification, forced GC, normalization, verification, disposal and JSON
  serialization stay outside the timer. Allocation is a process-wide
  `GC.GetTotalAllocatedBytes(precise: true)` delta, not RSS or peak working set.
- Percentiles are nearest-rank (`sorted[ceil(p*n)-1]`) over 7 measurements; p95 is
  therefore the maximum of 7 values. There is no confidence interval, significance test or
  formal performance claim, and fixed-order serial sampling cannot justify a speedup
  statement.
- Worker controls: `3000 s` timeout, process/job memory caps `2048/4096 MiB`, CPU quiet
  threshold `<=20%`, and zero target processes before launch and after exit.
- Cold callbacks are actual checker-entry observations; the local arm keeps a certified
  session and applies the local incremental path. Actual callback counts, proxy-reported
  counters and certified cold references must agree; this is separate from host/watch/LSP
  behavior.

## Failures and rejected attempts

- Remote result finalization attempt 1 failed because a PowerShell array expression
  concatenated included-root names; no ZIP was created and benchmark evidence was not
  modified. Parenthesizing the names and retrying on the same evidence root succeeded.
- Initial source-tree verification returned `passed=false`: its `bin`/`obj` exclusion
  rule counted 19 generated snapshot entries (239 live sources versus 258 entries). The
  corrected r2/r3 checks found 239/239 matching source files and zero source differences.

## Observations

| Scenario | Decision / local reuse | Checked/skipped | Actual callbacks local / cold (project/bundled/total) | Diagnostics / libraries | Latency p50 / p95 ms (cold -> local) | Allocation p50 MiB (cold -> local) | local/cold p50 latency |
| --- | --- | --- | --- | --- | --- | --- | ---: |
| `css-vars-stable` | `Incremental` / `true` | `1/258` | `14 (1/13/14) / 163 (127/36/163)` | `41 / 36` | `18020.391 / 18628.058 -> 143.761 / 244.316` | `15653.385 -> 83.333` | `0.008` |
| `make-map-stable` | `Incremental` / `true` | `1/258` | `28 (1/27/28) / 163 (127/36/163)` | `41 / 36` | `18047.292 / 18142.129 -> 137.758 / 211.498` | `15653.379 -> 84.142` | `0.008` |
| `make-map-api-break` | `Incremental` / `false` | `124/135` | `163 (127/36/163) / 163 (127/36/163)` | `58 / 36` | `17838.824 / 18014.912 -> 17714.659 / 18003.543` | `15653.455 -> 15636.343` | `0.997` |

- All 6/6 warmup and 21/21 measured pairs passed exact diagnostic content/hash/count
  equality, actual-callback parity with session statistics and certified baselines, and
  exact 36-library set and full-order equality. The two stable scenarios applied local
  reuse; the API-break scenario did not (`localReuseApplied=false`) and kept cold-level
  163 callbacks. Pairwise local-below-cold counts were `7/7`, `7/7` and `4/7`.
- The worker exited `0`, did not time out or exceed memory caps, left `0` target
  processes, and took `1331.9 s` with peak process/job memory `328,486,912 / 382,398,464` B.
  CPU noise samples were `[9,10,7]` before launch, `[2,6,5]` after exit and `[3,4,4]` at
  final check (max 10%, 6% and 4%). All `106` pre-existing entries at the remote root were
  preserved.

## Remaining

- The result covers only this build, frozen Vue input and three deterministic single-file
  edits. It excludes session initialization, baseline certification, copying,
  serialization, watch/LSP/emit, other projects and a freshly integrated product.
- No r6 check/emit, 922-artifact comparison or full xUnit gate was repeated for this
  record, and no acceleration claim is made.
