# Experiment 0260: day0101 count2 review follow-up, corrected member-index counts and Route A confirmation

> Integration provenance (2027-01-01): migrated from the `j03-perf` uncommitted final Route A series; originally Experiment 0250 on that branch, renumbered to 0260. Combined integration is Experiment 0262.

- Date: 2027-01-01 (Asia/Shanghai). Base HEAD: `8500b3e` plus prior documentation-only Experiment 0259. This is the independent review follow-up to 0259's HOLD.
- Status: **Count-only review blockers closed; Route A recommendation confirmed; 0259's member-index rejection corrected. No product or permanent test change was warranted or retained.** Temporary probe source was fully reverted with `apply_patch`; source/test diff is empty. No timing, performance sampling, profiler, GC dump, EventSource, AOT publish, full xUnit, network, configuration, commit, push, tag, release, or version change was used. No performance claim is made.

## Fixed Go, baseline, and candidate functional reproduction

- Verified fixed Go `tsgo.exe`: 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Verified frozen baseline a4-g1 `tscs.exe`: 20,044,800 B, SHA-256 `BB56A53CA8816D008F0C5F0F2496361D6915AB6CE0AFD48C3088CC96E5E01F37`.
- Verified frozen candidate rc6-g2 `tscs.exe`: 20,064,768 B, SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Three isolated frozen inputs were copied read-only and verified against their sources before and after all runs:

| Input | Files | Bytes | Digest |
| --- | ---: | ---: | --- |
| `v4-classic-outer` | 90 | 856,776 | `A89DA9D41559DF338CA511273B9CBEA052E8F2CB99F4E304321D4E42D1BD371E` |
| `classic-plus-coerce-types-only` | 91 | 857,134 | `B4D1E593B661A15A47D5FA7A1DC87269395ED599B3A8E76C5037C065F9B93864` |
| `negative-interface-lazy3` | 5 | 858 | `2479497920EACDB3697C49700A346278BBD06DCC5FEB08B7D06056FE2869EEEA` |

- The three tools were run serially on all three inputs with `--project <input> --pretty false` under attached Windows Job Objects, 1,536 MiB process and Job limits each, 40 s timeout, and no timeout/OOM. Evidence: `artifacts/jan/count2/repro/summary.json`, `repro/results/`, and `repro/raw/`.
- Results: all three tools exited 2 on every input; stdout was exact after LF normalization and stderr was exact; raw stdout differed only by candidate/baseline CRLF versus Go LF. Diagnostic lines were Go/baseline/candidate `2/2/2` on both Zod inputs and `4/4/4` on `negative-interface-lazy3`. **No product regression was reproduced, so no permanent product test or code change was added.**

## Count2 probe and bounded execution

- The temporary probe retained the 0259 Route A/B counters and added exact resolution keys, repeated provisional-query tracking, and shared instrumentation of both `FindDeclaredMembers` overloads. Evidence is under `artifacts/jan/count2/`; full counters are in `artifacts/jan/count2/count2-summary.md` and final TRX files `<case>-r2.trx` plus `stability-r2.trx`.
- Offline single-node build (`--no-restore -m:1 -nr:false`) completed with 0 warnings / 0 errors. Diagnostic Core DLL hash was `B782C3F407212BDBD1BD26636C1922DD2B3FB3ACBB22CB7C68869A6C17BAE88E` (probe artifact only).
- Every final count test process ran under `eng/process-tree-job.ps1` with `processMemoryLimitBytes=1610612736`, `jobMemoryLimitBytes=1610612736`, 40 s timeout, `jobAttachSucceeded=true`, `hasMemoryLimits=true`, `timedOut=false`, `memoryLimitExceeded=false`, `exitCode=0`; metadata is in `artifacts/jan/count2/runs/*-r2.job.json`.
- **Stability closed:** final warm fixture ran two measured compilations in the same process on separate fresh compile threads and matched **51/51 counters**, with 0 diagnostics each. The rejected initial cold fixture is preserved as `artifacts/jan/count2/trx/stability.trx`: its character-length counters differed because `RuntimeHelpers.GetHashCode` decimal digit lengths change for new identities, and the next cold check isolated intended process-global key-part cache warm-up. Thus the final equality check uses deterministic value-argument fixture content after one discarded warm-up; it is not thread/GC randomness. Rejected `stability.trx` remains recorded rather than erased.

## Corrected evidence and decision

- **Route A still passes:** all prior Route A counts are unchanged. New key characters are 123,794,167 / 118,620,654; retained full keys are 51,870,035 / 49,810,875; duplicate argument-vector slots are 376,753 (41.50%) / 361,884 (41.53%).
- **Member-index count corrected:** `RepeatedProvisionalKeyLookups` is **551 / 706 = 78.05%** on both positive inputs, with 155 distinct exact provisional query keys, 19,829 / 19,128 distinct exact resolution keys, no cap saturation, and 0 non-active inherited lookups. Both `FindDeclaredMembers` overloads together produced 706 calls scanning 5,178 member declarations (the earlier 38-scan figure counted only the ByKey path). The >=20% repeated-provisional-query OR criterion therefore **passes**, so 0259's blanket rejection of the member-index subroute was too strong and is superseded here. Absolute volume is small, so it remains lower priority than Route A.
- **Completed relation-pair memo remains rejected:** 10,588 / 126,792 = 8.35% and 10,560 / 125,296 = 8.43%, below 15% and 100,000 repeats.
- **`ContainsIdentity` reuse remains passing/deferred:** 1,929,851 / 2,707,422 = 71.28% and 1,905,442 / 2,659,536 = 71.65% repeated nodes over >2.65M visits.
- **Final direction:** Route A remains the recommended next implementation under the preregistered tie-break (A passes and adds no result caches). `negative-interface-lazy3` was counted as a low-activity control (8 distinct exact resolution keys, 3 relation pairs, 0 provisional lookups) and matched Go/baseline/candidate functionally with 4 diagnostics.

## Boundaries

- This is operation-count and functional-boundary evidence from a temporary CoreCLR diagnostic build; it is not timing, allocation, AOT, or performance evidence, and no performance claim is made.
- Counts cover only the two frozen positive Zod inputs and `negative-interface-lazy3`; no blind105, official949, TypeNeg60, R6 check/emit, 1,104-artifact audit, full xUnit, or AOT gate was rerun. Existing frozen baselines remain authoritative for those gates.
- Existing Experiment 0259 and its original evidence remain preserved; this record supplements and corrects its member-index interpretation without rewriting the historical record.
