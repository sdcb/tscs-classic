# Experiment 0294: day0101 j03-anchor a4 vFixFinal + ky1 + tsdoc + fp1 + documentSymbol gate

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-anchor` a4 integration.
- Status: **Accepted local integration and full serial gate.** Clean gate HEAD
  `5164c656269f76a7ddc71755d1cd630897404fa0` on `holiday/j03-anchor`, based on a3
  documentation commit `e6f1664`. Version remains **0.6.0**; no push, tag, release,
  version change, performance sampling, or performance claim was made.
- Provenance: fixed Go HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`, fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen
  `rc6-g2` reference SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` were unchanged.

## checka3 repair and f65b3dd contract recheck

- `checka3` independently confirmed two a3 vflow regressions: negated aliased enum guards
  over-narrowed and missed TS2339, and descendant narrowing expanded intact aliases.
  `j03-vue` final vFix/vFixFinal changes relative to vflowFinal were migrated into
  `Checker.Flow.cs` and `VueControlFlowClusterRegressionTests.cs`; histories were retained
  and renumbered from original 0252–0253 to **0283–0284**.
- Post-integration bounded repro under `artifacts/jan/a4/checka3/repro-r1/` replayed all five
  checka3 vflow inputs (`vflow-aliased-enum-false-nonnull`, `-false-min`, `-false`,
  `-variants`, and `vflow-alias-display`): **5/5 exactly match fixed Go exit code and
  normalized stdout** (summary SHA-256
  `71C3A1CD0ECFD1B8943E3D561BFE4114574085C905722D21A9DD075C84901333`).
  Every probe used a Windows Job with 1 GiB process / 2 GiB Job limits, 15 s timeout, and
  file-streamed output capped/checked at 4 MiB per stream; no timeout or output-cap event.
- Rechecked `f65b3dd` on the four anonymous-indexed-display inputs: fixed Go emits **TS7022
  on all 4/4 inputs (probability 4/4)** and does not emit the candidate TS2322 text; the
  candidate emits TS2322 on 4/4. These four permanent tests remain exact self-display
  regression guards (`Assert.Single`, exact message, no TS7022/7023) and are **not** claimed
  as fixed-Go raw-output equivalence. No assertion was weakened, and no expiry/display claim
  is made for Go. The a3 record is retained unchanged.

## Other approved migrations

- `j03-ky` ky1Final: `Checker.Helpers.cs`, `Checker.cs`, `TypeResolver.cs` plus
  `IntersectionIndexedAccessRegressionTests.cs` and
  `ObjectLiteralAccessorExcessRegressionTests.cs`; histories renumbered 0263–0264 to
  **0285–0286**. Ky real replay is now Go-exact **0 diagnostics** on check and emit.
- `j03-expand` tsdocFinal: four JavaScript emitter files and `ModernClassFeatureEmitterTests.cs`;
  histories renumbered 0249–0251 to **0287–0289**. Frozen tsdoc target emit is **59/59
  byte-identical**; its check residual TS2349 at `DocParamCollection.ts(37,12)` remains
  visible and is not suppressed.
- `j03-fp` fp1Final: `Checker.cs` and `FpTsFlowContextWaveTests.cs`; histories renumbered
  0263–0264 to **0290–0291**. fp-ts extra diagnostics fall **52→29** with emit **123/123**.
- `j03-lspdoc` docSymFinal: compilation/project-analysis/semantic-query/LSP changes, new
  `DocumentSymbolExtractor.cs`/`DocumentSymbolContracts.cs`, fixture set, and real-stdio test;
  histories renumbered 0263–0264 to **0292–0293**. The `SemanticQueryRecorder.cs` merge
  conflict was resolved by keeping a3's removal of the obsolete unsupported-alias gate while
  retaining docSym's `documentSymbols` constructor parameter, recording path, and queries.
  Targeted `LspSnapshotConsistencyRegressionTests` passed and `test-lsp-document-symbol.ps1`
  passed **15/15** real JSON-RPC stdio checks.
- All merged files were written with `apply_patch`; history index rows 0283–0294 preserve
  original branch numbers, rejected alternatives, and scope limits. Public records contain
  no host account or absolute path.

## Minimal verification

- Offline single-node Release restore/build (`-m:1 -nr:false`, shared compilation/build
  servers disabled): **0 warnings / 0 errors**.
- Merged branch regression classes (Vue 19, ky intersection/accessor, modern class emit,
  fp-ts flow context, LSP snapshot): **82/82 passed**, 0 failed/skipped, TRX SHA-256
  `6EC0C280A5B7A255ABCE0DF3FBC43FCF7E0B75C9BA86A0B256E41D23F1A969D1`.
- Reveal/rename/DocumentSymbol stdio regression: **15/15 PASS**, report SHA-256
  `EC41299A561E8ACFCE1B658F01872C63810E7EBD04FD93BB426B7E41F50E1FF4`.
- checka3 repro summary: all vflow inputs Go-exact, all four f65b3dd Go runs TS7022,
  all four candidate runs TS2322; every Job attach/budget invariant passed.

## Full serial gate (`j03-a4-g1`)

- Existing `artifacts/jan/gate` derived baseline
  `baseline-0.6.0-rc6-g2-j03a4` (pins SHA-256
  `C607C69B2EEAC957C7DBBAA5BC640615FD85BF8BC8BAC43938E5986411158111`) for clean HEAD
  `5164c65`; preflight passed **26/26**. One final-round Native AOT:
  **20,191,744 bytes**, SHA-256
  `89D754B8E4335D933A44C11E30DBDA99A931A9132C63578A745B23E2CAE3DDE7`, reporting
  `Version 0.6.0`.
- Serial full xUnit: **4,863/4,863 passed**, 0 failed, 0 skipped. TRX SHA-256
  `9EB4B547B9BA2C6079A9F3A6E38C5A765F9F94D0B2EDF142721FBC0749F63D5E`.
- Main adjacent audit passed **33/33** (SHA-256
  `EE7104CC2AD1DAE233CC948EED694BCC1BC929F6F51C7F67E5E2AC9E5622D48B`).
  TypeNeg remains **60/60 Go diagnostic-key exact**, only
  `056-cycle-target-index-any` differs from frozen g2 (`referenceExact=59`, added 1,
  removed 0). blind105 remains **76/13/16**, non-skip raw stdout **83/89**, all 105
  projections identical; official949 remains **754/65/130**, non-skip raw **819/819**, all
  949 identical.
- R6 remains **922/922** direct-Go artifacts (461 JS + 461 map), check==emit, zero
  added/changed/removed beyond the approved a3 removals: Vue **17**, Hono **28**,
  routing-controllers 0, ts-essentials 0; all nine prior removed blocks and remaining
  diagnostics are unchanged from a3.
- Extended gates remain green: Vue six generations diagnostics **17** each, callbacks
  **163,14,14,28,28,14**, reused 123, shadow 0; API seven generations diagnostics
  **17,34,17,127,17,21,17**, callbacks 163 each, shadow 0; Hono six generations cold/warm
  **28,28,28,28,29,28**, callbacks unchanged; observer 320 default **6/345/3,477** and local
  **7/351/3,544**, 0 failed assertions; stripped Vue Go **7** / candidate **24** / residual
  extras **17**, 7/7 Go sites retained; Zod **9/9** under **1536 MiB process+Job / 40 s**
  (worst 864,272,384 process / 865,607,680 Job bytes; correctness-only, no performance
  claim); LSP and Watch host smokes pass.
- Real replay expected deletion changed only for ky: ky check/emit **6→0**, baseline stdout
  empty-output delta removes all 9 lines per variant, candidate exit 0 matches Go, baseline
  code counts remove 2×TS2322 +1×TS2345 +1×TS2578 +1×TS2349 +1×TS7006, ky emit artifacts
  **62/62** unchanged; RHF check/emit stays **27→26** with one `getValidateError.ts(16,7)`
  line removed, artifacts **120/120**; type-fest stays 3/3. Replay passed variants rise
  **1→3** (ky check/emit now pass, RHF variants remain retained failures), total artifacts
  remain R6 922 + new 182 = **1,104** byte-identical. Real replay audit SHA-256
  `8AC1442BB54C2D27F025D71471BCA50EB5753D8CA434F66F032609348E5101EA`; extended summary
  SHA-256 `CDAD75A7418E03D9F9DD630C4B0AD17056336140E033065C542ACF89F346B058`.

## Four-project ext3 gate (`a4-r1`)

- The read-only `j03-pattern/artifacts/jan/ext3/scripts/run-gate.ps1` was copied into
  `artifacts/jan/a4/ext3/scripts/`, with only path adaptation for this tree; the original
  sibling evidence was untouched. New RunId `a4-r1` ran `tsyringe`, `ts-pattern`, `fp-ts`,
  and `tsdoc` check/emit against fixed Go and the a4 AOT. Each process used a 60 s timeout,
  1 GiB process limit, 1.5 GiB Job limit, attached `KILL_ON_JOB_CLOSE` Job, and unchanged
  input trees; outputs were retained per case without deleting errors.
- `tsyringe`: check 0/0, emit **41/41** byte-identical; `ts-pattern`: check 0/0, emit
  **20/20** byte-identical.
- `fp-ts`: Go 5 diagnostics, a2 57, a4 **34** (a2 extras 52 → **29 extras**), exit 2 and
  emit **123/123** identical; extras remain visible, not suppressed.
- `tsdoc`: Go exit 0/0 diagnostics, a4 check still exits 2 with the single retained TS2349
  at `DocParamCollection.ts(37,12)` (a2 same); emit **59/59 byte-identical** versus a2
  **56/59**, fixing all three prior content differences without hiding the check residual.
- Ext3 audit summary SHA-256
  `3AA004A04AC1AC94D3A70D72161CACFA71F0E0F2B21580EB9E81718991E631CC`; run manifest
  SHA-256 `6303C2DF84F4096C0874F64661C8B4A8463C30087C53903DEA8E41A93FF9D431`.

## Independent jan blind100

- Frozen `jan-qa-blind-20270101-v1` manifest/lock/selector hashes remain
  `31B254AF2D3D60E83B94F0EE04F699AE299F6C38C1D8A060E47934830F92A194`,
  `433AF031D4E36FA45E6281D980BE8A5DA424A6508D2E530CD3FCA6DAEC984C6D`,
  `E6FCF23D3211DA136F4C6EB861ECA2CCF925E209BBD4359E1D56C9BF5065EC5B`; no reselection.
- Recomputed qa2 raw baseline **67/29/4**, a3 **68/28/4**, a4 **68/28/4**. All 100 cases
  are substantively identical to a3 (0 changed); relative to qa2 the sole change remains
  the a1 scanner crash repair. Candidate/oracle crashes **0/0**, skips **4**
  (`custom-lib-fixture`), invalid inputs **0**, invalid outputs **0/0**, raw stdout
  **70/96**, raw pair **70/96**, diagnostics **70/96**, exit code **86/96**. Audit SHA-256
  `4553D968CFA90F0D0F57A5DD63375CBAE0D82FF9EC38D358C67C41057DDF5FDD`.

## Boundaries and residuals

- No unexplained regression was accepted: a4 preserves all a3 frozen counts except the
  approved ky zeroing; vFix restores the two checka3 regression groups to Go-exact output;
  ext3 shows only the approved fp-ts/tsdoc improvements, with existing residuals retained.
- Remaining residuals: official949 65 failures / 130 skips; blind105 13 failures / 16 skips
  with 6 raw mismatches; R6 Vue 17 / Hono 28; stripped Vue 17 extras; RHF 26 failures with
  120/120 artifacts; ext3 fp-ts 29 extras and tsdoc check TS2349; observer/AOT correctness
  only. The four `f65b3dd` tests remain self-display guards rather than Go-equivalence
  claims. No performance claim is made.
