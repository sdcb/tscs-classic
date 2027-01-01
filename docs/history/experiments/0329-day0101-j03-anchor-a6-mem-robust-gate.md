# Experiment 0329: day0101 j03-anchor a6 memory-query and parser-recovery gate

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-anchor` a6 integration.
- Status: **Accepted local integration and complete serial gate, with four rejected sibling
  candidates.** Gate HEAD `001639d2e60db80f2cad1673dd0d719b53f0a343` on `holiday/j03-anchor`,
  based on a5 documentation commit `402b0568dcd702631cd2482a6f671a654bab9847`. Version remains
  **0.6.0**. No push, tag, release, version change, performance sample, or performance claim.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript submodule
  `5848bc5157b22ff7f4e3369f4645a514a433b15f`, fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen rc6-g2
  candidate `FE7002D0…1DC02` stayed unchanged. Final adjacent baseline:
  `baseline-0.6.0-rc6-g2-j03a6-r5`.

## Accepted changes

- `j03-mem` m1 was merged through a three-way base at `8063c53` with zero conflicts and committed
  as `34c15dbe73622bc184d9c38d50ca3c20e39dbcf5`; its original Experiment 0263 was renumbered
  **0322**. It separates library query kind/name/case and preserves snapshot text. Minimal
  `BundledLibraryQueryKeyTests` plus `RetainComboRegressionTests` passed **6/6**.
- `j03-robust` parserFinal was merged with zero conflicts and committed as
  `6eafc31d35727320613f7e77d8ef8b781a782f47`; original Experiments 0263–0264 were renumbered
  **0327–0328**. It retains empty-variable-list recovery and the final modifier/decorator TS1123
  short-circuit. Minimal `ParserVariableDeclarationRecoveryRegressionTests` passed **28/28**.
- `q4` was deliberately not migrated, following the b4risk a6 checklist. Retained history rows
  are 0322 and 0327–0328; withdrawn numbers are recorded below rather than silently reused.

## Rejected changes and isolation evidence

- **`j03-nodenext` nxfix — rejected.** Originally committed `7ab6cee0…` with histories
  renumbered 0317–0319. Combined full xUnit exposed four Go-backed namespace/export-assignment
  failures: extra `Cannot find namespace 'React'` TS2503 in
  `CmdkGenericWaveTests.AmbientModuleNestedJsxNamespaceResolvesThroughExportedNamespace`,
  `CmdkResidualWaveTests.ExportEqualsNamespaceSynthesizedExportsPreserveTypePredicates`, and
  `CmdkResidualWaveTests.JsxElementTypeAcceptsReactNodeReturningComponents`, plus TS2883/TS2503
  in `DeclarationPortabilityWaveTests.DeclarationEmitInfersObjectAssignedDefaultExportThroughExportEqualsNamespaceType`.
  Removing newqa alone left these four failing; removing nodenext passed all four **4/4**
  (`artifacts/jan/a6/isolation/no-nodenext/no-nodenext-four.trx`). Reverted in
  `997bf96451f202d3ed32018374f7fb5a0de2024c`.
- **`j03-newqa` gen2 — rejected.** Originally committed `3c277911…` with histories 0323–0324.
  The attempted display change caused four existing Go-backed regressions: BrandSym/BrandLit
  aliases were expanded, callable-owner `this`/intersection display was lost, Promise generic
  errors lost the `S` alias, and FieldErrors errors lost the outer target and reason chain.
  Bounded fixed-Go replays under `artifacts/jan/a6/probes/display-*-go` versus
  `display-*-candidate` showed candidate divergence from Go in all four; original test
  expectations were correct. The tentative test adjustment `b425326` was reverted in
  `b2752587…`; no test was weakened. Newqa was reverted in `637b1077…`. The constructor-display
  gains remain available only as rejected evidence, not as product behavior.
- **`j03-q3` q31Final — rejected.** Originally committed `b1c6362…` with histories 0325–0326.
  Targeted cohort `targeted-cross-file-global` failed
  `ExploratoryV9JsxRegressionTests.GenericJsxAttributesAndChildrenUseInferredLiteralAndPolymorphicThisContexts`
  with an extra TS2322 at `file.tsx(15,10)`: `Type 'string' is not assignable to type '"x"'`.
  Isolating no-condB and no-newqa still failed; no-q3 passed **1/1**
  (`artifacts/jan/a6/isolation/no-q3/no-q3-jsx.trx`). Reverted in `997b86c2…`.
- **`j03-condB` coBFinal — rejected.** Originally committed `e3b647d…` with conflict-renumbered
  histories 0320–0321. Minimal conditional/cycle tests passed **7/7**, and a bounded managed Vue
  probe exited 2 with 17 diagnostics and no crash. However full gate `j03-a6-g4` changed one
  Hono residual TS2769 reason chain at `src/helper/route/index.ts(131,43)` in both check and
  emit (old `{ [Symbol.match](string: string): RegExpMatchArray | null; }` to `string | RegExp`),
  failing the frozen adjacent R6 position/removal audit even though counts remained 28 and
  artifacts 922/922. Fixed Go executes the Hono project with zero diagnostics, so this residual
  text drift cannot be claimed as Go improvement. Reverted in `001639d2…`.
- Earlier failed rounds are preserved without overwrite: g1 exposed the newqa changed alias
  assertion; g2 exposed the q3 JSX extra diagnostic; g3's eight full-xUnit failures separated
  into the four nodenext semantic failures and four newqa display failures; g4 passed Compare
  but failed the two R6 residual-text checks from condB. `artifacts/jan/a6/` retains merge,
  minimal, probe, and isolation evidence.

## Authoritative full gate (`j03-a6-g5`)

- Offline single-node Release build, targeted cohorts and incremental targeted stages passed.
  Full serial xUnit: **4,945/4,945 passed**, 0 failed/skipped. One local AOT publish:
  **20,243,968 bytes**, SHA-256
  `CA77D5ABF119B92C6B79BD4A733D69B214661C056982C4FE24B74158DF473BD7`, in
  `artifacts/jan/gate/runs/j03-a6-g5/publish/win-x64-aot-j03-a6-g5/tscs.exe`.
- Main adjacent audit **33/33**; extended audit PASS. Full a6-vs-a5 comparison
  `artifacts/jan/a6/audits/a6-g5-vs-a5-g5-full.json` (SHA-256
  `F10F6B882036F10C9EE098C2C3D7487F5311E2B74FA0A9295A4A904539AC6858`) shows complete per-case
  projections: blind105 changed **0**, TypeNeg changed **0**, official949 changed **0**, R6
  check/emit raw candidate files changed **0**, extended ten key fields equivalent **10/10**.
- TypeNeg **60/60 Go-exact** (reference exact 59/60 with only 056 added). Official949
  **754/65/130**, non-skip raw stdout **819/819**, 0 one-sided or candidate changes from a5.
- Blind105 **77/12/16**, non-skip raw stdout **86/89**, three mismatches: NodeNext
  `exportassignmentexpressionisexpressionnode`, conditional `conditionaltypedoesntspinforever`,
  and call-signature `callsignatureassignabilityininheritance6`. All three belong to rejected
  sibling candidates; the only accepted improvements versus a4 remain the a5 derived-class
  fail-to-pass and the decorator/ESM raw-stdout fidelity changes.
- R6 check+emit: Vue **17**, Hono **28**, routing-controllers **0**, ts-essentials **0**;
  direct-Go artifacts **922/922** byte-identical (461 JS + 461 maps), no changed residual text.
  Extended: Vue six **17** each with callbacks `163,14,14,28,28,14`, reused 123, shadow 0; API
  seven `17,34,17,127,17,21,17`; Hono six `28,28,28,28,29,28`; observer 320 default
  **6/345/3,477** and local **7/351/3,544**; stripped Vue Go **7** / candidate **24** / extras
  **17** with all seven Go sites retained; Zod **9/9** under 1536 MiB process+Job / 40 s
  (correctness-only); LSP and Watch pass; real replay retains ky **0**, RHF **26**, type-fest
  3/3, passed variants **3/5**, and R6 922 + 182 = **1,104** byte-identical artifacts.
  Extended summary SHA-256 `C097BB4286805E4C9AB93A31102509FF5F2841806037B7AD0270B0993BA816D7`;
  adjacent audit SHA-256 `A47E5B0854E53D9309EF448ECAF78F8DC7A01A0E047E0E196A9DEEF53DDCA7F6`.

## Ext3 and independent blind100

- Fresh ext3 `a6-r1` used the g5 AOT against fixed Go: tsyringe check **0/0**, emit **41/41**;
  ts-pattern **0/0**, emit **20/20**; fp-ts **34 vs Go 5 = 29 extras**, emit **123/123**; tsdoc
  check retains **1 TS2349** and emit **59/59**. All **243/243** files match Go and a5/a4
  byte-for-byte; all eight check/emit stdout/stderr streams and exits are raw-equal to a5/a4
  (`artifacts/jan/a6/ext3/comparisons/a6-r1-vs-a5-r1.json`, SHA-256
  `4EBB1AFC48F3EC6A4DE1D87B98BC26B75D2A67399D0AB90E5BEAA1401207B146`). Ext3 audit summary
  SHA-256 `F4D6A5F7399D8B2322EB698CBA09CA560757EA451E5239A37B0557E8886BC69C`.
- Fixed qa blind100 was copied byte-for-byte to `artifacts/jan/a6/blind100/` and run once with
  the g5 AOT (`artifacts/jan/a6/blind-runs/run-01`, immutable inputs). Result **68 pass / 28
  fail / 4 skip**, **0 changes versus a5**; only the prior a1 scanner repair differs from qa2.
  Crashes **0**, skips **4**, invalid inputs **0**, invalid candidate outputs **0**; raw stdout
  **70/96**, pair **70/96**, diagnostics **70/96**, exit **86/96**. Audit SHA-256
  `59D8787767383E10D1774C960569470CF125B7C0E04DE56ACCA2A1855537A2FF`.

## Residuals and blockers

- The expected at-least-three improvements on the fixed blind100 did **not** occur: observed
  changes versus a5 are **0**. The sibling candidates carrying those gains were rejected for
  concrete Go-backed regressions; no test, input, gate threshold, or expectation was weakened
  to manufacture improvements.
- Retained gaps: official949 65 fail/130 skip; blind105 12 fail/16 skip with raw mismatches on
  NodeNext, conditional, and call-signature inheritance; R6 Vue17/Hono28; stripped 17 extras;
  RHF26; ext3 fp-ts29 extras and tsdoc check TS2349; blind100 28 fail/4 skip.
- Correctness-only work; no performance claim.
