# Experiment 0179: day1231 lspTailD snapshot-layer allocation and lifecycle attribution

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / lspTailD.
- Migration note: migrated into anchor history from read-only sibling `d31-lspTailD`; renumbered from 0169 to 0179; original sibling evidence paths remain read-only provenance.
- Status: **Accepted narrow candidate in the working tree; targeted and applicable R6
  equivalence checks passed.** No commit, push, release, deployment configuration change,
  network access, subagent, goal, cross-thread message, full xUnit run, or formal performance
  claim was made.
- Provenance: base `0e57150`; pinned `typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Read-only inputs
  were the day1231 `editorOKD` report/metrics/raw arm outputs, Experiment 0149/0150,
  Experiment 0168, the night14 gate scripts/results, and the `rel050-rc050` version records.

## Problem and attribution

The single descriptive `editorOKD` ABBA BAAB run reported four adjacent `day1 / v0.5.0`
completion P95 ratios of `1.212447`, `1.128586`, `1.328764`, and `1.236840`, while the
unchanged Go control ratios were mixed and noisy. Re-reading the existing arms without
pooling samples or adding a significance claim shows a stronger deterministic fingerprint:

- The callback telemetry is generation-identical: every arm has 4 `Baseline`, 1030
  `FullRebuild`, the same `GraphCaptureUnsupported`/`SessionIneligible`/`parse-errors`
  sequence, and the same normalized sequence SHA-256. A checker-decision change is not the
  explanation.
- Existing post-timing `heapstat` files contain 2 `SnapshotFileSystem` objects in every
  `v0.5.0` arm versus 1,032 in every `day1` arm, with the same 2-versus-1,032 count for their
  `ConcurrentDictionary<SnapshotFileSystemQuery>` instances. Total reported managed heap is
  3.43–3.55 MB / 21.6–23.2k objects for `v0.5.0` and 6.43–6.46 MB / 86.5–86.6k objects for
  `day1`.
- In the raw completion rounds, `v0.5.0` early-20 and late-20 round medians stay near
  3.2–3.6 ms in all four arms. All four `day1` arms rise from roughly 2.1–2.4 ms early to
  4.0–5.1 ms late; each has its largest tail sample at round 81 (`16.87–17.92 ms`), with
  additional `16.51 ms` at round 94 and `19.29 ms` at round 92 in two arms. `v0.5.0` has only
  one sample above 6 ms (`8.02 ms`).

The mechanism is in the captured-base reuse path accepted in Experiment 0149.
`RecordingFileSystem.CreateSnapshot` always constructed a new `SnapshotFileSystem` layer,
even when an overlay-only update recorded zero new observations. Each such layer retained
`_previous`, so every edit added a retained empty layer. `SnapshotFileSystem.GetDiagnostics`
then walked the whole chain and allocated five union sets plus a query dictionary per call;
the incremental session calls it more than once per generation. This produces growing
`O(depth)` lookup/diagnostic work and retained objects without adding useful captures. The
old LSP path set `refreshFromDisk: true`, rebuilding a one-layer base each edit, so the dormant
layer problem was not triggered there.

## Local deterministic comparison against the fixed archive

`v0.5.0` was extracted from the repository tag (`72f6fe787ae566251707f9b1b1e8b2cb8f143c2a`)
using `git archive` into an isolated baseline path; its archive SHA-256 is
`5187393192619793C8F4A792E4820C8520C487D2AD0557152B0318DE6D6FFC68`. A standalone
driver compiled against both Core assemblies uses an immutable three-file fixture, two
warmup edits, then 96 in-memory `src/main.ts` overlay revisions. It records no elapsed time,
never writes the fixture, checks every overlay content hash/result (`semantic=True`), and
tests pre-cancelled update behavior (`cancel=True`).

| Run | Update route | Final chain depth | Total update allocated bytes (96) | Four-scan total bytes | Last four-scan bytes | Retained heap after full GC |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| v0.5.0 archive | refresh (old LSP route) | 1 | 27,408,048 | 1,016,832 | 10,592 | 7,276,168 |
| v0.5.0 archive | reuse (dormant API) | 97 | 24,290,720 | 2,208,768 | 35,168 | 7,449,808 |
| Current prepatch | refresh control | 1 | 27,402,416 | 1,016,832 | 10,592 | 7,277,080 |
| Current prepatch | reuse (day1 LSP route) | 97 | 24,285,552 | 2,208,768 | 35,168 | 7,463,040 |
| Candidate | reuse run 1 | 2 | 23,547,808 | 992,256 | 10,336 | 7,281,744 |
| Candidate | reuse run 2 | 2 | 23,547,040 | 992,256 | 10,336 | 7,271,280 |
| Candidate | refresh control | 1 | 27,293,200 | 992,256 | 10,336 | 7,276,696 |

The scan-allocation figures and layer metrics repeat exactly; total update allocation has a
small process variance (768 B across the two candidate repeats) and is reported only as a
deterministic allocation observation. The reuse route records zero entries in its new layer at
every step, while refresh records 27 captured entries in its first fixture layer, so the
reuse fix does not introduce a new physical fallback observation. The comparison also
isolates routing from compiler drift: `v0.5.0` and prepatch current have almost identical
allocations for the same route, while switching the same binary from refresh to reuse is
what grows the chain to 97.

## Candidate and rejected alternatives

In `src/TypeScriptCS.Core/Session/ProjectSnapshot.cs`, an observation-free
`RecordingFileSystem.CreateSnapshot` now returns a lightweight `SnapshotFileSystem` view
over the previous immutable captured-data head, using shared empty dictionaries. Views are
skipped when deriving a later data layer, so empty generations are not retained in the
lookup chain. Each view owns its lazy not-captured-query state; `GetDiagnostics` reports only
that view's runtime fallback state while unioning immutable captured observations from the
data chain. Explicit refresh still starts from a fresh captured root and keeps observing disk
changes.

- **Rejected:** returning the exact previous `_capturedBase` instance. Its mutable
  `NotCapturedQueries` state would be shared across generations, allowing an old snapshot's
  runtime query to contaminate a derived snapshot's diagnostics.
- **Rejected:** flattening/copying all captured maps on every update. That adds per-edit
  allocation proportional to project input size; sharing the immutable data head avoids it.
- **Not taken:** reverting Experiment 0149's captured-base reuse. The local refresh control
  still allocates more than reuse and re-records/reads inputs; the evidence attributes the
  tail/lifecycle issue to empty layer retention, which the narrow candidate removes without
  giving up that optimization.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, shared compilation disabled):
  0 warnings / 0 errors.
- New regression fact `OverlayOnlyUpdates_KeepLayerDepthBoundedAndIsolateFallbackState`:
  **1/1** (TRX SHA-256 `F1B0740FD9222905C1D6B6C9A5332FCDFB0102357BD0FC3F3E1CA358DCFB2A51`).
  Snapshot/layer cohort (lifecycle, overlay, capture-next, capture-dedupe, boundary probes):
  **75/75** (TRX SHA-256 `089B2A635F1537FBABD228DBB8D488630B9578B0CD91B98E98258493B01168C4`).
  LSP/semantic/cancellation cohort (`HostSyntaxReuseTests`,
  `ProjectAnalysisCancellationRegressionTests`, `LspSnapshotConsistencyRegressionTests`,
  `SemanticIncrementalLocalReuseTests`, `LspIncrementalDiagnosticsTests`): **63/63**
  (TRX SHA-256 `2556C32F4648C17FC607A381EA87DF99FDDDA127B0FA2656AC12FED835031E90`).
- Applicable R6 check/emit on a fresh Native AOT candidate (`4F42EF87…D4A983`,
  19,881,984 B): Hono **40**, Vue **42**, routing **0**, ts-essentials **0** diagnostics in
  both variants. Full-stdout comparison against the read-only night14 reference reports
  `allAnchorsClean=True`, `allInputsIdentical=True`, `allNoAddedDiagnostics=True`,
  `allArtifactsIdentical=True`, `noNewRegressions=True`; the five Hono removals are the already
  documented later integration delta relative to night14.
- Direct-Go artifact audit: **922/922** files byte-identical (461 JS + 461 maps), zero extra,
  missing, changed, or regressed artifacts versus the reference.

Independent evidence, raw probe JSON/TRX, logs and the full R6 comparison are under the
ignored `artifacts/night/lspTailD/` tree, separated into `inputs/`, `baselines/`, `outputs/`,
`scripts/`, and `logs/`. No retained old evidence or sibling tree was modified.

## Remaining

No formal performance claim or combined full correctness gate is made here. The original
`editorOKD` run remains a single descriptive eight-arm observation with Go-control drift.
A future isolated, pre-registered repeated run should confirm the removed tail/allocation
effect on the real warm-lab journey; this workspace pass did not run full xUnit or a formal
performance sample. The optimization bounds ordinary overlay-only growth; generations that
each introduce genuinely new physical observations still add data layers by design.
