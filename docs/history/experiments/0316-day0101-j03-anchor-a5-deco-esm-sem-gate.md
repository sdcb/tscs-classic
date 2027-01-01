# Experiment 0316: day0101 j03-anchor a5 decorator + ESM + derived inference gate

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-anchor` a5 integration.
- Status: **Accepted local integration and complete serial gate.** Gate HEAD
  `d2e0f0961bd1024792b54bd7df86fb1367a1aec6` on `holiday/j03-anchor`, based on a4
  documentation commit `92b9714588f69970d4bdbbd5e77e0471d6c8595a`. Version remains **0.6.0**.
  No push, tag, release, version change, performance sampling, or performance claim was made.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript submodule
  `5848bc5157b22ff7f4e3369f4645a514a433b15f`, fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen rc6-g2
  reference SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` stayed
  unchanged. The adjacent baseline is `baseline-0.6.0-rc6-g2-j03a5-r5`.

## Accepted and rejected sibling work

- Accepted `j03-deco` final decorator-on-enum parser recovery as local commit
  `becd28b0b2a9ea50df31b568b5c640a826ebdcca`; history `0295`. Minimal
  `EnumDecoratorRecoveryRegressionTests` passed **9/9**.
- Received `j03-cond` final conditional laziness as local commit
  `b7c1ad1f4805f39fd3b19c43850dcf0693a9ebba`; its original history was renumbered `0296` and the
  source-count correction was recorded: fixed Go raw output contains **12** diagnostics, not 11.
  Minimal `ConditionalNoSpinRegressionTests` passed **5/5**, but the integrated candidate later
  exposed a real Vue stack regression. It was **rejected and reverted** in
  `f529b00387fa6c6138f672a615b1141b8897a6b9`; its history file is withdrawn and original `0296`
  is intentionally retained as a gap in the index.
- Accepted `j03-esm` final qualified enum export-assignment diagnostics as local commit
  `5381fb4ec0cd98ec6bf2ec42425474fc23a6f59c`; histories renumbered from original `0249-0253` to
  `0297-0301`. Minimal `EsmExportEqualsImportRegressionTests` passed **27/27**.
- Accepted `j03-sem` final derived method return inference as local commit
  `5d30550088fc46ce27209a84576f228919ad63ac`; histories renumbered from original `0249-0255` to
  `0302-0308`. Minimal `DerivedMethodReturnInferenceTests` passed **16/16**. An overbroad
  combined revert was undone by `d2e0f0961bd1024792b54bd7df86fb1367a1aec6` after isolation showed
  sem could be retained without cond.
- Received `j03-signature` final display/failure-chain changes as local commit
  `e2faef0e8d40dfcc43abb258cbbdd0f7bf821284`; histories were renumbered from original
  `0249-0255` to `0309-0315`. The read-only `j03-emit/artifacts/jan/bfix/REPORT.md` targeted matrix
  did not cover two existing regression tests. Full xUnit exposed:
  `ZodKeyInstantiationBoundTests.SameOverloadDeclarationWithDifferentGenericArgumentsKeepsDistinctIdentity`
  changed `[2322,2322]` to `[2719,2719]`, and
  `UniqueSymbolPropertyIdentityRegressionTests.CrossFileAliasesPreserveTheDeclaringSymbolIdentity`
  changed its fifth code from `2322` to `2719`. The change was **rejected and reverted** in
  `fe9f2a072142972f1178afb2d6f0f556eb8606f6`, with histories `0309-0315` withdrawn. This is a
  Go-backed type-error regression, not an expected-result update.

## Isolation evidence and retained rejected gates

- All migration and gate artifacts are isolated under ignored `artifacts/jan/a5/` and
  `artifacts/jan/gate/runs/j03-a5-g*/`. Failed rounds were preserved.
- `j03-a5-g1` failed full serial xUnit **4931/4933** with the two signature-code regressions above;
  build, targeted, and incremental stages passed. After reverting signature, the two regressions
  passed **2/2** (`artifacts/jan/a5/minimal/revert/revert-regressions.trx`).
- `j03-a5-g2` exposed a combined cond+sem Vue failure: AOT stderr was an
  `InsufficientExecutionStackException` in `TypeRelations.MayContainVarianceArgument` (exit
  `-1073740791`). Bounded Job probes (100 s, 1 GiB process / 2 GiB Job) reproduced exit
  `-532462766`; reverting sem alone still reproduced it, while reverting cond made Vue exit 2 and
  emit diagnostics normally. Reapplying sem on top of the cond revert retained exit 2, 6741-byte
  stdout, empty stderr. Cond is the necessary trigger and remains excluded.
- `j03-a5-g3` ran the retained candidate but its first R6 emit-default/Vue invocation hit the
  90 s process timeout (`completed=False`), so Compare/Audits rejected it. A fresh bounded rerun of
  the same g3 AOT completed with exit 2, empty stderr, and 6639-byte stdout. `j03-a5-g4` then
  completed R6 (Vue check/emit 17 diagnostics, emit exit 2 in 42.8 s) but failed only because the
  ignored pins metadata had not yet split the fail-to-pass improvement id from the two
  fail-to-fail stdout-fidelity ids; a 33/33 adjacent audit rehearsal against g4 confirmed the
  data. Neither failed gate was weakened or overwritten.
- `j03-a5-g5` is the single authoritative clean round: offline single-node build, targeted,
  incremental targeted, full serial xUnit, one AOT publish, probes, TypeNeg, blind105,
  official949, R6, host smokes, Compare, Audits, and every extended stage passed.

## Authoritative full gate (`j03-a5-g5`)

- Serial xUnit: **4,915/4,915 passed**, 0 failed/skipped (a4 4,863 plus 9 decorator + 27 ESM +
  16 derived-inference facts). AOT: **20,229,120 bytes**, SHA-256
  `AAC5A26EA2EFCF34977995054CDF7B7221459EF96256EE01C8A1F1540E1E438A`, in
  `artifacts/jan/gate/runs/j03-a5-g5/publish/win-x64-aot-j03-a5-g5/tscs.exe`.
- Adjacent audit **33/33**; no added or removed cases in blind105 or official949. Complete g5-vs-a4
  comparison `artifacts/jan/a5/audits/a5-g5-vs-a4-g1-full-v2.json` (SHA-256
  `92A7D9C491B203E6E13A9CDF24B95C9FA474A6D7736707C1E27A8DE0B249689D`) records full per-case
  projections and raw candidate stdout/stderr comparisons.
- TypeNeg: **60/60 Go-exact diagnostics**, reference exact **59/60** with only `056` added;
  all 60 case candidates are unchanged from a4. Official949: **754 pass / 65 fail / 130 skip**,
  non-skip raw stdout **819/819**, 0 one-sided, 0 changed vs a4.
- Blind105: **77 pass / 12 fail / 16 skip**, non-skip raw stdout **86/89**, **3 mismatches**.
  Relative to a4 exactly three cases changed, none added/removed:
  1. `blind13x6/classes/derivedclasstransitivity3-037ebabe`: fail -> pass, raw stdout/stderr,
     diagnostics, and exit now exact fixed Go.
  2. `blind13x6/decorators/decoratoronenum2-02b94e97`: fail -> fail in the packed harness because
     Go itself differs from the packed baseline (`oracle-diagnostics-match-baseline`); candidate
     stdout/stderr, exit 2, and codes `1132,1146,1128` are exact fixed Go.
  3. `blind13x6/esm-modules/importnonexportedmember7-05e08949`: same oracle-drift status remains
     fail, while candidate stdout/stderr, exit 2, and codes `1203,2595` are exact fixed Go.
  The three retained raw mismatches are NodeNext `exportassignmentexpressionisexpressionnode`,
  conditional `conditionaltypedoesntspinforever` (cond rejected), and types
  `callsignatureassignabilityininheritance6` (signature rejected). All other 102 cases are
  unchanged. Raw stdout sha256 and failed-check evidence are in
  `artifacts/jan/gate/runs/j03-a5-g5/extended/audits/blind-targets.json` and
  `artifacts/jan/gate/runs/j03-a5-g5/audits/blind105-per-case-audit-v2.json` (SHA-256
  `845927A97B3B9DB6091CD12591C74B6FD7A9BB205C3E322E3B076B5559D5E9FD`).
- R6 check+emit: Vue **17** residual (23 -> 17, six removed), Hono **28** (31 -> 28, three
  removed), routing-controllers **0**, ts-essentials **0**; direct-Go artifacts **922/922**
  byte-identical (461 JS + 461 maps), 0 added/changed diagnostics or artifacts. All eight g5
  candidate stdout/stderr files and semantic result projections equal a4. Vue emit completed
  normally in the clean round.
- Extended: Vue six generations diagnostics **17** each, callbacks `163,14,14,28,28,14`, reused
  123, shadow 0; API seven generations `17,34,17,127,17,21,17`, callbacks 163 each, shadow 0;
  Hono six `28,28,28,28,29,28`, cold/warm callbacks `204` / `204,63,32,12,203,203`; observer 320
  default **6/345/3,477** and local **7/351/3,544**, 0 failed assertions; stripped Vue Go **7** /
  candidate **24** / residual extras **17**, retaining all 7 Go sites; Zod **9/9** under
  **1536 MiB process+Job / 40 s** correctness-only; LSP true, Watch true. Real replay retains ky
  **0**, RHF **26**, type-fest 3/3, passed variants **3/5**, total R6 922 + new 182 = **1,104**
  byte-identical artifacts. Extended summary SHA-256
  `9D0845873BB0FC7F9DD13B800B7EB2D6B45FD01AF136A5B4251494FD6B6C87CD`; adjacent audit SHA-256
  `0F37417607417EF79709929506C3943E2AF5A684EB7E78A52631385311882EC5`.

## Ext3 and independent blind100

- Copied the a4-adapted ext3 entry scripts into `artifacts/jan/a5/ext3/scripts/` and ran fresh
  `a5-r1` against fixed Go and the g5 AOT under 60 s / 1 GiB process / 1.5 GiB Job per run.
  Results: tsyringe check **0/0**, emit **41/41**; ts-pattern **0/0**, emit **20/20**; fp-ts
  candidate **34** vs Go **5** = **29** extras, emit **123/123**; tsdoc check retains **1 TS2349**
  (not masked), emit **59/59**. Total **243/243** emitted files are byte-identical to fixed Go and
  to a4. A separate full comparison checked all 8 check/emit stdout/stderr byte streams and exits:
  all raw-equal to a4, problems 0 (`artifacts/jan/a5/ext3/comparisons/a5-r1-vs-a4-r1.json`,
  SHA-256 `4EBB1AFC48F3EC6A4DE1D87B98BC26B75D2A67399D0AB90E5BEAA1401207B146`). Ext3 audit summary
  SHA-256 `045BFED9B4A865B99FCA204838D13AEB38D0810F8B8E9BD17173422E8542D6D2`.
- Frozen qa blind100 inputs were copied byte-for-byte into `artifacts/jan/a5/blind100/` (manifest,
  selection lock, selector, checksums); no reselection occurred. `run-01` used only the g5 AOT.
  Result: **68 pass / 28 fail / 4 skip**, changed vs qa2 only the existing a1 scanner crash repair
  `janqa/parser-grammar/scanneres3numericliteral1-06ddcde1`; **0 changes vs a4**. Crashes **0**,
  skips **4**, invalid inputs **0**, invalid candidate outputs **0**; raw stdout **70/96**, raw
  pair **70/96**, diagnostics **70/96**, exit **86/96**. Audit
  `artifacts/jan/a5/blind-audit/run-01-audit.json` SHA-256
  `E5C9275D13470EA2CAC0B084127CEF66CA67D5338D8CD813FA7D798CCB5E4E57`.

## Residuals and limits

- Correctness-only work; no performance claim is made from any elapsed-time or memory observation.
- Retained gaps: official949 65 fail / 130 skip; blind105 12 fail / 16 skip with raw mismatches on
  NodeNext, conditional, and call-signature-inheritance; R6 Vue 17 / Hono 28; stripped Vue 17
  residual extras; RHF 26; ext3 fp-ts 29 extras and tsdoc check TS2349; blind100 28 fail / 4 skip.
- The rejected cond and signature histories remain documented here and in index entries; their
  implementation changes are absent from HEAD. Accepted sibling histories are numbered 0295 and
  0297-0308 with original numbers recorded in their files and index rows.
