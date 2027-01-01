# Experiment 0282: day0101 j03-anchor a3 vflow + neg + Hono + inc + ref integrated gate

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-anchor` a3 integration.
- Status: **Accepted local integration and final serial full gate.** Final gate round
  `j03-a3-g3` at clean implementation/contract HEAD
  `ec94accfc8f8d8acec8560254ea421f7c7352ed8`, on top of a2 documentation commit
  `8063c53`. Version remains **0.6.0**; no push, tag, release, version change, performance
  sampling, or performance claim was made.
- Provenance: fixed Go HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`, fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen
  `rc6-g2` reference SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` were unchanged.

## Migrated approved changes

- `j03-vue` final vflowFinal: `Checker.Flow.cs` and `Checker.cs`, plus
  `VueControlFlowClusterRegressionTests.cs`; histories retained and renumbered 0249–0251
  to **0263–0265**.
- `j03-neg` final negFinal: `Symbols.cs`, `TsType.cs`, `TypeResolver.cs`,
  `PolymorphicThisCycleRegressionTests.cs`, and
  `IntersectionPrimitiveApparentRelationRegressionTests.cs`; histories renumbered
  0249–0253 to **0266–0270**. The approved neg display contract also exposed four stale
  exact diagnostic-display expectations in `NestedAnonymousClassExpressionCycleRegressionTests`
  and `RecursiveAnonymousDisplayGuardRegressionTests`; those expectations were updated to
  the exact new index-signature-before-properties text while preserving exact matching and
  no-TS7022/7023 guards. The initial failed full-suite TRX remains in retained `j03-a3-g1`.
- `j03-hono` final h1Final: `Checker.ClassDiagnostics.cs`, `Checker.Helpers.cs`,
  `DeferredTypes.cs`, `TypeResolver.cs`, and
  `MappedTypeConcreteKeyOfModifierRegressionTests.cs`; histories renumbered 0249–0253 to
  **0271–0275**.
- `j03-inc` final incFinal: `IncrementalApiChangeScope.cs` and the permanent tests in
  `SemanticIncrementalLocalReuseTests.cs`; histories renumbered 0249–0250 to **0276–0277**.
  Restricted safe explicit named re-export propagation now applies local reuse to the
  re-export component. Observer contract assertions were updated in
  `tools/IncrementalObserver/SemanticLocalReuseScenarioDefinitions.cs` to require
  `LocalReuseApplied`, checked 3 / skipped 10 / project entries 3 for the re-export type
  break/recovery, and to accept checked 3 local-reuse generations in the 320-step sequence
  (32 of 128 local-reuse generations); assertion counts and strictness are unchanged.
- `j03-ref` final refFinal: `Checker.cs`, `ModuleBinder.cs`, `SemanticQueryRecorder.cs`,
  `TypeResolver.cs`, `ProjectAnalysisCoreQueryTests.cs`,
  `LspIncrementalDiagnosticsTests.cs`, and `tools/Lsp/LspServer.cs`; histories renumbered
  0249–0252 to **0278–0281**. The one LSP test merge conflict was resolved by retaining both
  the a1 dynamic-watched-files real-stdio tests and the ref named/namespace re-export tests.
- All five branches started from `8500b3e`; shared files were three-way merged from that
  common base and only written with `apply_patch`, preserving all a1/a2 changes.

## Minimal verification

- Offline single-node Release restore/build (`-m:1 -nr:false`, shared compilation/build
  servers disabled): **0 warnings / 0 errors**.
- New regression classes Vue 15 + neg 8 + Hono 5: **28/28**; integrated inc four-class
  cold/warm/local-reuse cohort **109/109**; integrated ref/LSP/query five-class cohort
  **89/89**; four display-expectation reconciliation classes **20/20**. TRX files remain
  under ignored `artifacts/jan/a3/minimal/`.
- Managed TypeNeg probe against frozen a2 reference: `candidateGoExact=60`,
  `referenceGoExact=59`, `candidateReferenceExact=59`, `addedVsReference=1`,
  `removedVsReference=0`; only `056-cycle-target-index-any` changes and now matches Go.

## Final full gate (`j03-a3-g3`)

- Existing `artifacts/jan/gate` derived adjacent baseline
  `baseline-0.6.0-rc6-g2-j03a3-v4` (pins SHA-256
  `3FC8FDA141ACD8C0C89A28BD84CEFBC4DB9AA3AE29D9FEEAA244B1BC031EA468`) for clean HEAD
  `ec94acc`; preflight passed **26/26**. One serial AOT was built for this final round:
  **20,139,008 bytes**, SHA-256
  `7A4BE12897E0889DC30D52A71101E98E0C81FA8EDE107F4C6DB40B44C525DDA6`, reporting
  `Version 0.6.0`.
- Serial full xUnit: **4,823/4,823 passed**, 0 failed, 0 skipped. TRX SHA-256
  `8DC9457AE1351C0563A0A964CB4C207956C57184FD2832064884FD8196D8435F`.
- Strict rc6-g2 preservation for unaffected gates: blind105 **76/13/16**, non-skip raw
  stdout **83/89**, all **105** projections identical; official949 **754/65/130**, non-skip
  raw stdout **819/819**, all **949** identical; R6 artifacts remain **922/922** direct-Go
  byte-identical (461 JS + 461 map), check==emit, zero added/changed artifacts. Main
  adjacent audit passed **33/33** (SHA-256
  `E93761BE3C18E5CC49018AC8DBA8AFF43433999D38CC12E841244FBE09B12B9A`).
- TypeNeg: **60/60 Go diagnostic-key exact**, exit matches 60/60, only
  `056-cycle-target-index-any` improves from the frozen g2 59/60; relative to the g2
  reference candidate, `referenceExact=59`, `added=1`, `removed=0`.
- R6 exact removals against frozen g2 are verified by full canonical stdout filtering and
  direct-Go artifacts:
  - Vue **23→17**, exactly six removed, zero added/changed, in both check and emit:
    `cacheStatic.ts(58,7) TS2322`, `transformElement.ts(818,33) TS2339`,
    `vFor.ts(89,13) TS18048`, `vFor.ts(89,21) TS2339`, `utils.ts(601,5) TS2322`, and
    `directives.ts(170,9) TS2322`.
  - Hono **31→28**, exactly three removed, zero added/changed, in both check and emit:
    the intended h1 `secure-headers.ts(95,7) TS2740`, plus two additional Go-verified
    removals from vflow control-flow narrowing: `src/jsx/dom/render.ts(662,35) TS2532`
    and `src/jsx/dom/render.ts(933,9) TS2349`. Fixed Go has zero Hono diagnostics, so both
    extra removals eliminate candidate-only false positives; no diagnostic or artifact
    regression occurs. R6 target audit therefore verifies **9** approved removed blocks.
  - `routing-controllers` and `ts-essentials` remain 0; all remaining 17 Vue + 28 Hono
    blocks and all 922 artifacts are unchanged.
- Extended gates passed: Vue six generations diagnostics **17** each, callbacks
  **163,14,14,28,28,14**, reused sources 123, shadow 0; API seven generations diagnostics
  **17,34,17,127,17,21,17** (the same six control-flow removals each generation), callbacks
  163 each, shadow 0, equality true; Hono six generations cold/warm diagnostics
  **28,28,28,28,29,28**, cold callbacks 204 each, warm **204,63,32,12,203,203**; stripped
  Vue **Go 7 / candidate 24 / residual extras 17**, all **7/7** Go location/code sites and
  the same six exact removals retained; observer 320 default **6/345/3,477** and local
  **7/351/3,544**, 0 failed assertions, same assertion totals; Zod **9/9** under **1536 MiB
  process+Job / 40 s** (worst 859,480,064 process / 860,819,456 Job bytes; correctness-only,
  no performance claim); real replay stayed ky **3** / react-hook-form **26** with ky **62/62**,
  RHF **120/120**, R6 922 + new 182 = **1,104** byte-identical artifacts; LSP and Watch
  host smokes pass. Extended summary SHA-256
  `06051FB7238FD29916DE282DCA1B2BD1F8CB0F7E80CE4265A7CEAC3110D1C685`.

## Retained intermediate failures and reconciliation

- `j03-a3-g1` stopped in full xUnit before AOT on the four stale anonymous-display
  expectations described above; failure TRX was retained. Updating only those four exact
  strings passed 20/20 display tests and the final 4,823-test suite.
- `j03-a3-g2` completed xUnit/AOT/TypeNeg/blind105/official949/R6/smokes but its first main
  audit assumed Hono 31→30; actual Go-verified result was 31→28 because the two vflow
  render.ts extras also disappeared. The failed audit and its v3 comparison were retained;
  corrected expectations approved Hono 28 and nine exact removed blocks. The same round
  then resumed Audits without rebuilding, and extended initially stopped on the stale
  observer re-export fallback assertions; observer contract commit `ec94acc` corrected
  them, after which the remaining stages were resumed and passed. Final clean round
  `j03-a3-g3` above then ran end-to-end once from committed HEAD with its own single AOT.
- No frozen input, frozen reference, old evidence, gate threshold, or test assertion count
  was weakened; no product code was changed during either reconciliation.

## Independent jan blind100

- The same frozen `jan-qa-blind-20270101-v1` manifest/lock/selector from read-only
  `j03-qa` ran once with the g3 AOT; hashes remain manifest
  `31B254AF2D3D60E83B94F0EE04F699AE299F6C38C1D8A060E47934830F92A194`, selection lock
  `433AF031D4E36FA45E6281D980BE8A5DA424A6508D2E530CD3FCA6DAEC984C6D`, selector
  `E6FCF23D3211DA136F4C6EB861ECA2CCF925E209BBD4359E1D56C9BF5065EC5B`.
- Recomputed raw qa2 baseline **67/29/4**, a2 **68/28/4**, a3 **68/28/4**. All 100 cases
  are substantively identical to a2 (0 changed); relative to qa2 the sole change remains
  the a1 scanner crash repair `scannerES3NumericLiteral1`. No new blind100 difference is
  introduced by vflow/neg/Hono/inc/ref.
- Candidate/oracle crashes **0/0**, skips **4** (`custom-lib-fixture`), invalid inputs
  **0**, invalid candidate/oracle outputs **0/0**. Executed 96 cases: raw stdout **70/96**,
  stdout+stderr pair **70/96**, parsed diagnostics **70/96**, exit code **86/96**. Audit
  SHA-256 `F8B0657906A2B5A1C5F2C8FCC63C58E9EFA3BC906A4528B80EA480D3311FEBB5`.

## Boundaries and residuals

- vflow/neg/Hono/ref/inc histories retain their rejected alternatives and old boundaries;
  Hono vflow synergy is explained by fixed-Go zero-diagnostic output and direct-Go artifact
  equality rather than hidden as an unexplained count.
- Residuals remain: official949 65 failures / 130 skips; blind105 13 failures / 16 skips
  with 6 raw mismatches; R6 Vue 17 / Hono 28; stripped Vue 17 extras; real replay ky 3 /
  RHF 26; independent blind100 28 failures / 4 skips. Old pre-existing diagnostic display
  and TypeNeg message-only differences recorded by the sibling histories remain outside
  this gate. Zod passed correctness only; no performance conclusion is drawn.
