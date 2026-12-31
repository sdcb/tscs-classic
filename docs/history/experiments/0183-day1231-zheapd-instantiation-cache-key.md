# Experiment 0183: day1231 zHeapD compact instantiation cache key for bounded Zod OOM

Date: 2026-12-31 (Asia/Shanghai), day1231 / zHeapD
- Migration note: migrated from read-only sibling `d31-zHeapD`; renumbered 0169→0183. This direct hash-key candidate is retained as a **rejected/HOLD** record only; its source was not integrated into the anchor.

- Status: **Accepted candidate; uncommitted for integration.** Starting from clean
  `0e57150` (Zod classic/schemas fixes already integrated), the bounded classic outer and
  minimal two-interface inputs now complete under the unchanged **1536 MiB process+Job /
  40 s** limits and match fixed Go's normalized stdout. No oracle, test, threshold or limit
  was weakened.
- Provenance: pinned `typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Final candidate
  hashes: `tscs.exe` `F2B5CE0249319399AB61C8E96386A647D3568621E093CF057DB57B724167BC8E`,
  `tscs.dll` `A17B6E84950967BB548B39B30D9FA261742EC29D8CC9473FB105EAAE9E8557A0`,
  `TypeScriptCS.Core.dll` `B3904BD86F6DDC1511DDFBEE5CB36C98904C916919952E9C978658AA398A8158`.
  All evidence is isolated under `artifacts/night/zHeapD/` with inputs, Go baselines,
  candidate outputs, work trees and run summaries separated. No network, subagent, goal,
  cross-thread message, cleanup/deletion, push, release, version/tag or deployment action
  was used.

## Bounded diagnosis of the zOuterD OOM

- The read-only `zOuterD` inputs were copied independently and digest-verified. The smallest
  failing input `classic-plus-coerce-types-only` has 91 files / 857,134 B and digest
  `8A1B420E74885B4BF83BF6643522D20F0F65C2B83C53354C917E9CED69F978F7`; it adds only the two
  coerce interface declarations to `classic/schemas.ts`. The full classic outer entry
  `classic/index.ts` input from `zExpandD` has 90 files / 856,776 B and digest
  `987E48CD29A3E3ABEC6FE32D3DCDD4E9F14184577BF168A72587DB516D639516`.
- Baseline `0e57150` under the 1536 MiB Job / 40 s gate reproduced the minimal failure:
  exit `-1`, `memoryLimitExceeded=true`, 0 diagnostics, 17.90 s, peak process
  1,236,455,424 B / Job 1,237,807,104 B. Go exited 2 with the two known
  `captureStackTrace` TS2339 diagnostics.
- Temporary scalar-only instrumentation (removed from final product source; preserved as
  `backups/ZHeapDiagnostics.instrumented.cs` and
  `backups/instrumented-v3.tracked.diff`) showed at the end of checking on the minimal input:
  managed heap 1,141.598 MB, GC heap 1,152.706 MB, committed 1,176.814 MB, gen2
  1,108.089 MB and fragmentation only 12.728 MB. A forced compacting GC reduced managed
  heap only to 1,137.831 MB (about 2.8 MB reclaimed), so the failure is retained live
  object pressure rather than collectible garbage that could be cured by clearing caches.
- The retained string footprint was large: 203,526 interface cache entries carried
  40,960,760 key characters and 6,483,020 display-name characters; 57,327 alias cache
  entries carried 8,767,044 key characters; 135,671 per-type canonical key-part strings
  retained 18,216,982 characters (max 2,694). `BuildInstantiationKey` additionally built
  327,853 strings totaling 64,461,073 characters. In contrast, the relation-bound property
  cache held 7,572 entries / 53,779 key characters, relation roots numbered 136,947, the
  active relation set peaked at 6 and the standalone `RelationCache` is not on this path.
  The heap is therefore dominated by the retained type graph and canonical key strings,
  with relation cache clearing neither effective nor safe.

## Accepted optimization

- Provenance: pinned `typescript-go` internal/checker/checker.go uses an xxh3-backed
  128-bit `CacheHashKey` for generic alias and interface instantiations. The C# candidate
  mirrors that compact-key direction in `Semantic/InstantiationCacheKey.cs` with a
  128-bit streaming structural hash over the existing canonical argument encoding.
- Interface `_instances`, class `_instances`, `TypeAliasLinks.Instantiations`,
  `ActiveRecursiveInstantiations`, and recursive alias active/diagnostic slot keys now use
  `InstantiationCacheKey` instead of materialized strings. `InstantiationKeyCache` becomes
  a shared object slot: legacy string-key tests still receive strings, while production
  caches box the 128-bit part hash only on types that actually populate the memo. The
  legacy `BuildInstantiationKey` string path and fixed-size thread-cache shell are retained
  for compatibility and lifetime tests; the compact path initializes the shell without
  retaining string entries. No cached instance, active-recursion guard, relation identity
  or cache `Clear` boundary was removed.
- The canonical recursion guards, cycle markers, type/alias/symbol identities, tuple flags,
  union/intersection member order and deferred-conditional materialization rules are the
  same as the string encoder. Changing cache-key representation preserves cache hits;
  clearing relation or instantiation caches was explicitly rejected because forced-GC
  evidence showed almost all heap was live and clearing would risk semantic/identity drift.
- Instrumented v3 after-check comparison on the minimal input: managed heap
  1,065.093 MB versus 1,141.598 MB (-76.5 MB), committed 1,084.563 MB versus 1,176.814 MB
  (-92.2 MB), and cumulative allocated bytes 4.537 GB versus 5.680 GB. The diagnostic build's
  observed peak Job dropped from 1,180.5 MiB baseline to 1,105.0 MiB (v3); all values are
  observational diagnostics, not a performance claim.

## Correctness gates

- Final no-instrumentation candidate, serialized under the unchanged 1536 MiB process+Job
  limit and 40 s timeout, passed all six Zod inputs with unchanged inputs and normalized
  stdout exact to fixed Go (exit 2 / two diagnostics each): `v4-classic-outer` 17.1 s,
  peak 1,201,491,968 B; `classic-plus-coerce` 14.9 s, 1,199,747,072 B;
  `classic-plus-coerce-types-only` 16.1 s, 1,154,256,896 B;
  `classic-plus-coerce-string` 14.8 s, 1,125,072,896 B;
  `classic-plus-coerce-number` 15.3 s, 1,146,060,800 B; `classic-plus-compat` 15.5 s,
  1,132,261,376 B. Summaries are under `runs/final-clean-quiet/`.
- One earlier first-run sample of the same final binary at `runs/final-clean/v4-classic-outer.json`
  hit the 40 s wall (40.307 s, no OOM) while unrelated concurrent compiler processes were
  active on the machine. It is preserved as a timing-boundary failure; the quiet serialized
  run above passed. Both observations are timing-limited samples and no performance claim
  is made.
- Targeted single-node xUnit: **43/43** cache/identity/thread-lifetime cohort
  (`runs/xunit/instantiation-targeted-final.trx`) and **76/76** extended instantiation,
  alias, mapper, heritage and relation cohort
  (`runs/xunit/instantiation-extended-final.trx`), zero failed/skipped. The first targeted
  run had one lifetime-shell failure before the compact path initialized the existing empty
  cache shell; its TRX is preserved and no test was edited or weakened.
- Final-binary R6 check/emit: Vue 42 / Hono 40 / routing-controllers 0 / ts-essentials 0,
  matching the known mainline `0e57150` counts recorded in Experiment 0168. All four emit
  projects produced **922/922** artifacts (461 JS + 461 maps) byte-identical to Go and to
  night14 (`r6-check-final/`, `r6-emit-final/`,
  `runs/r6-mainline-comparison-final.json`). The preserved original night14 audit
  `runs/r6-audit-final.json` remains `allGood=false` because its older template expects
  Hono=45 / old Hono stdout; it was not edited or relaxed, and its per-project artifact
  comparisons still report 922/922 exact.

## Rejected/staged observations and remaining

- Rejected: clearing semantic/relation caches to reclaim memory (only ~2.8 MB collectible,
  and clearing risks identity/semantic regressions); retaining the old materialized key
  strings; and storing three hash fields on every `TsType` (intermediate v2 added about
  27 MB; replaced by the shared one-slot memo). All staged versions and run summaries are
  retained under `artifacts/night/zHeapD/`.
- Remaining: product changes are intentionally uncommitted for integration; no full xUnit,
  performance sample, push, release, version/tag or deployment was run. Historical mainline
  residuals (R6 Vue 42 / Hono 40 diagnostics, older night14 Hono 45 baseline mismatch) remain
  unchanged. The compact key relies on the same 128-bit canonical-hash collision assumption
  as the pinned upstream `CacheHashKey`; no collision was observed and canonical identity
  guards were preserved.
