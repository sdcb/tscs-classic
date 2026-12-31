# Experiment 0213: day1231 p06-lsp snapshot diagnostics cache and long-session completion regression

- Date: 2026-12-31 (Asia/Shanghai), day1231 / p06-lsp.
- Status: **Accepted narrow candidate migrated into `p06-anchor`.** Source, test and record
  content were migrated from the read-only `p06-lsp` worktree without changing the candidate
  logic; targeted verification was rerun in this tree before the item commit, and the combined
  full gate is recorded in Experiment 0216. Original `p06-lsp` evidence remains provenance;
  no push, release, tag, version change, deployment change, network access, subagent, goal, or
  cross-thread message was used.
- Provenance: base `30e7774`; pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` 29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Read-only prior records
  were Experiments 0149, 0179 (lspTailD), and 0181 (editorOKD), plus the corresponding ignored
  sibling evidence under `../d31-lspTailD/artifacts/night/lspTailD/`, `../d31-editorDayD/`,
  `../d31-scopePatchD/artifacts/night/scopePatchD/runs/g1/`, and
  `../d31-anchor/artifacts/night/scope-audit-v2/`.

## Problem and deterministic attribution

Experiment 0179 bounded overlay-only snapshot layer depth by inserting an empty
`SnapshotFileSystem` view instead of retaining stale data layers. That removed growing
`O(session depth)` layer traversal, but every `SnapshotFileSystem.GetDiagnostics()` call still
walked the remaining immutable chain, built five fresh `HashSet` unions plus a query dictionary,
and LINQ-sorted an empty query array. `IncrementalSemanticSession` and `ProjectAnalysis`
check `NotCapturedQueryCount` more than once within a generation and do not need a full
diagnostics record for those checks.

The `editorOKD` eight-arm latency table remains descriptive only and is not pooled or reused as
a formal threshold. This round attributes only repeatable structural work: repeated immutable
capture-count unioning and avoidable diagnostics-object allocation on the same generation. It
does not attribute a new P95 effect without a fresh quiet-host measurement.

## Candidate

- `SnapshotFileSystem` now stores the five distinct captured-observation union counts on each
  immutable data layer. Each new data layer computes only newly introduced keys against the
  prior chain; an empty view inherits the cached counts from its captured data head. This keeps
  the distinct-union semantics of the previous five sets without re-unioning every layer on
  each diagnostics read.
- `GetDiagnostics()` returns those cached counts plus this view's own lazy not-captured query
  state. It avoids allocating a deduplication dictionary and query array when no physical
  fallback query exists, while preserving sorted distinct queries and repeated-query counts
  when fallback occurs. Empty query results remain read-only.
- Internal hot checks use a direct `Interlocked` read of `NotCapturedQueryCount` instead of
  materializing `FileSystemDiagnostics` at three `ProjectSnapshot` checks and the corresponding
  `IncrementalSemanticSession` / `ProjectAnalysis` checks.
- Each overlay view retains its own lazy fallback state; explicit disk refresh still creates a
  fresh captured root. No mutable query dictionary is shared between generations.

### Rejected or not taken

- Rejected: returning the exact previous `SnapshotFileSystem` instance for an overlay-only
  update. Its mutable fallback query state would leak between generations; Experiment 0179's
  per-view isolation requirement still applies.
- Rejected: caching one mutable `SnapshotFileSystemDiagnostics` object and returning it across
  later physical fallback queries. Such a cache would serve stale query counts or race with
  lazy recording; the candidate caches only immutable captured counts and reads current-view
  fallback state each time.
- Not taken: flattening/copying all five captured maps per update. It scales with project input
  size and is not necessary for this narrow change.
- Intermediate test correction retained: the first authored regression expected two distinct
  `fileExists` keys, while the fixture's root layer also records the directory path in that
  category, yielding the correct union of three. The failed `lifecycle.trx` is preserved; the
  corrected expectation passed in `lifecycle-r2.trx` (**12/12**). No product behavior was
  weakened for that correction.

## Deterministic allocation comparison

An immutable two-module fixture under `artifacts/night/lsp/inputs/fixture/` was used by the
standalone probe compiled against separate frozen baseline and candidate Core assemblies.
Both processes performed two warmup updates, then 96 overlay updates and repeated public
diagnostics reads. No elapsed time was recorded as a performance result.

| Measurement | Baseline `C9431324…846D61` | Candidate `AB89198B…468899` |
| --- | ---: | ---: |
| 1,024 repeated diagnostics reads, run 1 / run 2 | `5,341,184 / 5,341,184 B` | `163,840 / 163,840 B` |
| Allocated bytes per repeated diagnostics read | `5,216 B` | `160 B` |
| 96 overlay updates with three diagnostics checks, run 1 / run 2 | `22,671,872 / 22,274,856 B` | `21,345,896 / 21,269,616 B` |
| Repeated-read checksum | `16,384` | `16,384` |
| Update checksum | `5,712` | `5,712` |

Both runs ended at generation 98 with module count 2, file count 3, captured counts
`files/exists/dirs/fileEnums/dirEnums = 3/3/14/1/10`, and `notCapturedQueryCount=0`, with
identical query lists. The repeated diagnostics allocation is exact across repeats; total
update allocation varies across processes and is recorded only as a deterministic observation,
not a timing benefit.

## Verification

- Offline single-node Release builds (`-m:1 -nr:false`, shared compilation disabled): 0 warnings
  / 0 errors for Core, LSP and tests; Native AOT candidate `B441BBBBA0BF4ED752D21EF98F9C4E28466F592665D601FF7D3ED59448FE3CE9`,
  19,947,520 B, `Version 0.5.0`.
- Targeted cohorts, exact TRX and stdout counts excluding all skipped rows: snapshot/session
  boundary **105/105**, semantic incremental **37/37**, LSP/stdio/cancel **39/39**, core
  project-analysis query **27/27** = **208/208 executed passed, 0 failed, 0 skipped**. The
  lifecycle class repeated **12/12**. All runs were targeted; no full xUnit suite was run.
- Real stdio regressions: the existing four-generation
  `RealStdioProtocol_IncrementalLocalModeSkipsConnectedDependentsPreservesQueriesAndColdDiagnostics`
  and cancellation tests passed in the LSP cohort. New
  `RealStdioProtocol_LongSessionCompletionOverlayDiskRefreshAndCancellation` passed in 799 ms
  using one long-lived stdio process: 33 overlay document versions with completion labels,
  repeated completion, disk model refresh seen through an unopened dependency, an open main
  overlay remaining topmost after a disk main write, `$/cancelRequest` returning `-32800` on a
  1,200-line filler generation, completion recovery with the refreshed member, clean shutdown,
  and no `Compilation failed` stderr line.
- R6 on the fresh Native AOT candidate: Vue **33**, Hono **39**, routing-controllers **0**,
  ts-essentials **0** diagnostics in both check and emit; all four check/emit projections match
  the read-only day11 `g0` baseline, with zero changed or regressed output. Direct-Go artifact
  audit: **922/922** byte-identical files (**461** JS + **461** maps), 0 missing, 0 extra,
  0 changed, 0 regressions; `allAnchorsClean=true`, `allCheckAndEmitEquivalentToBaseline=true`,
  `allArtifactsMatchGo=true`, `noNewRegressions=true`.
- `git diff --check` reported no whitespace errors.

## Evidence layout

In the original `p06-lsp` workspace, independent evidence is under `artifacts/night/lsp/`, with
inputs, baselines and outputs separated. Independent evidence for the migrated and combined
run is under `artifacts/night/a1/` (Experiment 0216); no sibling evidence or prior artifact was
modified.

- `inputs/fixture/`: immutable allocation-probe project inputs.
- `baselines/`: frozen baseline Core/LSP binaries, baseline probe build, and
  `allocation-baseline.json` / `allocation-baseline-r2.json`.
- `outputs/probe/`, `outputs/allocation-candidate.json`, `outputs/allocation-candidate-r2.json`:
  candidate probe build and measurements.
- `outputs/trx/`: raw targeted TRX logs (`lifecycle.trx` retained failure,
  `lifecycle-r2.trx`, `long-session.trx`, `snapshot-cohort.trx`, `semantic-incremental.trx`,
  `lsp-cohort.trx`, `project-analysis-query.trx`).
- `outputs/r6/publish/bin/tscs.exe`, `outputs/r6-check-default/`, `outputs/r6-emit-default/`:
  fresh AOT candidate and R6 runs.
- `outputs/comparisons/r6-audit.json`, `r6-audit.txt`: check/emit equivalence, direct-Go and
  baseline artifact comparison.
- `scripts/`: allocation probe source, AOT build command, R6 runner and audit script.

## Remaining

No formal performance claim, quiet-host completion P95 rerun, or full xUnit gate was performed.
The unchanged per-update `ProjectLoader.Load` and graph capture noted by Experiment 0149 remain
open, as do the known Vue/Hono diagnostic residuals. Cached counts remove repeated diagnostics
union work but do not promise any specific wall-clock or P95 change on another host.


