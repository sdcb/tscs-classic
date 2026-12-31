# Experiment 0208: day1231 anchor edgeFixD final product-round gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / final product round.
- Status: **Accepted final product-round local gate.** Clean HEAD `fed6f969631a178f7ba645cb7e211e1164704806` passed the complete serial gate in `artifacts/night/day11/runs/g0` against read-only day10 `runs/g0` (`5174a7d`). No push, release, tag, version, deployment or performance claim was made.
- Provenance: pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Frozen edgeFixD scope and queryEdgeD

- Migrated the frozen `d31-edgeConfirmD` tree exactly relative `35917f1`: two product files (`Checker.cs` 64 changed lines, `TypeResolver.cs` 32 changed lines) and 175 added lines in `VueTs2578HiddenDiagnosticsRegressionTests.cs`. This contains both typeOnlyD and edgeFixD; no typeOnlyD-only tree was used.
- Initial draft evidence (Experiment 0206): queryEdgeD LF-normalized/diagnostic tuples **7/12**, with lazy type-query and short-circuit `&&` gaps.
- Final frozen tree (Experiment 0207): queryEdgeD **10/12**, reproduced independently in `artifacts/night/day11/edgeFixD/comparisons/r1/matrix.md` (SHA-256 `B053696486ECDDE52AD7960EFE256B24B30B17FD47E2FA18AA5D74DA155A29BC`). Raw byte exact remains 0/12 due Go LF vs candidate CRLF; all 12 exit 2. Only `07-short-circuit` and `12-adjacent-combinations` remain DIFF because `&&` left-operand TS2774 is not checked; those failures are retained unchanged.
- Original `if (f) { type T = typeof f; }` unconsumed type and shadowing shapes, plus same-symbol/closure/function/block/property/import/alias/recursion cases, match fixed Go; forced type-query resolution introduced no unrelated error in the tested matrix.
- Vue regression class **19/19** passed; all added tests are active and no assertion was weakened.

## Authoritative combined gate `runs/g0`

- Day11 baseline pins SHA-256 `004E750D1671A89CBC1A94E7AE0E12792CB5A30DA045E579CEEE9C1587A5086A`; input manifest `189DC1BA82D2289E878042E0FF97E811E1D9C7DD3732AB649BF8C6244FACA587`; read-only day10 g0 evidence manifest `AAC298D155935048F41E48F26F600563492F090FFE65847D0953738B2B71692D` (41 files). Script validation `runs/v02` parsed 0 errors, static pass, forbidden hits 0, guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, offline, no shared compilation/build servers) exited 0 with 0 warnings / 0 errors and clean worktree at `fed6f96`.
- Single serial full xUnit **4,623/4,623** (`full.trx` SHA-256 `93EA262003576E07BDBD70C419DAD9AF89111703B6149C59237854E2FCDF06A7`); IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,960,832 B**, SHA-256 `EC38B5E685C240E7B4FD39FD72FE6B53F8EE215CAC12DCAF1C1C150D9B712FCD`, reports `Version 0.5.0` (local rebuild, not a GitHub release attachment).
- Probes: matrix 9/9 day10-g0-identical, emit 3/3 identical, alias 6/6 equivalent; SHA-256s `688CB59BA030934BC790C969AF585C5F0BE6F1ABCD648B789753FD4B9A79F32A`, `7C288739934D3904973B1DA5B51D76BCD48D4F690AC7FCAEEDCC0607BCC72626`, and `696DA89BB77AE4027B4A6181F2E5D280CA5C6F9FF56EAC3A74E72B24AC69E703`.
- TypeNeg strictly unchanged **49/60**, candidate vs day10 **60/60**, +0/-0 diagnostics, 0 regressions; gate SHA-256 `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30`.
- Blind105 strictly identical to day10: **105/105** candidate/oracle/status projections, changed 0; **74 pass / 15 fail / 16 skip**, raw stdout exact **81/89** (8 mismatches, 16 skipped excluded); audit SHA-256 `8E552DBB6D9BCE6425B4B724C26D18839EE8BDED3E1353C4C691409EB700B028`.
- Official949 strictly identical: **754 pass / 65 fail / 130 skip**, projection **949/949**, changed/improved 0, raw stdout exact **819/819**; audit SHA-256 `BF3434F9A6EAEF26D6BD0BB68C64F6612820BEEF69E0911F39FBBE55F83AD361`.
- R6 check/emit strictly unchanged: Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0**, 0 added/changed/removed; full-stdout v3 SHA-256 `61E78B424600C7E2298A6F395AE282F5F14A60B776DAF44176A134EFD8825126`; direct-Go **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed (audit SHA-256 `605C3EF9F18EFE2E834AC4B2014AFAB15C0967F7A24FB5D9E277AC60055C809F`).
- LSP/Watch smokes passed (`smokes/summary.json` SHA-256 `343581962CB2008A36228E9857CAA5ACE9CD743C08B0F2859CB7AB3061681810`). Combined adjacent audit **33/33**, failed 0; audit SHA-256 `638C334B8F28BACF909DE5AAC5B21905E8873382F93F6D386CB5EF307F7731D7`; round summary SHA-256 `2485085CB8144DDE303D4A7F30F438FB7C188C8497114C26B2234078CCE48192`; run log SHA-256 `FA1844449490640400BFBB67410FC1EF0AD574ADC994F92D0ABF062BD677414A`, exit **0**.

## Preserved AOT Zod, Vue/Hono/API, stripped-directive and observer

- Final AOT under **1536 MiB process + 1536 MiB Job / 40 s** passed six Zod cases, original `classic/schemas.ts`, and ordinary-generic `negative-interface-lazy3`: all eight exit-matched Go, normalized stdout exact, inputs unchanged, Job attached, no timeout/OOM; audit SHA-256 `9A49B73DF410F9E27869E17B07B8B005246EE8831CC3F2D06067ACD71711810B`.
- Vue six-generation: five Incremental/local reuses, callbacks **14/14/28/28/14**, shadow **0**, **33** diagnostics, 123 reused sources, cold/warm/library equality; summary SHA-256 `8E4AE57A57166791211455E50A5FAB8483BFE2281B173D07ACBA6891FEF867BE`.
- Vue API break/recovery: diagnostics **33, 50, 33, 141, 33, 37, 33**, each single conservative **163** callbacks, shadow **0**, diagnostics/library equality; summary SHA-256 `089A2FCBA6B44AA434A0D9355C1FE0650195C370BCE7C67AB8E0864B4D8E1A92`. Invalidation matrix 7 shapes / 37 generations all equal/shadow 0; summary SHA-256 `C1BCFFF3C3BD5EDB2BB46346BE5D0D199D0F2C45BE0B6DDCF536652864F0D0C1`.
- Stripped-directive Vue retains Go's **7** real diagnostics at 7/7 location+code (6/7 exact blocks; known `Ref<any, any>` vs `Ref<any, unknown>` display wording), candidate 40 total = 7 real + 33 known residuals, inputs unchanged; audit SHA-256 `58A918C258371003F93325EBFF029C1E840DFB11A293D675519DF0D93D0C8CF3`.
- Observer rebuilt against Core SHA-256 `71DE8ECCEE87ED99DF63C1A3E02887EACA097E196BEF8A1AC2B2D693516A11B5` (0 warnings/errors): default 320 **6/345/3,477** (SHA-256 `7021B88239C88DFC449FE28A8EFF5D7FDC67E141658E35623F5380AE08A67116`), local **7/351/3,544** (SHA-256 `1D611C6F79C90BDEE080BBA4E856888FF5B8E68A5702379CA9AAFB5A3FFEFF73`).
- Hono six-generation **6/6 PASS**, diagnostics `39,39,39,39,40,39`, 47-library order equal, cold callbacks 204 each and warm `204→63→32→12→203→203`, consistency true; report SHA-256 `72DC33480C82373C01CDE2C7AF00726C508DCFBA6EEB810F0919FF13036A03BD`.

## Residuals

- No day10 gate regression occurred and no rollback was needed. TS2774 short-circuit `&&` omission remains explicitly open in queryEdgeD cases 07/12; all other residuals remain: TypeNeg 49/60, Blind105 15 failures / 16 skips (8 raw mismatches), Official949 65, R6 Vue 33 / Hono 39, relative augmentation TS2305 gap, brand-index matrix boundaries, `file-order`, known wording differences and outer-entry memory boundary history. No performance claim is made.
