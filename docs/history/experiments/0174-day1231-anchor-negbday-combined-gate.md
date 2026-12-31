# Experiment 0174: day1231 anchor negBday combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean code HEAD
  `5a4f36d8e1dd243c62e76fe74fcfdf0106caf409` passed the complete serial gate in
  `artifacts/night/day6/runs/g0` against read-only day5 `runs/g0` (`70a1b52`). Commit
  `5a4f36d` migrates negBday source, six Facts, and staged records 0172–0173; final
  documentation is recorded separately. No subagents, cross-thread messages, goals, network,
  cleanup/deletion of prior evidence, push, release, version/tag, deployment or weakened tests.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Migration: read-only sibling `d31-negativeD` uncommitted negBday slice (temporary sibling
  records 0155/0156) was migrated as Experiments 0172/0173 after renumbering to this history's
  next numbers. Template-literal index applicability, type-literal TS2411 self-index
  constraints, merged-interface TS2717/canonical TS2430 and the final same-`GenericSymbol`
  identity guard are all retained. Existing anchor zRelB recursive-heritage handling,
  enumBday and later review fixes were preserved; rejected TS2526 iteration and residuals stay
  recorded in 0172 without rewriting old evidence.

## Targeted validation and isolated counterexamples

- `NegativeD1231RegressionTests` **6/6**; expanded interface/index/heritage/enum adjacent
  cohort **116/116**. This directly rechecks merged TS2717 same-name generic declarations
  (different declarations reject; structurally identical declarations remain compatible),
  canonical TS2430, TS2411 and template-literal index applicability.
- Five independent identity probes copied as frozen inputs under
  `artifacts/night/day6/inputs/negBday/` ran at 1536 MiB process+Job / 40 s: Go and candidate
  normalized diagnostic output match **5/5**, including same declaration/different arguments
  TS2717, different-member cross-declaration TS2717, structurally same cross-declaration,
  same-declaration control and non-generic control; probe audit SHA-256
  `67834EA264FB61337FD256FCCEEFFFD144168B4C2DD85119C67ECB1B284C0CF1`.
- Revisited nine isolated cases with **1536 MiB process + 1536 MiB Job Object and 40 s wall
  timeout**:
  - Full Zod v4 `classic/schemas.ts`: Go **2**, candidate **2**, **2/2 exact blocks**,
    normalized stdout exact; observed 18,594.6 ms and peak Job 1,214,300,160 B (observation
    only). No timeout, memory exceedance or input mutation.
  - Reductions `sel-v4-pipe` and `reduce-v4-1848`: Go 6 / candidate 6 each, **6/6
    locations**, **5/6 exact blocks** each (known reduction wording retained).
  - Generic overload collision 2/2 and 30-direction matrix 27/27 location+code; recursive
    heritage positive 0/0 exact empty, negative 2/2 exact; identity stress 5/5 exact;
    safety 7/7 location+code (6/7 exact messages).
  - `runs/diagnostic-audit.json` SHA-256
    `6C2E41BE100DC9A421ABDBB54D37C376D9A824390A21846B001C69E4CA30A0CF`.
- Boundary: this is bounded isolated coverage, not a claim that all Zod configurations or
  outer CLI entry points pass; the separate outer-entry Zod OOM remains open. No performance
  claim is made.

## Authoritative combined gate `runs/g0`

- Day6 baseline pins SHA-256
  `F91B74D06165C7CC7C3FDC27ED6F0721420E6A5BB6C544ED9BE1C327D7E390D8`; input manifest
  `1226AFCD3429777433AE42E9CD4BB8E629EBEB758EDF8D672D0757CC05150765`; read-only day5 g0
  evidence manifest `A4532DA2AB639E1F10D3301EBB8208293B23BC5D0A2E49292EF112388ECC6734`
  (41 files). Script validation `runs/v01` parsed 0 errors, static pass, forbidden hits 0,
  guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, no shared compilation/build servers, offline
  NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `5a4f36d`.
- Single serial full xUnit **4,546/4,546** (`full.trx` SHA-256
  `A1CCDCD5339712EE418661EA961B9E7856B2CCEAF13018541629BC8B27CDC69E`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,905,024 B**, SHA-256
  `24AA115830BA9BCEA10F211084A4B2D731DE585029DC82C8A67C31607E3139BF`, reports
  `Version 0.5.0` (local rebuild hash, not a GitHub release attachment).
- Probes: matrix 9/9 day5-g0-identical (8/9 Go-exact with legacy `file-order`), emit 3/3
  day5-g0-identical, alias 6/6 equivalent; SHA-256s
  `5CDAAF5FF6F4A3F8C61B8E3557214DBC0D36F23297A10964F89E1C85EBC9EAE5`,
  `AF340A39C5BABE4C6F59F9E3280DAB9E20BD3BBA6013F07E64A4B36AFF6D658B`, and
  `F202DED79AEFD8B1939EF5F26945C8C3E387EADBA49D4CC72BBFC4A16D9A487E`.
- TypeNeg **45/60 → 49/60** Go-exact, candidate vs day5 `g0` exact **56/60**, changed set
  exactly four allowed targets, baseline exact **45/45** preserved, added diagnostics **4** /
  removed **1**, zero exact regressions:
  - `006-index-template-conflict`: adds `index.ts:2:7:TS2322`, candidate=Go exact, exit match.
  - `041-merged-conflicting-property-cycle`: adds `node.ts:6:25:TS2717`, candidate=Go exact,
    exit match.
  - `042-merged-heritage-property-conflict`: moves TS2430 from `node.ts:7:18` to canonical
    `node.ts:3:18`, candidate=Go exact, exit match.
  - `055-intersection-index-interface-source`: adds `index.ts:3:17:TS2411`, candidate=Go exact,
    exit match.
  Independent target audit SHA-256
  `92898A043FF0A72C9DBB44467D86311D25C5EB33F08D84B007DD1D81CA5C6ED6`; gate SHA-256
  `A8498B2EB606D0A1A0A0F5D689130E086C114D609CE34C3E40EC902B31467D06`.
- Blind105 strictly identical to day5 `g0`: **105/105** candidate/oracle/status projections,
  changed 0; statuses **70 pass / 19 fail / 16 skip**, raw stdout exact Go **77/89** (12
  executed mismatches, 16 skipped excluded, 0 one-sided); audit SHA-256
  `A018173A7E0A6676A5FE953AE46A425E243333C2BB3335FAACDA07A05F75F9BF`.
- Official949 strictly identical: **754 pass / 65 fail / 130 skip**, candidate projection
  **949/949**, changed/improved **0**, raw stdout exact **819/819** (130 skipped excluded);
  audit SHA-256 `2F1FDEF09F12C3F9FFF1FD505BF809A388600BB43E9297716030F39B3D0BCE7F`.
- R6 check/emit: Hono **40**, Vue **41**, routing-controllers **0**, ts-essentials **0**,
  strictly unchanged vs day5 `g0`; added/changed/removed diagnostics **0** in both variants
  (no new TS2411 or interface diagnostics). Full-stdout v3 flags all accepted
  (`noNewRegressions=true`, `allArtifactsIdentical=true`; SHA-256
  `9188EF3BC71D00C4EEAB862F8C6CE7C1A38A7FC2912CB510D98DF258B13FAC4F`), and direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps) with zero changed/regressed
  (audit SHA-256
  `688CDFFF14CD62166FE712A4FE84E05A4764BAC7441F60D01D07138B5C095B1D`).
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `B61DF4E3A1108B0E9AA5877EFEE2AF59DFEA3AC6D8D1D3F49D1FA2FBAC4E1ADA`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `D4EEA16A69ADD3F7DC2710FF40433BC8EA8356A42C5514BA6BFE34B055F62C1D`; round summary SHA-256
  `DF6ECCA56531B7B07DEF773B3B535FBC88F88C2D677EEB8CE777C055D0BF4A6E`; run log SHA-256
  `68EAED86524597E8C2A77268E5762D7944E78DBC0FA20B5887D7D1C2DC22D5D7`, exit **0**.

## Fresh observer/Hono and read-only evidence

- Observer and Hono acceptance helper rebuilt against integrated Core DLL SHA-256
  `575D1D46F21A531D1B4E1A30E621CB5C2388B6B64EC63246A2A1A64A9056D1CE`, 0 warnings/errors.
  Default 320-step suite **6/345/3,477** (report SHA-256
  `05DF90BFD006DEF4A84E8B61179E5476E5FE9ECA666D3FADEA97E6468C21E14D`); local suite
  **7/351/3,544** (report SHA-256
  `9C31A402A2D28CA2035109003FBE1D1793EBFEAF72FB08154B7BEE10C9AF2F56`).
- Hono six-generation: **6/6 PASS**, warm/cold diagnostics `40, 40, 40, 40, 41, 40`, 47-library
  order equal all six, cold checker callbacks 204 each and warm callbacks
  `204→63→32→12→203→203`, callback consistency true all six; report SHA-256
  `17AE5C2788F7BF210B705394AE2BA5594FAD4C1C6C1B41105ECC160B19492711`.
- Read-only day5 g0 hashes unchanged: executable `6FDE0AC7…FCE39099`, round summary
  `BA096539…CD2FFDAE`, adjacent audit `1BAF8402…3F5244D9A2`; evidence manifest passed all
  41 pins and the combined audit reverified the 212-file input manifest.

## Residuals

- No new regression was observed, so no rollback patch was required. Historical residuals
  remain: TypeNeg 49/60 (11 untouched mismatches), blind105 19 failures / 16 skips (12 raw
  mismatches), official949 65, R6 Vue 41 / Hono 40, legacy `file-order`, known reduction and
  overload wording, and the focused historical key-missing probe difference. Outer-entry Zod
  OOM remains open; only the bounded isolated full `classic/schemas.ts` and companion cases
  are verified here. No performance claim is made.
