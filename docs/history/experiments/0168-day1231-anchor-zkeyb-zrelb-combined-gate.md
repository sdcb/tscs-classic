# Experiment 0168: day1231 anchor zKeyB + zRelB Zod stability combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean HEAD
  `72ccb99ef61d71cd099aa5e4bac4cc4fefc51834` passed the complete serial gate in
  `artifacts/night/day4/runs/f0` against read-only day3 `runs/e0` (`78fc694`). Commits are
  `3ffa805` (zKeyB + stages 0158–0161), `0a8bf51` (zRelB + stages 0162–0163), and `72ccb99`
  (coldPairD/zFull documents 0164–0167; no source taken from zFullD).
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No subagents,
  cross-thread messages, goals, network, cleanup/deletion of prior evidence, push, release,
  version/tag, deployment or weakened tests.

## Migration and isolation before the full gate

- zKeyB migrated canonical instantiation/receiver identity, bounded polymorphic-this caches,
  generic overload-holder collision repair, and the complete cache test while preserving the
  existing zodDefault overload-holder flag line (not duplicated). zRelB final migrated
  provisional recursive heritage handling, deferred type-argument constraint replay, circular
  base/alias handling, and the six review-followup Facts. Checker/TypeResolver overlaps with
  scopeB and blindB were merged explicitly; no source was copied from zFullD.
- Required isolated runs under **1536 MiB process + 1536 MiB Job Object limits and 40 s wall
  timeout** all attached the Job, left inputs unchanged, timed out/memory-exceeded zero:
  - Full Zod v4 `classic/schemas.ts`: Go **2**, candidate **2**, **2/2 exact blocks**, normalized
    stdout exact (`runs/v4-classic-schemas.json` SHA-256
    `BDC2937B6D07116F41C77468D2F8444349CF69748F54C03F5BEEE1B470BADBAB`); observed
    candidate 17,093.7 ms, peak Job 1,216,774,144 B (observation only).
  - Two reductions `sel-v4-pipe` and `reduce-v4-1848`: Go 6 / candidate 6 each, **6/6
    locations**, **5/6 exact blocks** each; only the known `classic/schemas.ts(90,15)`
    TS2552-vs-TS2304 `ZodReadonly` wording difference remains.
  - Generic overload collision Go 2 / candidate 2 (**2/2 locations+codes**; overload message
    elaboration differs) and 30-direction matrix Go 27 / candidate 27 (**27/27
    locations+codes**).
  - Recursive heritage positive Go 0 / candidate 0 exact empty stdout; negative Go 2 /
    candidate 2 **2/2 exact blocks**; identity stress 5/5 exact; safety counterexamples 7/7
    locations+codes (6/7 exact messages).
  - Per-diagnostic audit `runs/diagnostic-audit.json` SHA-256
    `041477E70A3918B9CC62026220F6BF2020E880A4A9A3C9430AE360E61D2FAF35`; no timeout,
    memory exceedance or input mutation occurred. zFullC's independent 9/9 comparison agreed
    with zFullB (`noNewRegression=true`), and this tree's independent numbers agree with both.
- zKeyB targeted **26/26** (`zKeyB-targeted.trx` SHA-256
  `B78F2F391CAD22495DEC39302F800EAC5FAB812C09309496B09EB5D86398FD81`); zRelB/heritage +
  this/overload + smoke targeted **40/40** (`zRelB-targeted.trx` SHA-256
  `6F355E77BD9EA846B79402A3B84E484CF3555F7EFD92BB80006BB38DC6D36BB8`).

## Authoritative combined gate `runs/f0`

- Baseline pins SHA-256 `EE0B450B3C94D8A1975E4C32FC1E1571FDECAD9CBF4CAE939300BA5EA1FF5305`;
  input manifest `A4DEE5D97A49E0DCEF7D88932DC4CABDCA616006ACC294DB14F66880668F35D7`;
  read-only e0 evidence manifest `C4947D8B87A03B45FC16E72E645BE6E71F4C80793E4A4C004E918D8E4913F294`.
  Script validation `runs/v01` parsed 0 errors, static pass, forbidden hits 0, guards 15/15,
  host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, no shared compilation/build servers, offline
  NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `72ccb99`.
- Single serial full xUnit **4,527/4,527** (`full.trx` SHA-256
  `EFE5AE313C9C0A295C0AD7F542F3BD6F0DE83E3456F3EAFD3B7D05FEE9C05149`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/f0/publish/win-x64-aot-f0/tscs.exe`: **19,880,960 B**, SHA-256
  `C488B63307156C96F16FD681BC7DA359FE89B8C66FB14854652C70B06D454D99`, reports
  `Version 0.5.0` (local rebuild hash, not a GitHub attachment).
- Probes: matrix 9/9 e0-identical (8/9 Go-exact with legacy `file-order`), emit 3/3
  e0-identical, alias 6/6 equivalent. TypeNeg **45/60** Go-exact and **60/60** e0-exact,
  changed/improved/regressed **0**; gate SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- Blind105 strict identical to e0: **105/105** candidate/oracle/status projections, changed 0,
  statuses **69 pass / 20 fail / 16 skip**, raw stdout exact Go **76/89** (13 mismatches,
  16 double-missing skips excluded, 0 one-sided); audit SHA-256
  `4802ABD36DDC0EA8EA21971C1118545D046A354E9FC7B2256DDF1E4397E7F3FE`.
- Official949 identical to e0: **754 pass / 65 fail / 130 skip**, candidate projection
  **949/949**, changed/improved **0**, raw stdout exact Go **819/819** (130 skipped excluded);
  audit SHA-256
  `1EF6FDA4A697E59ABA6E8C3F344B9DB6D0FA59F23BE4145B05AFE5F37345CA67`.
- R6 unchanged from e0: Hono **40**, Vue **42**, routing-controllers **0**, ts-essentials **0**;
  strict v2 exit 0, v3 `noNewRegressions=true`, `allArtifactsIdentical=true`, zero
  added/changed/removed (SHA-256
  `F96139024D33317B92D22345A4589BC43BAD3C45BF86049058BA2689035C7A9D`); direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed; audit
  SHA-256
  `3DC935B8609B789947A6F66727EE0A9B43B895DCC7C014EBFAD6790809C81A82`.
- LSP/Watch smokes passed (`smokes/summary.json` SHA-256
  `7C59D580331883FA3D1D97E120C116EC510DD6C199EEF6AF7F7710C4C59CCCE5`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `DE26367DE86D8654B20D1C9CE48652872F7653B6B10E3E2FC3CA9D7B5447C3F5`; round summary SHA-256
  `D5A86868B831EC5EA6679B05BEF5D201C6D4D059CF71FB95DF3E7F6D809F35BE`; run log SHA-256
  `C45AB97CF0BB638654719D15978FEE31CCC1FEE7CCA328606307732E1843B02A`, exit **0**.

## Fresh observer/Hono and read-only evidence

- Observer/helper rebuilt against integrated Core DLL SHA-256
  `29CAEA0F07FE46D66CBC78DF7F83FA8ED8EA687AF27583C6179479F1539B6442`, 0 warnings/errors.
  Desktop default **6/345/3,477** (report SHA-256
  `70F89C49ACF0DE4F8EB81D366B1648001BCE399C060325D174F370EC7AB04EFD`); local
  **7/351/3,544** (report SHA-256
  `4F4BAF7CC8D265C9DFCD7345020D4AF67BDB6B2F7A582393C26FFD5A6DE9712B`).
- Hono six-generation: **6/6 PASS**, warm/cold diagnostics `40, 40, 40, 40, 41, 40`, 47-library
  order equal all six, checker callbacks consistent `204→63→32→12→203→203`; report SHA-256
  `8DF783E15B03B462744731B6FF1DBE8E1CBF00A5BA7215020F889A62C0D0AAFF`.
- Read-only day3 e0 hashes unchanged: executable `03D72666…BD5B0AD`, round summary
  `422277B0…60EF412`, adjacent audit `A2C70A3A…F576D24`.
- coldPairD is recorded only as a formal CLI noise-gate **FAIL** in Experiment 0164; its point
  estimates/CI passed but forward `HugeFile` NoiseControl p95 relative difference 28.3418%
  exceeded the preregistered 20% limit. No product source or threshold was changed.

## Rejected/hold and residuals

- Rejected/staged records remain in order: 0158 zodSafe OOM/cache-key rejection, 0159 zodKey,
  0160 zodJoin, 0161 zKeyB collision repair, 0162 interim recursive heritage, 0163 zRelB final,
  0164 coldPairD formal FAIL, and 0165–0167 read-only zFullD/zFullB/zFullC verification. No
  product regression occurred and no rollback patch was needed.
- Historical residuals retained: official949 65, R6 Vue 42 / Hono 40, blind105 20 failures /
  16 skips (13 executed raw mismatches), TypeNeg 45/60, legacy `file-order`, the pre-existing
  `classic/schemas.ts(90,15)` TS2552-vs-TS2304 reduction wording, overload elaboration wording
  in the collision/matrix and safety cases, and the focused `bad-missing-key.ts` historical
  code/position difference. No performance claim is made.
