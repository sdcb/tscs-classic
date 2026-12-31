# Experiment 0200: day1231 anchor indexGuardD + ambGuardD + dupGuardD combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted local combined gate** — clean HEAD
  `35917f1cd54e3d75e4efd2c44053163fbc8a185a` passed the complete serial gate in
  `artifacts/night/day10/runs/g0` against read-only day9 `runs/g0` (`040af72`). No push,
  release, tag, version, deployment or performance claim was made.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent commits: `9e183d1` indexGuardD; `e159c78` ambGuardD; `67f1a4e` dupGuardD;
  `35917f1` dayProofD/finalPairD docs. indexGuardD took only accepted patch
  `8370EE2EDDA0EA2CFD7FA0F90488A023781B177BCEF8A7B52617D3A306D2C3F4` (15 Checker
  insertions + 87-line regression test); rejected tuple-negative
  `4DAE83932085BAA5A1A2B325D2C65F20CD5CD7599B6F2EF3104F8C308A16873C` was not taken.
  ambGuardD migrates the final contract correction over the retained 0191 HOLD; dupGuardD
  takes only the final TS2300 module-augmentation ModuleBinder increment and five dedicated
  regression Facts, without re-applying blindPairD. dayProofD/finalPairD are docs-only.

## Targeted, matrix and counterexample verification

- `IndexGuardD1231RegressionTests` **2/2**; ambient/local cohort **20/20**; combined
  `TypeAliasModuleAugmentationRegressionTests` + ambient + index cohort **29/29**.
- Independent 21-case brand-index matrix (`observations/index-guard-matrix.json`) on day9 vs
  day10 AOT candidates: Go-exact **12/21 → 16/21**, exactly four negative branded-index cases
  improved (`08`, `11`, `15`, `18`) and zero regressions. Audit SHA-256
  `B20B494BE621B3AB56426FEE7C1BB4368013854A9EE7A2E91EC99454EDE35FAA`.
- TS2300 module-augmentation counterexamples remain covered by the five dedicated Facts,
  including duplicate declarations and re-export/alias shapes; ambGuardD retains the original
  0191 HOLD record while final tests preserve fixture/snapshot/fallback coverage, align the
  Go-disproved assertion to empty output, and add the legal relative `import()` query
  TS2322→recovery Fact.

## Authoritative combined gate `runs/g0`

- Day10 baseline pins SHA-256
  `16D71F2CA68D54082927AAAA8E8D56E8966364DF038079C37251250BC5D667D8`; input manifest
  `A58876E1A2DFBE99CB92B6812F81F277A0006D9B9FBE8359444CE5C2D863D3A9`; read-only day9 g0
  evidence manifest `4AADD79A3AD9B47A28EB848D30047EAD5BF639B9142A53D07BDDF8BDD97C0127`
  (41 files). Script validation `runs/v01` parsed 0 errors, static pass, forbidden hits 0,
  guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, shared compilation/build servers disabled,
  offline NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `35917f1`.
- Single serial full xUnit **4,616/4,616** (`full.trx` SHA-256
  `0D86E2A32AB46837D19759C478C96DF3E05463DC325FB445CE7E245158452DD3`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,958,272 B**, SHA-256
  `11977D1803166D778DBA3F08C0D01D000FC2AF1628F977CDDEE556DAC2B07F05`, reports
  `Version 0.5.0` (local rebuild, not a GitHub release attachment).
- Probes: matrix 9/9 day9-g0-identical, emit 3/3 identical, alias 6/6 equivalent; SHA-256s
  `8C20D78DDF6D6BF045BBFB31BBB09559D9E024AF4BB31150936274DD58D6AFAC`,
  `C6ADB92D462DB9411732F37C9D51A43FC2DCE57B15438D6ADE471AAA5D95B135`, and
  `DD05742E2B45FE56F26EC509ED423CF10026907F152C861AFF5090D8D6AF4E85`.
- TypeNeg strictly unchanged: **49/60**, candidate vs day9 g0 **60/60**, +0/-0 diagnostics,
  0 exact regressions; gate SHA-256
  `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30`.
- Blind105: **74 pass / 15 fail / 16 skip**, candidate projection **104/105**, oracle
  **105/105**, status identical **104/105**, changed **1**; raw stdout exact **81/89**
  (8 mismatches, 16 skipped excluded, 0 one-sided). Sole change:
  `blind13x6/module-resolution/mergesymbolreexportedtypealiasinstantiation-1190f497`,
  fail→pass, candidate/oracle codes `2300,2300` and raw stdout exact Go (baseline
  `2305,2315,2315`). Main audit SHA-256
  `71389A8DBCE4FC5EE73DB6323ADC3B2E7D0EDCE7DA4573CC3235E5307808E9EC`; independent TS2300
  target audit SHA-256 `81C29E54879753BB586171571D65517BCAED5F6E863ED09A8B3CD84C7E96B6BC`.
- Official949 strictly identical: **754 pass / 65 fail / 130 skip**, projection **949/949**,
  changed/improved 0, raw stdout exact **819/819**; audit SHA-256
  `8182BDB525E3D6F8775DB47677C323DAAE04FBD6BE81F5B8F421176508A40DB2`.
- R6 check/emit strictly unchanged vs day9: Vue **33**, Hono **39**, routing-controllers **0**,
  ts-essentials **0**, 0 added/changed/removed diagnostics in both variants. Full-stdout v3
  SHA-256 `55F01C4878C4B17EEB91CD2B152957D2EDE3D784EE51C2EE73563BFF6D68B57F`; direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed (audit
  SHA-256 `2DD20B43E3510D41CB501157ACC53C46E92C58A15E9DA5BF1F461DCCD6729E4D`).
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `54E01673A551343D5FFD958C13F71DFFC01BE73FE6A4FB3849FF9F7C7BD63C7B`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `31CD89C001EB799205D02E9788D135B1EB8911D6E1E5A0A696A44E9BBCACE258`; round summary SHA-256
  `D323BDE14EFA0047E23292DF8FC4A71389D66D21EB56D1958D0964FD76CC1395`; run log SHA-256
  `7298694346CD3B3B4CDEE2E4F8F382F1EEA99C43C92717CB3AB668027465D533`, exit **0**.

## Preserved Zod, Vue/Hono/API and observer gates

- Final AOT under **1536 MiB process + 1536 MiB Job / 40 s** passed six Zod cases, original
  `classic/schemas.ts`, and `negative-interface-lazy3` (ordinary generic inheritance): all
  eight exit-matched Go and normalized stdout exact, inputs unchanged, Job attached, no
  timeout/OOM; audit SHA-256
  `C01081B914689DD5035040F15BECE402C6FD9431F8924AEDDCA1F83BC1A3672E`.
- Vue six-generation (`observations/vue-6gen`): five Incremental/local reuses, callbacks
  **14/14/28/28/14**, shadow **0**, diagnostics **33**, 123 reused sources, cold/warm/library
  equality; summary SHA-256
  `B58C6F7C087AA8C4B96CB3B350A2E0EA9538FD88442319584E1D58CF09A62A94`.
- Vue API break/recovery: diagnostics **33, 50, 33, 141, 33, 37, 33**, each single
  conservative **163** callbacks, shadow **0**, diagnostics/library equality; summary
  SHA-256 `B435EB2FC228D2BE9172E98F76BB7C4D207FB65F3EFDC4E790CABD33F783E04B`.
- Invalidation matrix 7 shapes / 37 generations: diagnostics/library/initial-library equal,
  shadow 0; summary SHA-256
  `181C8833F634918ACCC07CAB8786AC702147E94BFE41E1F39F7A58DA1E25093A`.
- Observer rebuilt against Core SHA-256
  `8F61F76B699CBFF4C6050BD6884DC653526AAA2D18DA219737C6BDC1308EB70C` (0 warnings/errors):
  default 320 **6/345/3,477** (SHA-256
  `D3A55C7AB7916120880ED8B2F58856E846292772E45E76AF1FFCEDC8FCFEB240`), local
  **7/351/3,544** (SHA-256
  `ECEBA54443E0576EA5E8AD6F1BAAF3B184421650DB75286F829CF8E31A222A2B`).
- Hono six-generation **6/6 PASS**, diagnostics `39,39,39,39,40,39`, 47-library order equal,
  cold callbacks 204 each and warm `204→63→32→12→203→203`, consistency true; report SHA-256
  `41A1E50717565D607FD5518BB059C13E98EB931FD57114262F33BAC5CD23E503`.

## Residuals

- No new regression was observed and no rollback patch was needed. Residuals remain: TypeNeg
  49/60, Blind105 15 failures / 16 skips (8 raw mismatches), Official949 65, R6 Vue 33 /
  Hono 39, the pre-existing `relative-reexport-in-augmentation` TS2305 gap (as recorded in
  0199), brand-index matrix residuals, `file-order`, known wording differences, and historical
  outer-entry memory boundary. No performance claim is made.
