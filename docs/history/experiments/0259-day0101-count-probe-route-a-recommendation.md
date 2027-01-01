# Experiment 0259: day0101 zero-log Route A/B count probe and Route A recommendation

> Integration provenance (2027-01-01): migrated from the `j03-perf` uncommitted final Route A series; originally Experiment 0249 on that branch, renumbered to 0259. Combined integration is Experiment 0262.

- Date: 2027-01-01 (Asia/Shanghai). Base HEAD: `8500b3e` (`docs: record rc6 v0.6.0 final gate results`).
- Status: **Count-only diagnostic decision accepted; Route A recommended for the next implementation round. Temporary probe source was fully reverted and never committed.** No product or test change is retained. Route B's member-index and completed-relation-pair subroutes are rejected on counts; its `ContainsIdentity` scan-reuse child passes its count gate but is deferred because Route A passes and the preregistered tie-break prioritizes Route A. No timing, performance sampling, profiler, GC dump, EventSource, AOT publish, full xUnit, network, configuration change, commit, push, tag, release, or version change was used. No performance claim is made.

## Scope and probe construction

- This follows the Route A/B pre-gates in `artifacts/jan/perf/round1-performance-lead.md` sections 6-7. The temporary probe used a thread-static counter slot aggregated once at process end, with no per-event logging and no timer. Exact argument-vector duplicate detection used reference-identity element equality behind a 500,000-distinct-vector cap; the cap was not reached.
- Temporary instrumentation covered `Symbols.cs` instantiation-key build/cache/retained characters, `TypeResolver.cs` interface-resolution keys/member scans/identity-scan visits, `TsType.cs` instantiation identities/argument vectors/relation pairs/relation-family strings/polymorphic-this probes, `BundledLibraryLoader.cs` library-query concatenations, and `DeferredTypes.cs`/`TypeResolver.cs` copied argument arrays. A temporary targeted xUnit driver ran each input through `LargeStackExecution`, `ProjectLoader.Load`, and `Compiler.CompileProject(..., emit:false)`, then emitted one final JSON summary through TRX output. All temporary source and test edits were removed with `apply_patch`; post-revert source diff was empty.
- Two frozen zBench3 pack inputs were copied read-only into isolated `artifacts/jan/count/inputs/`. Each ran serially in its own test process:

| Input | Files | Bytes | Digest | Result |
| --- | ---: | ---: | --- | --- |
| `v4-classic-outer` | 90 | 856,776 | `A89DA9D41559DF338CA511273B9CBEA052E8F2CB99F4E304321D4E42D1BD371E` | 2 diagnostics; 1/1 targeted test passed; input digest unchanged |
| `classic-plus-coerce-types-only` | 91 | 857,134 | `B4D1E593B661A15A47D5FA7A1DC87269395ED599B3A8E76C5037C065F9B93864` | 2 diagnostics; 1/1 targeted test passed; input digest unchanged |

- Offline restore used only the local NuGet cache as a filesystem source; the offline single-node build used `--no-restore -m:1 -nr:false` and completed with 0 warnings / 0 errors. The diagnostic Core build hash was `343888F77B3434EC0B051BB2B07843059E8DC0E66C91527FAAF047377622096A`; it is a probe artifact, not a candidate or release binary.
- Evidence: `artifacts/jan/count/count-summary.md` (all 46 raw counters plus derived decisions), `artifacts/jan/count/trx/v4-classic-outer.trx` (SHA-256 `A78B1343156AF7163CECD33B40E029A6DF3619AFDF35CCED936B2C4E0BDC57EE`), and `artifacts/jan/count/trx/classic-plus-coerce-types-only.trx` (SHA-256 `4FC9ACDDF92AC8BD23158C41118A07548BF2ADFC6FDA9FCE44C390C944B4FA71`).

## Route A evidence and decision

| Preregistered count | `v4-classic-outer` | `classic-plus-coerce-types-only` | Gate reading |
| --- | ---: | ---: | --- |
| Newly constructed key chars (interface + instantiation full/part + library query + relation family) | 123,794,167 | 118,620,654 | Both far above 32,000,000 |
| Retained canonical full-key chars | 51,870,035 | 49,810,875 | Both above 16,000,000 |
| Retained cached key-part chars | 19,047,538 | 18,263,234 | Additional retained payload |
| Exact duplicate argument-vector slots | 376,753 / 907,907 (41.50%) | 361,884 / 871,490 (41.53%) | Large share; absolute count below 1.5M, but two stronger gates already pass |
| Argument-vector cap | not saturated; 0 skipped | not saturated; 0 skipped | Exact duplicate measurement complete |

- Instantiation-key work dominates construction: 337,865 / 323,375 full key builds produced 66,853,367 / 63,995,244 chars; 342,560 / 328,174 part builds produced 39,079,272 / 37,440,123 chars. Cache hits were 607,534 / 586,747 out of 947,383 / 912,106 full-key calls; part-cache hits were 230,525 / 219,657.
- `BeginLibraryQuery` still constructed 16,425,168 / 15,800,163 chars over 1,346,315 / 1,295,002 calls, while only 1,219 / 1,235 unique module keys were retained. This is the second priority after instantiation keys.
- Interface-resolution key strings (1,246,284 / 1,196,236 chars over 62,646 / 60,334 calls) and relation-family strings (190,076 / 188,888 chars over 11,669 / 11,599 builds) are secondary; they should not be bundled into the first implementation slice.
- Instantiation identity capture saw 626,676 / 601,545 identities and 907,907 / 871,490 argument slots; exact duplicate detection found 308,990 / 296,621 repeated vectors occupying 376,753 / 361,884 duplicate slots, with 317,686 / 304,924 distinct vectors retained by the probe.
- **Decision:** Route A passes its pre-gate and is the recommended next direction. Start with exact, collision-free instantiation-key representation/shared immutable argument vectors, then the query-key composite `(kind,name)`; keep interface-key and relation-family changes out of that first slice.

## Route B evidence and rejected/deferred subroutes

- **Rejected - member index/provisional lookup:** `FindDeclaredMembersByKey` ran only 26 times and scanned 38 member declarations on each input. Non-active inherited lookups were 0; provisional lookups totaled 706 with 14 active hits and 692 misses. These are far below the 1,000,000 scans / 100,000 non-active re-resolution gates and too small in absolute volume to prioritize.
- **Rejected - completed relation-pair memo:** 10,588 / 126,792 = 8.35% and 10,560 / 125,296 = 8.43% repeated completed pairs, below both the 15% share and 100,000 repeat gates. Active recursion hits were 13,212 / 13,127 and remain distinct from completed-pair reuse.
- **Deferred - `ContainsIdentity` scan reuse:** 1,929,851 / 2,707,422 = 71.28% and 1,905,442 / 2,659,536 = 71.65% repeated composite-node visits, with distinct visited nodes 777,571 / 754,094 and 242,569 / 233,601 top-level scans. This child clears the >1M visit and >=20% repeat gate, and 242,565 / 233,597 calls came from `ContainsPolymorphicThis`. It is not rejected, but it is not selected this round because Route A also passes and the preregistered tie-break prefers Route A's retained-byte target without adding result caches.

## Boundaries

- Counts are deterministic operation counts from a temporary CoreCLR diagnostic build, not timings, allocations, or AOT measurements of frozen `rc6-g2`. Probe overhead may affect runtime/GC but is not used as evidence; no performance or memory claim is made.
- The two inputs are the frozen zBench3 positive pair only. They are not the nine-case Zod gate, wide `v4/classic/index.ts`, blind105, official949, TypeNeg60, R6 check/emit, or the 1,104-artifact comparison. The count driver checked only functional completion with two diagnostics; it did not claim diagnostic byte parity.
- Duplicate argument vectors mean exact reference-identity element sequences; it does not assert structural type equality or authorize merging distinct type objects. Any Route A implementation still needs exact key equivalence, collision negatives, immutable sharing, and full correctness gates before any performance discussion.
