# Experiment 0186: day1231 anchor lazyPairD combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean code HEAD
  `6c74fe18302926a910e2850b51c31deab202e3fb` passed the complete serial gate in
  `artifacts/night/day8/runs/g0` against read-only day7 `runs/g0` (`d71aa5e`). Commit
  `cd562d4` migrates rollD documents 0181–0182; commit `6c74fe1` migrates the frozen
  lazyPairD source/tests and records 0183–0185; final documentation is recorded separately.
  No subagents, cross-thread messages, goals, network, cleanup/deletion of prior evidence,
  push, release, version/tag, deployment or weakened tests.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Migration boundaries: rollD is documentation-only. `3800X` is the benchmark host label;
  historical host records identify the actual CPU as AMD Ryzen 9 5950X (16C/32T), not a
  literal Ryzen 7 3800X. zExpandD/zOuterD OOM/diagnostic observations remain the state of
  that candidate at that time. lazyPairD product and test files were frozen before migration;
  only the accepted lazy interface-member resolver is integrated. zHeapD Experiment 0169's
  probabilistic 128-bit hash key and public instantiation-key change remain **rejected/HOLD**
  and are not mixed into this change. The upstream wording for `negative-interface-lazy3` is
  corrected: its heritage is ordinary generic inheritance (despite the file name
  `recursive-heritage.ts`), with no recursive type.

## Targeted verification and AOT Zod boundary

- `LazyInterfaceMemberResolverRegressionTests` **5/5**; interface/inheritance/generic/
  polymorphic-this/parallel/thread-static/Zod/adjacent cohort **116/116**, zero failed/skipped.
- The first bounded attempt used the managed Release CLI and preserved a diagnostic timeout
  at `runs/v4-classic-outer.json` (40 s wall, no memory-limit hit, input unchanged);
  `classic-plus-coerce` completed at 39.1 s. These records are retained as the cold-JIT CLI
  boundary, not as the AOT acceptance result.
- The authoritative AOT bounded rerun in `aot-zod/` used **1536 MiB process + 1536 MiB Job
  / 40 s** on the final AOT candidate and passed all eight cases with `jobAttachSucceeded=true`,
  unchanged input digests, matching exit codes and exact LF-normalized stdout:
  - Six Zod cases `v4-classic-outer`, `classic-plus-coerce‑types-only`, `classic-plus-coerce`,
    `classic-plus-coerce-string`, `classic-plus-coerce-number`, `classic-plus-compat`:
    Go exit 2 / 2 diagnostics and candidate exit 2 / 2 diagnostics each; candidate elapsed
    15.7–17.6 s, peak Job 1.123–1.201 GB (observations only, no performance claim).
  - `negative-interface-lazy3`: Go exit 2 / 4 diagnostics and candidate exit 2 / 4 diagnostics,
    normalized stdout exact, confirming ordinary generic inheritance plus index-value,
    merged-member and polymorphic-this negatives without calling it recursive.
  - Original `classic/schemas.ts` gate retained: Go exit 2 / 2 diagnostics and candidate
    exit 2 / 2 diagnostics, normalized stdout exact, no timeout/memory exceedance/input
    mutation (16.1 s, peak Job 1.131 GB observed).
  - Per-case audit `aot-zod/runs/diagnostic-audit.json` SHA-256
    `B7BAE668658643B943DD380E43E2722B8E187ADE8028150D67F145FB49278BDD`;
    `allNormalizedStdoutExact=true` across all eight cases.

## Authoritative combined gate `runs/g0`

- Day8 baseline pins SHA-256
  `76821E5EA2DDE77569124083FEB08F2853CC1A330856B95ECDD7980352552E14`; input manifest
  `7CB996CC88A65AC9423D6F5427C70B1343E824D5090B2B97EA5FA3BAC3D3011E`; read-only day7 g0
  evidence manifest `CE237F5659D343034ED878B7477E9B2E9C31058A4F2EF3B3507779702996A75E`
  (41 files). Script validation `runs/v01` parsed 0 errors, static pass, forbidden hits 0,
  guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, shared compilation/build servers disabled,
  offline NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `6c74fe1`.
- Single serial full xUnit **4,561/4,561** (`full.trx` SHA-256
  `F690A3204E8031F66D9DB5617855D791ACBE84EA093B8CB53EE2504F884A2AA1`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,914,240 B**, SHA-256
  `51A00AF9D0F6ADC1C9C580A732BE7F73A7A0D83CE742D79B62571E7C7E82C3F3`, reports
  `Version 0.5.0` (local rebuild, not a GitHub release attachment).
- Probes: matrix 9/9 day7-g0-identical, emit 3/3 identical, alias 6/6 equivalent; SHA-256s
  `E6083DC0005C551D421AA5ABD344EA34C48E858FE458C124851BC527654B6B72`,
  `3C7D11D68583825F4EB141CD58B90B9AE1AA5275F8FE8A3090AFFA0D79037F2F`, and
  `F2D75A578838332E453C5A477F7CD59C899912CA2DED39E99851821596EC0CBC`.
- TypeNeg strictly unchanged: **49/60**, candidate vs day7 g0 **60/60**, +0/-0 diagnostics,
  0 exact regressions; gate SHA-256
  `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30`.
- Blind105 strictly identical: **105/105** candidate/oracle/status projections, changed 0;
  **70 pass / 19 fail / 16 skip**, raw stdout exact **77/89** (12 mismatches, 16 skipped
  excluded); audit SHA-256
  `FC69F2430AE3BCB3164F111E6604FBB278D501268476EB784928214C1900DC3A`.
- Official949 strictly identical: **754 pass / 65 fail / 130 skip**, projection **949/949**,
  changed/improved 0, raw stdout exact **819/819**; audit SHA-256
  `C597F505BCF23B9698C5E9A8638D785514FAC45AD4C65BEDFDF010F417A99D40`.
- R6 check/emit: Hono **40**, Vue **41**, routing-controllers **0**, ts-essentials **0**,
  strictly unchanged vs day7 g0; 0 added/changed/removed in both variants. Full-stdout v3
  flags accepted (SHA-256 `347F258B05C748464C0371747D2123661E54FEDFE21C1327EA466CF8C2A9E61F`);
  direct-Go **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed
  (audit SHA-256 `9D6E260C9BA49B54EFBCA87B8E43EB11D3916B8370BAAADA02F9C96F88BE3580`).
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `049E8BB7ECB54DD4BFA63CFF81AFE1A9E1DB3421A9A50990B02F5DAF67B2B7AA`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `22402D2373AF2CD328B5843860ED379A6715A4B65606C89342DC84789D8DDB88`; round summary SHA-256
  `2BFDBB745E20CD853E933F1A0ABD934E6293C5C5F384E30C1311AA521C912CB6`; run log SHA-256
  `2D06CA2F845EFAB177DEC15DDB1A0C912FE79F17D4A109E17F4D8876DB8C3EEC`, exit **0**.

## Preserved Vue reuse, observer and Hono

- Day7 Vue six-generation behaviour retained on the day8 candidate (`observations/vue-6gen`):
  five `Incremental/local` updates, actual callbacks **14/14/28/28/14**, shadow **0** every
  generation, **41** diagnostics every generation, 123 reused source files, cold/warm/library
  equality; summary SHA-256
  `983F5E316103DE1F4A7BB055FFD9803989F0148A22217FAB6309DC4823E14D8C`.
- Vue API break/recovery retained (`observations/vue-api-break-recovery`): each of six updates
  uses a single conservative **163**-callback pass (no doubled 326), shadow **0**, diagnostics
  58/41/149/41/45/41 with cold/warm/library equality; summary SHA-256
  `947A985BA8A52AA2E31CC342C052D27936182A0ED51D089D67AAD9CBC0828773`.
- Observer rebuilt against integrated Core SHA-256
  `C5A2CCA857BCDE947507DCE8355E65189F1FC9448BEAAD8DB082F7FEA9431092` (0 warnings/errors).
  Default 320-step suite **6/345/3,477** (report SHA-256
  `17F8070A39FE1992CCBF403D4E21E6E849C37072C9083AC2DAF8E0381FC2786B`); local suite
  **7/351/3,544** (report SHA-256
  `6A26436661DB6DD1558F6D1732957179D566EEB6733F13D698DDC0CB9286545E`).
- Hono six-generation **6/6 PASS**, diagnostics `40,40,40,40,41,40`, 47-library order equal,
  cold callbacks 204 each and warm `204→63→32→12→203→203`, callback consistency true;
  report SHA-256 `0D628F38405072103F5AE1DD7FB8500E14A8C1DBBABBC47A4D404E314BEFA510`.

## Residuals

- No new regression was observed, so no rollback patch was required. Historical residuals
  remain: TypeNeg 49/60, blind105 19 failures / 16 skips (12 raw mismatches), official949 65,
  R6 Vue 41 / Hono 40, legacy `file-order`, reduction/overload wording, focused historical
  key-missing probe difference, and outer-entry Zod memory boundary as historically recorded.
  Allocation figures are deterministic observations only; no performance claim is made.
