# Experiment 0261: day0101 Route A minimal first step - exact partitioned instantiation keys

> Integration provenance (2027-01-01): migrated from the `j03-perf` uncommitted final Route A series; originally Experiment 0251 on that branch, renumbered to 0261. Combined integration is Experiment 0262.
>
> Public API note: `InstantiationKey` is a new public type and `TypeAliasLinks.Instantiations` changes from `Dictionary<string, TsType>?` to `Dictionary<InstantiationKey, TsType>?`. External consumers using string-keyed instantiations must migrate; all in-repository consumers were updated to the exact key type.
>
> Test hash-coverage limitation: collision tests use one synthetic shared hash through the internal `Create(..., hashOverride)` seam and compare equal-key hashes. They verify exact-part equality and dictionary non-aliasing under equal hashes, but do not exhaustively validate production hash distribution, arbitrary collision sets, or any performance/allocation claim.

- Date: 2027-01-01 (Asia/Shanghai). Base HEAD: `8500b3e` plus documentation-only Experiments 0259 and 0260.
- Status: **Accepted local minimal Route A first step.** The single target is the instantiation-key hot path identified by count/count2. Offline single-node build (`--no-restore -m:1 -nr:false`) passed with 0 warnings / 0 errors; 79/79 targeted xUnit passed; fixed Go, frozen rc6 baseline, and the final offline candidate matched functionally on both frozen Zod inputs. Temporary count probe was withdrawn; no AOT, full xUnit, performance sampling, profiler, network, configuration, version, commit, push, or release change was made. No performance claim is made.

## Adopted change

- Added immutable public `InstantiationKey` in `src/TypeScriptCS.Core/Semantic/Symbols.cs`, retaining the complete canonical argument-part strings as metadata, using a deterministic hash only for bucket selection, and comparing full part count and ordinal strings on every equality check. `ToCanonicalString()` reconstructs the exact legacy `length:part;` string only for compatibility/tests and is not used on the compile path.
- `BuildInstantiationKey` now creates the exact partitioned key directly instead of concatenating a full key string. The 256-slot thread cache, `ClearInstantiationKeyThreadCache`, part text/cycle/depth rules, dictionary insert/remove sites, fallback paths, and active stack lifetimes are preserved. InterfaceSymbol, ClassSymbol, TypeAliasSymbol, resolver active frames, and `TypeAliasLinks.Instantiations` now carry the exact key type; no query-key, interface-key, relation-family-key, or argument-vector edits were bundled.
- Hash-only/truncated equality remains rejected. Collisions resolve through full exact part comparison.

## Permanent tests

- `tests/TypeScriptCS.Tests/ZodInstantiationKeyWriterTests.cs`: existing exact format checks now assert `ToCanonicalString()`; permanent counterexamples cover length-prefix/split boundaries (`["ab","c"]` vs `["a","bc"]`), delimiter-bearing parts, full metadata access, defensive copy against mutable input, and equal-hash/different-part keys in a dictionary.
- `tests/TypeScriptCS.Tests/CheckerThreadStaticLifetimeTests.cs`: adapted existing weak-reference, cache-array/entry reuse, clear-to-null and value-reuse assertions to exact key equality; no cache-lifecycle assertion was removed.
- Targeted classes `ZodInstantiationKeyWriterTests`, `TypeAliasLinksAlignmentTests`, `CheckerThreadStaticLifetimeTests`, `ZodKeyInstantiationBoundTests`, `CircularInlineMappedTupleDepthRegressionTests`, `CircularTypeParameterDefaultRegressionTests`, `MapperInstantiationWave11Tests`, `TypeResolverObjectCacheTests`, `TypeResolutionCachingWaveTests`, and `LazyInterfaceMemberResolverRegressionTests`: **79/79 passed**, 0 skipped/failed.

## Functional and count evidence

- Fixed Go `tsgo.exe` (`28FF1FEF…36E5`) and frozen rc6 `tscs.exe` (`FE7002D0…0431DC02`, 20,064,768 B) were compared with the final offline candidate (`tscs.dll` SHA-256 `E77D50F048A949A87FE6E7F5CA9500680DFA36FB5A3FDCEC4764C064587474C7`; Core DLL `3D87869C7680BC164A5B600C395F224B7065B208EF7D1FFF3C8BD5E4105A3548`) on the two isolated frozen Zod inputs. All three tools had exit 2, identical stderr, identical LF-normalized stdout, and 2 diagnostic lines per input; raw stdout differed only CRLF/LF. Isolated input digests matched their read-only sources before/after. Evidence: `artifacts/jan/routeA/functional-summary-final.json` and `raw-final/`.
- Temporary zero-log/no-timer count probe under attached 1,536 MiB process+Job and 40 s envelopes measured both inputs (`emit:false`, 2 diagnostics each, exit 0, no timeout/OOM): `InstantiationKeyCalls` 947,383 / 912,106; key objects built 337,814 / 323,375; part build characters 39,113,276 / 37,395,699; retained key entries 271,420 / 260,872; retained part slots 368,192 / 353,851; canonical full-key serialization calls **0 / 0**.
- The old count2 full-key build character stream (66,853,367 / 63,995,244 chars) is no longer constructed. Cache calls were unchanged; the 256-slot key hit/build split shifted by 51 on the first input with identical hit+build sum, while exact equality and functional parity passed. Part characters vary slightly with runtime identity-hash decimal length; these are operation counts, not timing or heap-byte evidence. Full details: `artifacts/jan/routeA/routeA-summary.md`, `trx/routeA-v4-classic-outer.trx` (`1894F91E…858CF2B`), `trx/routeA-classic-plus-coerce-types-only.trx` (`7C68AE12…D720242`). Probe source was reverted; post-revert build/tests/functional checks passed.

## Rejected / deferred

- Rejected: hash-only or truncated keys, which cannot satisfy exact collision equality.
- Deferred to separate rounds: query-key composite changes, interface-resolution key tokens, relation-family strings, and `TypeInstantiationIdentity` argument-vector sharing, to preserve single-hotspot attribution.
- `TypeAliasLinks.Instantiations` public dictionary key changes from `string` to exact `InstantiationKey`; external consumers were not migrated in this isolated tree.

## Boundaries

- Only the two frozen positive Zod inputs and the listed targeted tests were executed. Blind105, official949, TypeNeg60, R6/1,104 artifacts, full xUnit, and AOT remain governed by frozen rc6 evidence and were not rerun. No full-gate or performance claim is made.
