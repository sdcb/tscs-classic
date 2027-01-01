# Project state

Updated: 2027-01-02

## Phase

Open-source preview (`v0.7.0`) of tsc# (`tscs`) Classic, an independent C#/.NET implementation of
the TypeScript compiler. This repository is the Classic line at `sdcb/tscs-classic`. Classic is the
original implementation; the new `sdcb/tscs` is an independent project restarted from
`typescript-go`. Executables, archives and package IDs keep the original `tscs` /
`Sdcb.TypeScriptCS.*` names. The project compares behavior against one pinned
Go oracle and explores the practical .NET Native AOT performance frontier. No numeric parity
target and no upstream-tracking commitment. The `v0.5.0` release baseline is tag `72f6fe7`;
earlier post-release night-shift gates are separate evidence and are not part of that tag.
The latest recorded validation snapshot is gate round `j03-a6-g5` at HEAD `001639d`, recorded in
[Experiment 0329](docs/history/experiments/0329-day0101-j03-anchor-a6-mem-robust-gate.md);
it predates the `v0.7.0` version bump and keeps the frozen rc6-g2 reference and its historical
`0.6.0` version metadata unchanged.

## v0.7.0 release preparation (2027-01-02)

- Active version surfaces `Directory.Build.props`, `CompilerVersion`, `tscs-lsp` server info,
  `tscs-oom-probe` and the `eng/` expected-version checks are set to `0.7.0`.
- Current repository links and package metadata point to `sdcb/tscs-classic`; the `tscs`
  executable/archive names and `Sdcb.TypeScriptCS.Core` / `Sdcb.TypeScriptCS.Cli` package IDs are
  unchanged.
- `docs/releases/v0.7.0.md` records the Classic preview changes and limitations from main
  through `j03-a6`; no `v0.7.0` post-bump build or test gate is recorded here.

## Frozen inputs

- `typescript-go`: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
- Fixed Go oracle executable: 29,468,672 bytes, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`
- TypeScript submodule: `5848bc5157b22ff7f4e3369f4645a514a433b15f`
- Go oracle toolchain: 1.26.3
- .NET SDK used for release builds: 11.0.101 (development runtime 11.0.1)
- Primary benchmark platform: quiet Windows Server 2025 x64 host 3800X, AMD Ryzen 9 5950X
  16C/32T (fixed 3401 MHz), 128 GiB RAM; binaries built with .NET SDK 11.0.101

## Working end to end

- UTF-8 source text and byte spans with BOM/UTF-16 decoding, line mapping and position projection
- scanner and typed parser for modern TypeScript and TSX; depth guards against stack exhaustion;
  all 108 bundled libraries parse with zero syntax diagnostics
- multi-file module graph/binder, relative resolution, `node_modules` package resolution
  (`types`, `typings`, `exports`, `imports`), `tsconfig` `baseUrl`/`paths` aliases, recursive
  `extends`, `${configDir}`, `include`/`exclude`, `declarationDir`
- structural, generic, class, module and control-flow checking with `tsgo 7.1` exit conventions
- JavaScript (including downlevel transforms and CommonJS/ESM forms), declaration, declaration-map
  and V3 source-map emit
- `tscs` CLI (renamed from historical `tsc-cs` in v0.3.0), Native AOT publish, narrow single-project
  `-w/--watch` with safe changed-byte emit, explicit diagnostics-only
  `--watch --noEmit --incremental-local`, and `Sdcb.TypeScriptCS.Core` / `Sdcb.TypeScriptCS.Cli`
  packages attached to tag-driven GitHub Releases
- source-built `net11.0` experimental hosts under `tools/`, including `tscs-lsp`, `tscs-watch`,
  the incremental observer, LSP scenarios and WarmLab; these are not packaged or released as `tscs`
- six runnable LINQPad 9 program queries packed under `linqpad-samples/` in Core with the
  `linqpad-samples` NuGet tag and verified against a .NET 11 query host
- Native AOT performance sprint: contextual object-literal certificate reuse, parallel
  checking of eligible isolated modules, certified literal object declaration fast paths,
  a bounded pure inline-object type shape cache, parser/scanner and JavaScript emit hot
  paths, and bounded parallel emit generation with sequential source-order writes
- all 108 pinned standard-library declaration files embedded as resources (SHA-256 verified);
  generated catalog of all 2,130 pinned upstream diagnostic templates
- paired differential benchmark harness with byte-level output, work metrics, elapsed/CPU/RSS and
  noise-control reporting
- reproducible four-tool black-box benchmark runner with quiet-host gates and all supported mode
  comparisons (tsgo, tsc-rs 0.9.0, tsrs 7.1.0) and explicit N/A evidence
- manifest-driven conformance runner over pinned official compiler cases, including frozen
  held-out v1-v8 and 16 frozen real projects
- deterministic robustness harness covering malformed UTF-8, deep nesting, long tokens,
  diagnostic storms, large inputs, module graphs and seed-driven token soup

## Historical pre-bump validation snapshot: jan memory-query/parser-recovery integration (j03-a6-g5, 2027-01-01)

The a1–a6 snapshots below were recorded at version `0.6.0` before the `0.7.0` bump; their
counts, hashes and version strings are preserved as historical evidence.

- Clean gate HEAD `001639d2e60db80f2cad1673dd0d719b53f0a343` on `holiday/j03-anchor`,
  based on a5 documentation commit `402b056`. Accepted `j03-mem` m1 (history 0322) and
  `j03-robust` parserFinal (0327-0328). Rejected with retained evidence: nodenext nxfix
  (four Go-backed namespace/JSX/declaration regressions; no-nodenext passed 4/4), newqa
  gen2 (four fixed-Go display regressions; tentative test edit reverted), q3 q31Final
  (additional JSX TS2322; no-q3 passed 1/1), and condB coBFinal (Hono R6 residual TS2769
  text drift in check/emit without Go support). q4 was not migrated. Version remains
  `0.6.0`; no push/tag/release and no performance claim.
- Single-node offline Release build: 0 warnings / 0 errors; full serial xUnit
  **4,945/4,945 passed**. One local Native AOT: **20,243,968 bytes**, SHA-256
  `CA77D5ABF119B92C6B79BD4A733D69B214661C056982C4FE24B74158DF473BD7`.
- Main adjacent audit **33/33**, extended audit PASS. TypeNeg **60/60 Go-exact** (reference
  59/60 only 056); official949 **754/65/130**, non-skip raw stdout **819/819**; blind105
  **77/12/16**, raw **86/89** with mismatches on rejected NodeNext, conditional, and
  call-signature candidates. All per-case projections unchanged versus a5.
- R6 check+emit Vue **17** / Hono **28** / 0 / 0, direct-Go **922/922** artifacts, no residual
  text drift. Extended Vue six **17** each, API seven **17,34,17,127,17,21,17**, Hono six
  **28,28,28,28,29,28**, observer 320 **6/345/3,477** and **7/351/3,544**, stripped Vue
  **7/24/17**, Zod **9/9** under 1536 MiB process+Job / 40 s correctness-only, LSP/Watch
  pass, real replay ky **0**, RHF **26**, passed variants **3/5**, **1,104** byte-identical
  artifacts. Extended summary SHA-256 `C097BB42…3BA816D7`.
- ext3 fresh `a6-r1`: tsyringe 41/41, ts-pattern 20/20, fp-ts **34 vs Go 5 = 29 extras** /
  emit 123/123, tsdoc check 1 retained TS2349 / emit 59/59; **243/243** bytes match Go and
  a5, all eight raw stdout/stderr streams and exits raw-equal to a5.
- Frozen qa blind100 `run-01` with the g5 AOT: **68/28/4**, 0 changes vs a5 (only prior a1
  scanner fix differs from qa2), 0 crashes, 4 skips, invalid 0/0, raw stdout 70/96. Fixed
  blind100 improvements observed **0**, short of expected at least three because the sibling
  candidates carrying gains were rejected for regressions.
- Residual gaps remain official949 65/130, blind105 12/16, R6 Vue17/Hono28, stripped 17
  extras, RHF26, ext3 fp-ts29 and tsdoc TS2349, blind100 28/4.

## Historical pre-bump validation snapshot: decorator/ESM/derived-inference integration (j03-a5-g5, 2027-01-01)

- clean final gate HEAD `d2e0f0961bd1024792b54bd7df86fb1367a1aec6` on
  `holiday/j03-anchor`, based on a4 documentation commit `92b9714`. Accepted sibling finals:
  decorator-on-enum recovery (history 0295), qualified-enum ESM diagnostics (0297-0301), and
  derived method return inference (0302-0308). Conditional laziness (0296) and recursive
  signature display/failure chains (0309-0315) were integrated, tested, then rejected and
  reverted. Cond was isolated as the trigger of a combined Vue
  `InsufficientExecutionStackException` in `TypeRelations.MayContainVarianceArgument`; the
  signature change regressed two existing Go-backed xUnit cases from TS2322 to TS2719. Both
  rejection trails and failed g1-g4 evidence are retained. No version or release metadata
  changed and no performance claim is made.
- Offline single-node Release build: 0 warnings / 0 errors; serial xUnit **4,915/4,915 passed**,
  0 failed/skipped. One local Native AOT: **20,229,120 bytes**, SHA-256
  `AAC5A26EA2EFCF34977995054CDF7B7221459EF96256EE01C8A1F1540E1E438A`, `Version 0.6.0`.
- TypeNeg **60/60 Go-exact** (reference 59/60, only 056 added), 0 case changes vs a4;
  official949 **754/65/130**, non-skip raw stdout **819/819**, 0/949 changes vs a4. R6 Vue
  **17** / Hono **28** / 0 / 0, direct-Go **922/922** artifacts; main adjacent audit **33/33**.
  Extended Vue six **17** each with callbacks **163,14,14,28,28,14**; API seven
  **17,34,17,127,17,21,17**; Hono six **28,28,28,28,29,28**; observer 320 default
  **6/345/3,477**, local **7/351/3,544**, 0 failures; stripped Vue **7 / 24 / 17 extras** with
  7/7 Go sites retained; Zod **9/9** under 1536 MiB process+Job / 40 s (correctness-only); LSP
  and Watch smokes pass. Real replay retains ky **0**, RHF **26**, type-fest 3/3, passed variants
  **3/5**, total R6 922 + new 182 = **1,104** byte-identical artifacts.
- blind105 **77/12/16**, non-skip raw stdout **86/89**, 3 raw mismatches. Exactly three changes
  vs a4: derived-class transitivity fail->pass (Go-exact), decorator-on-enum and
  import-nonexported-member remain fail only because Go differs from packed baseline while raw
  stdout/stderr and codes now exactly match fixed Go; NodeNext, conditional, and call-signature
  inheritance remain the three raw mismatches. All other 102 cases unchanged.
- ext3 fresh `a5-r1`: tsyringe emit **41/41**, ts-pattern **20/20**, fp-ts **34 vs Go 5 = 29
  extras** and emit **123/123**, tsdoc check retains **1 TS2349** and emit **59/59**; total
  **243/243** emitted files byte-identical to Go and a4, with all 8 stdout/stderr streams raw-equal
  to a4. Frozen blind100 `run-01`: **68/28/4**, 0 changes vs a4 (only the prior a1 scanner fix
  differs from qa2), crashes 0, skips 4, invalid inputs/outputs 0/0, raw stdout **70/96**.
- Residuals: official949 65 fail / 130 skip; blind105 12 fail / 16 skip; R6 Vue17/Hono28;
  stripped 17 extras; RHF26; ext3 fp-ts29 extras and tsdoc check TS2349; blind100 28 fail / 4 skip.

## Historical pre-bump validation snapshot: vFixFinal/ky1/tsdoc/fp1/documentSymbol integration (j03-a4-g1, 2027-01-01)

- clean final gate HEAD `5164c656269f76a7ddc71755d1cd630897404fa0` on
  `holiday/j03-anchor`, based on a3 documentation commit `e6f1664`. Approved final
  vFix/vFixFinal, ky1Final, tsdocFinal, fp1Final, and docSymFinal changes were merged while
  preserving all a3 changes; histories were renumbered 0283–0294. The a3 `SemanticQueryRecorder`
  conflict was resolved by keeping the newer removal of the unsupported-alias gate and
  retaining docSym's document-symbol recording/query contract. No version or release metadata
  changed and no performance claim is made
- checka3 repair: the two a3 vflow regressions are fixed; bounded post-integration replay
  matches fixed Go on **5/5** vflow counterexample inputs (`vflow-aliased-enum-false`
  variants and `vflow-alias-display`). Recheck of `f65b3dd`: fixed Go emits **TS7022 on
  4/4** anonymous-indexed inputs, while tscs emits its TS2322 self-display text; the four
  exact single-diagnostic/no-TS7022 tests remain self-display guards, are not claimed as
  Go-equivalent, and were not weakened
- offline single-node Release build: 0 warnings / 0 errors; merged branch regressions
  **82/82**, DocumentSymbol real-stdio **15/15**. Serial xUnit **4,863/4,863 passed**, 0
  failed/skipped. Final one-round AOT: **20,191,744 bytes**, SHA-256
  `89D754B8E4335D933A44C11E30DBDA99A931A9132C63578A745B23E2CAE3DDE7`, `Version 0.6.0`
- preserved a3 frozen counts: TypeNeg **60/60** (only 056), blind105 **76/13/16**, non-skip
  raw stdout **83/89**, 105 identical; official949 **754/65/130**, raw **819/819**, 949
  identical; R6 Vue **17** / Hono **28** / 0 / 0, direct-Go **922/922** artifacts;
  main adjacent audit **33/33**. Extended: Vue six **17** each and callbacks
  **163,14,14,28,28,14**; API seven **17,34,17,127,17,21,17**; Hono six
  **28,28,28,28,29,28**; observer 320 default **6/345/3,477**, local **7/351/3,544**, 0
  failures; stripped Vue **7 / 24 / 17 extras** retaining 7/7 Go sites; Zod **9/9** under
  1536 MiB process+Job / 40 s (correctness-only); LSP and Watch smokes pass
- real replay improves only ky: **6→0** diagnostics in check/emit (all nine baseline stdout
  lines removed, exit 0 matches Go, ky emit **62/62** artifacts); RHF remains **27→26**
  (one `getValidateError.ts(16,7)` line removed, **120/120** artifacts); replay passed
  variants **3/5**, total R6 922 + new 182 = **1,104** byte-identical artifacts
- ext3 copied gate run `a4-r1` (new ignored directory; fixed Go + a4 AOT, check/emit):
  `tsyringe` 0/0 and emit **41/41**, `ts-pattern` 0/0 and emit **20/20**, `fp-ts`
  diagnostics 34 vs Go 5 = **29 extras** (a2 52 extras), emit **123/123**, and `tsdoc`
  check retains **1 TS2349** (not masked) while emit becomes **59/59 byte-identical**
  (a2 **56/59**). All Job/timeout/memory/output-cap invariants passed
- frozen independent blind100 ran once with the g1 AOT: qa2 **67/29/4**, a3 **68/28/4**,
  a4 **68/28/4**; all 100 cases identical to a3 (0 changed), only the a1 scanner crash
  repair differs from qa2. Crashes **0/0**, skips **4** (`custom-lib-fixture`), invalid
  inputs/outputs **0/0**, raw stdout **70/96**, pair **70/96**, diagnostics **70/96**, exit
  **86/96**. Residuals: official949 65/130, blind105 13/16, R6 Vue17/Hono28, stripped 17
  extras, RHF26, ext3 fp-ts29 extras and tsdoc check TS2349, blind100 28 failures / 4 skips

## Historical pre-bump validation snapshot: vflow/neg/Hono/inc/ref integration (j03-a3-g3, 2027-01-01)

- clean final gate HEAD `ec94accfc8f8d8acec8560254ea421f7c7352ed8` on
  `holiday/j03-anchor`: approved final vflow, neg, H1, inc, and ref changes were merged from
  common base `8500b3e` while preserving all a1/a2 edits; 19 branch histories were retained
  and renumbered 0263–0281. Stale display expectations were reconciled in `f65b3dd`, and the
  approved inc re-export local-reuse observer contract was reconciled in `ec94acc`. No
  version or release metadata changed and no performance claim is made
- offline single-node Release build: 0 warnings / 0 errors; targeted new regressions
  **28/28**, inc cold/warm/local-reuse cohort **109/109**, integrated ref/LSP/query cohort
  **89/89**, display reconciliation **20/20**. Serial xUnit **4,823/4,823 passed**, 0 failed,
  0 skipped. Final g3 AOT: **20,139,008 bytes**, SHA-256
  `7A4BE12897E0889DC30D52A71101E98E0C81FA8EDE107F4C6DB40B44C525DDA6`, `Version 0.6.0`
- TypeNeg **60/60 Go diagnostic-key exact**, only `056-cycle-target-index-any` moves
  (frozen g2 59/60; against g2 reference candidate `referenceExact=59`, added 1, removed 0).
  blind105 remains **76/13/16**, non-skip raw stdout **83/89**, 105 projections identical;
  official949 remains **754/65/130**, raw **819/819**, 949 identical; main adjacent audit
  **33/33**
- R6 direct-Go artifacts remain **922/922** (461 JS + 461 map), zero additions/changes and
  check==emit. Vue goes **23→17** by exactly six removals
  (`cacheStatic.ts(58,7)`, `transformElement.ts(818,33)`, `vFor.ts(89,13)`,
  `vFor.ts(89,21)`, `utils.ts(601,5)`, `directives.ts(170,9)`). Hono goes **31→28** by three:
  intended `secure-headers.ts(95,7) TS2740` plus two Go-verified vflow removals in
  `src/jsx/dom/render.ts` at `(662,35) TS2532` and `(933,9) TS2349`; fixed Go has zero Hono
  diagnostics, so both extras are false-positive removals, not regressions
- extended gates: Vue six generations **17** each with unchanged callbacks
  **163,14,14,28,28,14**; API seven generations **17,34,17,127,17,21,17** with callbacks 163
  and shadow 0 (same six-source removal in each generation); Hono six cold/warm diagnostics
  **28,28,28,28,29,28** with unchanged callbacks **204** cold / **204,63,32,12,203,203** warm;
  observer 320 default **6/345/3,477**, local **7/351/3,544**, zero failed assertions with
  the updated re-export local-reuse contract; Zod **9/9** under **1536 MiB process+Job /
  40 s** (correctness-only, no performance run); stripped Vue Go **7** / candidate **24** /
  residual **17**, retaining all 7/7 Go sites and the same six exact removals; real replay
  stays ky **3** / RHF **26** with ky **62/62**, RHF **120/120**, total **1,104**
  byte-identical artifacts; LSP and Watch host smokes pass
- frozen independent blind100 ran once with the g3 AOT and no reselection: recomputed qa2
  baseline **67/29/4**, a2 **68/28/4**, a3 **68/28/4**; all 100 cases are substantively
  identical to a2 (0 changed). Candidate/oracle crashes **0/0**, skips **4**
  (`custom-lib-fixture`), invalid inputs/outputs **0**, raw stdout **70/96**, raw pair
  **70/96**, parsed diagnostics **70/96**, exit code **86/96**. Residuals remain official949
  65/130, blind105 13/16, R6 Vue 17 / Hono 28, stripped 17 extras, replay ky 3 / RHF 26,
  and blind100 28 failures / 4 skips
- retained intermediate evidence: g1 failed before AOT on four stale neg display strings;
  g2 exposed the additional Go-verified vflow Hono removals and old observer re-export
  fallback assertions. Their logs/reports and revised audits remain; final clean g3 ran
  end-to-end once on committed HEAD

## Historical pre-bump validation snapshot: weak22 + Route A integration (j03-a2-g1, 2027-01-01)

- clean integration gate HEAD `8d68bfba25e4f0c27bc377f8d50e96cff7fa1783`, based on a1
  documentation commit `5744cb4`; approved final weak22 (primitive wrapper weak gates plus
  the prior weak/weak2 series) and Route A (exact partitioned instantiation keys with the
  prior count/count2 decisions) changes were migrated with their histories renumbered
  0256–0261. Weak22 erratum: **12 positives at source lines 26–37** (not 13 at 26–38) and
  8 negatives at lines 39–46. No version or release metadata changed and no performance
  claim is made
- offline single-node Release build: restore/build exit 0; targeted weak22 cohort
  **23/23**, String/Set cohort **7/7**, routeA ten-class cohort **79/79** with TRX retained.
  Serial xUnit **4,751/4,751 passed**, 0 failed, 0 skipped (a1's 4,742 plus nine approved
  Facts: seven weak22 and two exact-key tests). One local Native AOT `win-x64` candidate:
  **20,085,248 bytes**, SHA-256
  `426043E75E995EDC00A3D5958853B89435C05B00984DA77843DBD6FDE19EEF54`, reporting
  `Version 0.6.0`
- strict rc6-g2 parity for unaffected gates: TypeNeg **59/60** zero changes; blind105
  **76/13/16**, executed non-skip raw stdout **83/89**, 105 projections identical;
  official949 **754/65/130**, executed non-skip raw stdout **819/819**, 949 identical; R6
  Vue **23** / Hono **31** / routing-controllers **0** / ts-essentials **0**, check==emit,
  **922/922** direct-Go artifacts; main adjacent audit **33/33**
- extended gates passed: Vue six generations **23**, callbacks **163,14,14,28,28,14**; API
  diagnostics **23,40,23,133,23,27,23**, callbacks 163 each; Hono diagnostics
  **31,31,31,31,32,31**, warm callbacks **204,63,32,12,203,203**; 320-step observer default
  **6/345/3,477**, local **7/351/3,544**; stripped Vue **7 / 30 / 23 residual extras**; Zod
  **9/9** under **1536 MiB process+Job / 40 s** (correctness-only; no performance run); LSP
  and Watch smokes pass. Real replay output comparison is line-exact against frozen g2:
  ky **6→3** removes exactly three diagnostic sites (`Ky.ts(516,4)`, `Ky.ts(726,31)`,
  `normalize.ts(89,2)`) plus the normalize continuation line with 0 additions; RHF
  **27→26** removes exactly `getValidateError.ts(16,7)` with 0 additions; all other code
  counts/stderr/exits unchanged, artifacts remain ky **62/62**, RHF **120/120**, R6 922 +
  new 182 = **1,104** byte-identical. Public API note: `TypeAliasLinks.Instantiations` key
  type changes from `string` to public `InstantiationKey`, requiring external consumer
  migration. Hash tests cover one injected equal-hash collision to prove exact part equality
  and non-aliasing, not production hash distribution or exhaustive collision coverage
- frozen independent blind100 ran once with this round's AOT and no reselection: recomputed
  qa2 raw baseline **67/29/4**, a1 **68/28/4**, a2 **68/28/4**; all 100 cases are
  substantively identical to a1 (0 changed). Relative to qa2 the only change remains the a1
  scanner crash repair. Candidate/oracle crashes **0/0**, skips **4** (`custom-lib-fixture`),
  invalid inputs/outputs **0**, executed-set raw stdout **70/96**, stdout+stderr pair
  **70/96**, parsed diagnostics **70/96**, exit code **86/96**. Residuals remain TypeNeg 056,
  official949 65/130, blind105 13/16, R6 Vue 23 / Hono 31, stripped 23, real replay ky 3 /
  RHF 26, and blind100 28 failures / 4 skips

## Historical pre-bump validation snapshot: scanner/Watch/LSP integration (j03-a1-g1, 2027-01-01)

- clean integration gate HEAD `a6c5161769c3c096b9032332508143d083dd0107`; approved sibling
  fixes cover the scanner EOF/zero-exponent crash (`ES3NumericLiteral1`) and TS1124 contract,
  Watch external extended-config directory rebind/handle invalidation, and LSP dynamic
  watched-file registration/lifecycle hardening. Histories preserve the original branch
  numbers and rejected alternatives; no version or release metadata changed
- offline single-node Release build: restore/build exit 0; serial xUnit **4,742/4,742 passed**,
  0 failed, 0 skipped (4,725 rc6-g2 plus 17 approved Scanner/Watch/LSP cases). One local
  Native AOT `win-x64` candidate was built: **20,074,496 bytes**, SHA-256
  `40D308C83865A03040DC696098567F59670D69BE99BC7324203B32E4D7AD3FBF`, reporting
  `Version 0.6.0`; no performance claim is made
- strict parity against frozen rc6-g2: TypeNeg **59/60** with zero changes; blind105
  **76/13/16**, executed non-skip raw stdout **83/89**, all 105 projections identical;
  official949 **754/65/130**, executed non-skip raw stdout **819/819**, all 949 identical;
  R6 Vue **23** / Hono **31** / routing-controllers **0** / ts-essentials **0**, check==emit,
  **922/922** direct-Go artifacts (461 JS + 461 map), zero additions/changes/removals; main
  adjacent audit **33/33** passed
- extended gates passed: Vue six generations **23** diagnostics and callbacks
  **163,14,14,28,28,14**, 123 reused sources, shadow 0; API diagnostics
  **23,40,23,133,23,27,23**, callbacks 163 each, shadow 0; Hono diagnostics
  **31,31,31,31,32,31**, cold 204 each / warm **204,63,32,12,203,203**; 320-step observer
  default **6/345/3,477**, local **7/351/3,544**, zero failed assertions; Zod **9/9** under
  **1536 MiB process+Job / 40 s**; stripped Vue **7 / 30 / 23 residual extras**; real replay
  `ky` **6** / `react-hook-form` **27** with **62/62** and **120/120** artifacts, R6 922 +
  new 182 = **1,104** byte-identical artifacts; LSP and Watch host smokes pass
- independent frozen blind100 (`jan-qa-blind-20270101-v1`, manifest
  `31B254AF…0F92A194`, selection lock `433AF031…E984C6D`, selector `E6FCF23D…065EC5B`)
  ran once with this round's AOT and no reselection. Recomputed raw qa2 baseline was
  **67 pass / 29 fail / 4 skip**; integrated result is **68 pass / 28 fail / 4 skip**,
  0 candidate/oracle crashes, 0 invalid inputs/outputs, 4 unchanged `custom-lib-fixture`
  skips, raw stdout **70/96**, raw stdout+stderr pair **70/96**, parsed diagnostics
  **70/96**, exit code **86/96**. Exactly one case changed substantively:
  `janqa/parser-grammar/scanneres3numericliteral1-06ddcde1` moved from crash fail
  (exit `-1073740791`, 1,229-byte stderr, 16 unparsed lines) to pass (exit 0 matching
  oracle, empty stderr, 0 unparsed lines); all other 99 projections are identical
- retained tooling note: the first extended wrapper stopped before RealReplay because the
  ignored gate lacked the read-only replay provenance helper; failure logs were preserved,
  the exact helper was migrated, and `RealReplay,Audit` resumed successfully on the same
  AOT/round. Residual TypeNeg/official/blind105/R6/stripped/replay/new100 failures and skips
  remain unchanged; no performance conclusion is drawn

## Historical v0.6.0 final verification snapshot (rc6 gate, 2027-01-01)

- final release candidate gate: clean HEAD `0b1120d` (six-line `0.6.0` version commit `794bddd`
  plus accepted cross-module augmentation resolver fix and five tests in `0b1120d`), recorded in
  [Experiment 0248](docs/history/experiments/0248-day0101-anchor-rc6-v060-final-gate.md). The
  rc6 `Version 0.6.0` candidate is compared strictly against read-only a4 g1 `857f203`; rc6-g1's
  wrong-reference failure, rc6-g2's initial TypeNeg expectation failure, and the pre-Zod missing
  template stop remain preserved in ignored rc6 evidence
- offline single-node Release build: restore/build exit 0; serial xUnit **4,725/4,725 passed**,
  0 failed, 0 skipped (a4's 4,720 plus five scopeFix Facts). Native AOT `win-x64`:
  **20,064,768 bytes**, SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`, reporting
  `Version 0.6.0`; this local gate hash is not a GitHub release attachment
- strict zero change vs a4: TypeNeg **59/60** with zero case changes; blind105 **76 pass / 13 fail
  / 16 skip**, raw stdout **83/89**, all 105 projections identical; official949 **754/65/130**,
  raw **819/819**, all 949 identical; R6 Vue **23** / Hono **31** / routing-controllers **0** /
  ts-essentials **0**, 0 added/changed/removed, check==emit and **922/922** direct-Go artifacts
- Vue six generations keep **23** diagnostics, callbacks **163 baseline then 14/14/28/28/14**,
  123 reused sources and shadow 0; API diagnostics remain **23,40,23,133,23,27,23**, callbacks
  **163** each, no local reuse, shadow 0; Hono diagnostics **31,31,31,31,32,31**, cold **204**
  each / warm **204/63/32/12/203/203**, library order and shadow 0. Observer 320: default
  **6/345/3,477**, local **7/351/3,544**, 0 failed assertions
- bounded AOT Zod **9/9** under **1536 MiB process+Job / 40 s**, including
  `usage-classic-minimal`; all exit 2 with normalized stdout exact, Job attached, inputs
  unchanged, no timeout/OOM. Worst peaks are **845.0 MiB process / 846.3 MiB Job**; raw exact is
  0/9 only from candidate CRLF
- stripped-directive Vue remains Go **7** / candidate **30** / **23** residual extras; frozen
  real replay keeps `ky` **6** with **62/62** artifacts and `react-hook-form` **27** with
  **120/120**; R6 922 + new 182 = **1,104** byte-identical artifacts; LSP/Watch host smokes pass
- scopeFix: `InterfaceSymbol` and `TypeResolver` retain each merged constraint/default syntax
  with its declaration resolver, fixing colliding-use-site-alias false TS2344/TS2322/default
  behavior; five permanent Facts raise the class to **25/25**. Independent `scopeAgain` twelve
  cases: exit codes **12/12**, LF-normalized stdout **12/12**, raw **8/12** (four line-ending-only
  differences), **7** corrected vs a4, 0 regressions. The old boundary remains: a declaration-site
  TS2344 for an invalid augmentation default violating the merged constraint is still not emitted,
  while Go's usage-site diagnostics now match

## Historical v0.6.0 a4 behavioral snapshot (2027-01-01)

- release and night-shift baselines are distinct: the published `v0.5.0` release baseline at tag
  `72f6fe7` records **4,487** unit tests, Blind105 **66/23/16** (executed raw stdout **73/89**),
  Official949 **754/65/130** (raw **819/819**), R6 Vue **42** / Hono **45** /
  routing-controllers **0** / ts-essentials **0**, and **922/922** direct-Go artifacts. The local
  night-shift anchor `30e7774` (Experiment 0212) records **4,624** tests, TypeNeg **49/60**,
  Blind105 **74/15/16** (raw **81/89**), Official949 **754/65/130** (raw **819/819**), R6 Vue
  **33** / Hono **39** / routing-controllers **0** / ts-essentials **0**, and **922/922**
  artifacts. Earlier local gates `fed6f96`, `ea42004`, `4248ff5`, `490d8ab` and `30e7774` are
  not part of the `v0.5.0` tag
- v0.6.0 a4 behavioral snapshot: clean combined gate HEAD `857f203` (product snapshot `751b683`,
  `all4+neg3`, `testPatch` overload-arity correction `4532ae2`, EOF
  whitespace normalization `c7340da`, and conflict-free history migration `857f203`), recorded in
  [Experiment 0243](docs/history/experiments/0243-day0101-anchor-a4-combined-gate.md). The direct
  adjacent comparison is a3 `490d8ab` (4,675 tests); the night anchor remains `30e7774` / 4,624
  tests. Its AOT binary reports `Version 0.5.0`, identifying the gate's historical version
  metadata
- offline single-node Release build: restore/build exit 0; serial xUnit **4,720/4,720 passed**,
  0 failed, 0 skipped; the nine direct-DLL OOM probe-path failures and pre-`testPatch`
  TS2339 failure remain only in the unaccepted full-test TRX history
- local rebuilt Native AOT `win-x64` gate binary: **20,044,800 bytes**, SHA-256
  `BB56A53CA8816D008F0C5F0F2496361D6915AB6CE0AFD48C3088CC96E5E01F37`, reporting
  `Version 0.5.0`; this is a locally rebuilt gate hash, not a GitHub release attachment
- non-semantic gates: TypeNeg **59/60 Go-exact**, only `056-cycle-target-index-any` remains,
  ten verified improvements and 0 regressions; blind105 **76 pass / 13 fail / 16 skip**, raw
  stdout **83/89 executed** (6 mismatches, 16 skips excluded), exactly one adjacent change
  `narrowfromanywithtypepredicate` fail→pass (4/4 oracle diagnostics, raw stdout exact) with the
  other 104 cases unchanged; official949 **754 pass / 65 fail / 130 skip**, raw **819/819**, 0
  changes; LSP/Watch PASS; main adjacent audit **33/33 PASS**
- R6 check/emit: Vue **26→23**, Hono **34→31**, routing-controllers **0**, ts-essentials **0**;
  exactly six allow-listed removals (three Vue blocks and three Hono diagnostics), 0 added, 0
  changed, filtered stdout byte-identical, check==emit; strict v2 diagnostic failure retained,
  full-stdout v3 authoritative; direct-Go artifacts **922/922** (461 JS + 461 maps) with 0
  regressions vs a3
- Vue six generations (initial plus five updates): diagnostics **23** each; callbacks
  **163 baseline then 14/14/28/28/14**; reused sources **123**; shadow 0; API break/recovery diagnostics
  **23,40,23,133,23,27,23**, callbacks **163** each, no local reuse, shadow 0; Hono six-generation
  diagnostics **31,31,31,31,32,31**, cold **204** each / warm **204/63/32/12/203/203**, exact
  library order and shadow 0. Observer 320: default **6/345/3,477**, local **7/351/3,544**, 0
  failed assertions
- bounded AOT Zod **9/9** under **1536 MiB process+Job / 40 s** (including
  `usage-classic-minimal`): all exit 2 with normalized stdout exact, unchanged inputs, attached
  Job and no timeout/OOM (worst peaks **844.3 MiB process / 845.6 MiB Job**); raw exact 0/9 only
  from candidate CRLF
- stripped-directive Vue: Go **7**, candidate **30**, **7/7** location/code matches, **6/7**
  exact blocks, **23** residual extras; frozen replay 3 projects / 5 variants: `type-fest`
  passes, `ky` retains 6 diagnostics with **62/62** byte-identical emit, `react-hook-form`
  retains 27 with **120/120** byte-identical; binary unchanged and R6 922 + new 182 = **1,104**
  total artifacts byte-identical
- residuals remain: TypeNeg 056 (59/60), official949 65 failures / 130 skips, R6 Vue 23 / Hono
  31, blind105 13 failures / 16 skips with 6 raw mismatches, stripped Vue 23 extras, `ky` 6 and
  `react-hook-form` 27. First-audit whitelist failure and pre-Zod missing-template stop are
  retained; migrated histories conflict-free under 0232–0242. No performance claim or speedup
  is made

## Historical `v0.4.0` snapshot (2026-12-26)

- compiler source freeze: `a7508c5`; release candidate `ed88c6a` adds version metadata `0.4.0`,
  docs, LINQPad samples and packaging checks; GitHub marks the `v0.4.0` release as a pre-release
- xUnit tests at release prep: **2,903 passed / 0 failed / 0 skipped** (2,902 frozen-anchor tests
  plus the LINQPad sample contract test)
- curated gate (209 configurations): 179 passed / 27 retained oracle-baseline discrepancies /
  3 skipped; 0 candidate-vs-oracle failures, 0 regressions
- frozen held-out v1-v9: 574 passed / 39 retained oracle-baseline discrepancies / 127 skipped;
  0 candidate-vs-oracle mismatches
- VSCode subset: 5/5 raw exact; real projects `20261223`: 4/4 PASS (raw exact 1/4,
  CRLF-only differences otherwise; LF-normalized 4/4 exact); zod: 8.34-8.96 s, 590.54-590.89 MiB,
  exact two `TS2339` diagnostics
- robustness: 432/432 cases across 16 seeds; 864/864 normal exits, 0 timeouts or abnormal exits
- frozen release Native AOT `win-x64` binary: 16,638,976 bytes, SHA-256
  `C1384289E7497DC14A592DBFCC3F310B9B602526DF3C692C89E0355A36EA2C94`
- detached 3800X bidirectional A/B vs `74cf97b` (38.78 s, 1% start load): forward/folded ratios
  `version` 1.025x/0.999x, `medium` 1.014x/1.027x, `declarations` 1.037x/1.032x,
  `huge-file` 1.043x/1.096x; geometric means 1.012x/1.021x/1.034x/1.070x; all four output
  fingerprints matched and the performance hold remains
- formal frozen-AOT reruns for real-project batches r3-r6 remain outstanding; r6 exploratory is
  0/4; audit ledger has 3 confirmed blockers, 114 confirmed should-fix entries and partial coverage

This `v0.4.0` evidence and its performance baseline remain historical. See
[`docs/history/index.md`](docs/history/index.md) for the chronological history and document map,
and `docs/` for architecture notes and experiment records.

## Known limitations

Still an early preview rather than a complete `tsc` replacement, with no full compiler-API
compatibility and an unstable public NuGet API (including the `TypeAliasLinks.Instantiations`
key change from `string` to public `InstantiationKey`); the Watch, LSP and incremental
boundaries above remain experimental. Coverage is partial: the latest recorded pre-bump
validation (`j03-a6`) retains Official949 **754/65/130** (raw stdout **819/819**), R6 Vue **17** /
Hono **28**, Blind105 **77/12/16** with raw stdout **86/89** and 3 mismatches,
stripped-directive Vue **17** extra diagnostics (Go 7 / candidate 24), `ky` **0** and
`react-hook-form` **26**, ext3 fp-ts **29** extras and tsdoc check **1 TS2349**, fixed blind100
**68/28/4** with **0** improvements versus the expected at-least-3 target, and TypeNeg matches
Go's diagnostic keys on **60/60** cases (not full diagnostic error text) while its frozen
reference remains **59/60** (`056-cycle-target-index-any`). Known
gaps include TS2774 short-circuit `&&` left-operand analysis, the pre-existing
`relative-reexport-in-augmentation` TS2305 residual, the scopeFix
invalid-augmentation-default declaration-site TS2344 gap, the historically recorded
outer-entry memory boundary (bounded nine-case AOT Zod family verified; not all Zod passes),
TS2526/TS2370/parser boundaries and the `file-order` probe. The rejected NodeNext, condB,
newqa and q3 candidates remain excluded; `q4` was not migrated. The historical `v0.6.0` rc6
snapshot retains its own figures (4,725 tests, TypeNeg 59/60, Blind105 76/13/16 raw 83/89,
Official949 754/65/130 raw 819/819, R6 Vue 23 / Hono 31, stripped Vue 23 extras, ky 6 / RHF 27,
bounded AOT Zod 9/9 under 1536 MiB / 40 s) and remains unchanged. The published `v0.5.0`
release baseline at `72f6fe7` is different: 4,487 tests, Blind105 66/23/16, Official949
754/65/130, R6 Vue 42 / Hono 45 and 922/922 artifacts. No `v0.6.0` or `v0.7.0` performance
result is claimed. The published `v0.5.0` release had no passing quiet-host performance gate:
its nightly pre-bump CLI benchmark did not pass the noise gate. The historical `v0.4.0`
candidate remains slower than `74cf97b` on `medium` (+2.05%), `declarations` (+3.45%) and
`huge-file` (+6.95%) by bidirectional geometric mean, so the performance hold stays open and
`v0.7.0` is a preview milestone rather than a parity claim. See
[`docs/history/index.md`](docs/history/index.md), the
[v0.7.0 release notes](docs/releases/v0.7.0.md),
[Experiment 0329](docs/history/experiments/0329-day0101-j03-anchor-a6-mem-robust-gate.md) for the
latest recorded pre-bump gate, [Experiment 0248](docs/history/experiments/0248-day0101-anchor-rc6-v060-final-gate.md)
for the historical rc6 v0.6.0 snapshot, [Experiment 0247](docs/history/experiments/0247-night0101-scopefix-cross-module-augmentation-resolver.md)
for scopeFix, [Experiment 0243](docs/history/experiments/0243-day0101-anchor-a4-combined-gate.md)
for the preceding a4 combined snapshot, [Experiment 0231](docs/history/experiments/0231-day0101-anchor-a3-combined-gate.md)
for the preceding a3 gate, [Experiment 0222](docs/history/experiments/0222-day1231-anchor-a2-combined-gate.md)
for a2, [Experiment 0212](docs/history/experiments/0212-day1231-anchor-v06-night-baseline-gate.md)
for the night anchor, and
[Experiment 0208](docs/history/experiments/0208-day1231-anchor-edgefixd-final-round-gate.md)
for the post-release day11 snapshot. The historical `v0.5.0` baseline is recorded in the
[v0.5.0 release notes](docs/releases/v0.5.0.md).
