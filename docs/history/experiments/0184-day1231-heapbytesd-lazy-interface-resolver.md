# Experiment 0184: day1231 heapBytesD HOLD of direct hash key and lazy interface member resolver

Date: 2026-12-31 (Asia/Shanghai), day1231 / heapBytesD
- Migration note: migrated from read-only sibling `d31-zHeapD`; renumbered 0170→0184 and upstream 0169→0183. The description of `negative-interface-lazy3` is corrected to ordinary generic inheritance; the earlier `recursive heritage` wording was inaccurate.

- Status: **Accepted independent candidate; uncommitted.** Experiment 0183's direct
  128-bit hash-key candidate is placed **HOLD / rejected for this branch** and the source
  is restored to `0e57150` semantics before applying a separate optimization that changes
  neither public contracts nor instantiation key structure.
- Provenance: clean base `0e57150b23b4c9e2f94453c297d96db4190b0da7`; pinned
  `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed oracle
  `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Final candidate
  binaries: `tscs.exe`
  `F2B5CE0249319399AB61C8E96386A647D3568621E093CF057DB57B724167BC8E`,
  `tscs.dll` `34BFBC07584A391A7CFDF1FEB959DC6FE101BEBC7B968D0708838F0CB740F2F7`,
  `TypeScriptCS.Core.dll`
  `EDB9D217EC3FB6738DB12144FA0027E0FECCD942A8393A25F5E833FE0C48FF2C`.
  Evidence root: `artifacts/night/heapBytesD/`, with inputs, Go baselines, candidate
  outputs, work trees, xUnit/R6 runs and backups separated. No subagent, goal,
  cross-thread message, network, cleanup/deletion of prior evidence, push, release,
  version/tag, deployment or full xUnit run occurred.

## HOLD and restoration of Experiment 0183

- Review identified two blocking risks in the 0183 compact-key experiment: a direct
  128-bit hash makes cache-key equality probabilistic rather than exactly matching the
  canonical string key on collision, and changing `TypeAliasLinks.Instantiations` from
  `Dictionary<string, TsType>` to `Dictionary<InstantiationCacheKey, TsType>` changes a
  public contract. The candidate is therefore not accepted here.
- The complete rejected source change, including
  `src/TypeScriptCS.Core/Semantic/InstantiationCacheKey.cs`, is preserved at
  `artifacts/night/heapBytesD/backups/rejected-hash-key.patch` (28,450 B, SHA-256
  `A8EF79C3486D4AE3E0DA5C3E1B62F59898B1825170EDD5BC63DCBB3A1E7688BF`), with file hashes in
  `backups/rejected-hash-key.manifest.json`. All five source files were restored with
  `apply_patch` to `0e57150`; the Experiment 0183 document and `artifacts/night/zHeapD/`
  evidence were left untouched.

## Quantitative allocation diagnosis on restored base

- Restored `0e57150` under the unchanged 1536 MiB process+Job / 40 s gate reproduced the
  failures: `classic-plus-coerce-types-only` OOM at 21.65 s, peak 1,234,350,080 B; full
  `v4-classic-outer` OOM at 25.97 s, peak 1,234,067,456 B; Go exited 2 with its expected
  diagnostics. Inputs are independent copies of the zOuterD/zExpandD cases (digests
  `8A1B420E…978F7`, `987E48CD…39516`, etc.).
- Temporary scalar instrumentation (removed from final source; preserved as
  `backups/HeapBytesDiagnostics.instrumented.cs` and
  `backups/allocation-instrumentation.tracked.diff`) measured the minimal input at check
  end: 328,631 `ObjectType` instances, of which 204,039 were interface objects; these
  allocated 146,908,144 B in `CreateObjectType` (average ~720 B, max 752 B) and held
  1,647,217 resolver references. Only 18,409 of 204,039 interface objects (9.0%) ever
  resolved members (18,482 attempts). The wasteful allocation was therefore one captured
  local-function closure plus seven resolver delegates per interface instance, even when
  the member table was never read.
- Instrumented restored-base minimal check ended at managed 1,156,405,760 B, committed
  1,176,813,568 B, allocated 5,677,910,744 B. The candidate's outer checkpoint was
  1,119,635,712 B managed with 342,098 `ObjectType`s and 212,386 interface objects; a
  matching base outer checkpoint was not captured.

## Accepted optimization: lazily materialized interface member resolver

- `InterfaceSymbol.CreateObjectType` no longer creates a local function closure and seven
  `Func` delegates. It constructs the existing **public** `ObjectType` constructor with
  no delegates and passes an internal owner marker through an internal init-only
  property. `ObjectType` keeps one private reference; on first member/table/base/
  polymorphic-this access it replaces the marker with a single internal
  `InterfaceObjectMemberResolver` state object holding the resolved member cache and
  `this` binding.
- `ObjectType`'s public constructor signature and all public types remain unchanged. The
  new `IObjectMemberResolver` is internal. Existing `Properties`/signatures/base/flags
  getters route through the state object while preserving provisional sentinel handling,
  recursion guards, merged-interface resolution, active `this` binding registration and
  cache behavior. No cache is cleared, no key structure is changed, and no public member
  is added/removed.
- Instrumented minimal input after the optimization: interface object allocations
  146,908,144 B -> 68,557,104 B (-78,351,040 B; max 752 -> 336 B); resolver references
  1,647,217 -> 218,944 (exactly 204,039×7 removed; remaining are unrelated object
  resolvers); managed heap 1,156,405,760 -> 1,074,145,472 B (-82,260,288 B); committed
  1,176,813,568 -> 1,090,445,312 B (-86,368,256 B); allocated bytes 5,677,910,744 ->
  5,588,726,832 B. Full outer diagnostic checkpoint: managed 1,119,635,712 B, interface
  allocations 71,361,696 B, 19,110/212,386 interfaces resolved. These are allocation
  diagnostics only, not a performance claim.

## Gates and retained negative evidence

- Final no-instrumentation binary, serial under unchanged 1536 MiB Job / 40 s, passed all
  six Zod inputs with input unchanged and normalized stdout exact to fixed Go (exit 2 /
  two diagnostics each): `v4-classic-outer` 17.26 s / peak 1,208,373,248 B;
  `classic-plus-coerce` 16.85 s / 1,190,903,808 B; `classic-plus-coerce-types-only`
  18.30 s / 1,164,992,512 B; `classic-plus-coerce-string` 14.99 s / 1,139,056,640 B;
  `classic-plus-coerce-number` 15.40 s / 1,152,778,240 B; `classic-plus-compat`
  14.96 s / 1,142,398,976 B (`runs/final/`).
- Explicit `negative-interface-lazy3` (ordinary generic inheritance in the file named
  `recursive-heritage.ts`—no recursive type—plus index-value mismatch, merged interface
  member mismatch and polymorphic-this value mismatch) passed 4/4 diagnostics with
  normalized stdout exact to Go (`runs/final/negative-interface-lazy3.json`). Two earlier
  negative inputs are retained unchanged: one exposes the pre-existing missing TS2411
  interface index/property check (3 candidate vs 4 Go diagnostics; no TS2411 emission site
  exists in the restored baseline), and one exposes pre-existing `Callable` alias wording
  in the target display (5/5 counts and locations, non-exact wording). Neither was used
  to weaken acceptance.
- Targeted single-node xUnit on the final candidate: **127/127** interface/member/this/
  heritage/generic/Zod/parallel/thread-static cohort
  (`runs/xunit/interface-lazy-final.trx`), zero failed/skipped.
- Final R6 check/emit: Vue 42 / Hono 40 / routing-controllers 0 / ts-essentials 0,
  matching mainline Experiment 0168; all four emit projects produced **922/922** artifacts
  (461 JS + 461 maps) byte-identical to fixed Go and to night14
  (`r6-check-final/`, `r6-emit-final/`, `runs/r6-mainline-comparison-final.json`). The
  original night14 audit `runs/r6-audit-final.json` remains `allGood=false` because its
  older Hono-45 template was not edited; its per-project Go/night14 artifact comparisons
  are all exact.

## Rejected/remaining

- Rejected: Experiment 0183 direct hash-key equality and public `Instantiations` key-type
  change (HOLD patch preserved); cache clearing; and any hard-coded diagnostic/OOM
  workaround. No key structure was modified by this candidate.
- Remaining: changes are uncommitted for integration; no full xUnit, performance claim,
  commit, push, release, version/tag or deployment was performed. Historical R6 residuals
  (Vue 42 / Hono 40), the old night14 Hono-45 audit mismatch, and pre-existing negative
  TS2411/`Callable` wording residuals remain.
