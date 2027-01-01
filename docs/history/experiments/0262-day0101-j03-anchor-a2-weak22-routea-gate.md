# Experiment 0262: day0101 j03-anchor a2 weak22 + Route A integrated gate

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-anchor` a2 integration.
- Status: **Accepted local integration and full serial gate.** Gate implementation HEAD
  `8d68bfba25e4f0c27bc377f8d50e96cff7fa1783` on `holiday/j03-anchor`, based on a1
  documentation commit `5744cb4`. Version remains **0.6.0**; no push, tag, release, version
  change, performance sampling, or performance claim was made.
- Provenance: fixed Go HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`, fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen
  `rc6-g2` reference SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` were unchanged.

## Migrated approved changes and histories

- `j03-real` final weak22 series: cumulative weak/weak2/weak22 product changes in
  `src/TypeScriptCS.Core/Semantic/Checker.cs` and `TsType.cs`, plus
  `tests/TypeScriptCS.Tests/WeakPrimitiveIntersectionRegressionTests.cs`. The three branch
  histories were retained and renumbered from original 0249–0251 to **0256–0258**.
  - Erratum recorded in Experiment 0258: the sibling weak22 draft's "13 positives at lines
    26–38" was a counting typo; the matrix contains **12 positives at lines 26–37** and
    **8 negatives at lines 39–46**. The permanent test and Go/candidate rows are unchanged.
- `j03-perf` final Route A series: cumulative count/count2/Route A product changes in
  `SymbolLinks.cs`, `Symbols.cs`, and `TypeResolver.cs`, plus adaptation of
  `CheckerThreadStaticLifetimeTests.cs` and `ZodInstantiationKeyWriterTests.cs`. The three
  branch histories were retained and renumbered from original 0249–0251 to **0259–0261**;
  count/count2 remain count-only evidence and no temporary probe source was retained.
  - Public API note: `InstantiationKey` is a new public type and
    `TypeAliasLinks.Instantiations` changes from `Dictionary<string, TsType>?` to
    `Dictionary<InstantiationKey, TsType>?`. External consumers using string keys must
    migrate; all in-repository consumers were updated and compiled.
  - Test hash-coverage limitation: collision tests inject one synthetic shared hash through
    the internal `Create(..., hashOverride)` seam and assert equal-key hashes. They prove
    exact-part equality and dictionary non-aliasing for that case, but do not exhaustively
    validate production hash distribution, arbitrary collision sets, or any allocation or
    performance claim.
- History conflicts were renumbered with original branch numbers and rejected alternatives
  preserved; the history index records 0256–0262. Public records contain no host-local
  account or absolute path.

## Minimal verification

- Offline single-node Release restore/build using the local package cache only,
  `-m:1 -nr:false -p:UseSharedCompilation=false`: **0 warnings, 0 errors**.
- Weak22 directed relation cohort **23/23** passed and String/Set cohort **7/7** passed;
  routeA targeted ten-class cohort **79/79** passed, 0 failed or skipped, with TRX retained
  under ignored `artifacts/jan/a2/minimal/` (routeA TRX SHA-256
  `64466DFE4B5CCF3AA23F15C75505418B88BAFDEAB885F657C3D145CA7FD21B82`).
- Nine new permanent Facts (seven weak22 regressions plus two exact-key tests) raise the
  serial xUnit total from a1's 4,742 to **4,751**.

## Full serial gate (`j03-a2-g1`)

- Existing `artifacts/jan/gate` derived adjacent baseline
  `baseline-0.6.0-rc6-g2-j03a2` (pins SHA-256
  `8DD092B4425ACFB753D5BCBB51B9D3D22093F082B94527A1B7C6EF6AA931888F`) for clean HEAD
  `8d68bfb`; new evidence stayed under `artifacts/jan/gate/runs/j03-a2-g1/`, with no
  overwrite of a1 or frozen evidence. Preflight passed **26/26**.
- One Native AOT candidate was built and run: **20,085,248 bytes**, SHA-256
  `426043E75E995EDC00A3D5958853B89435C05B00984DA77843DBD6FDE19EEF54`, reporting
  `Version 0.6.0`.
- Serial full xUnit: **4,751/4,751 passed**, 0 failed, 0 skipped. TRX SHA-256
  `B02E0D216E249C4BB95B4F4894D8E6F251424D4D986E931D9B0325B9D2003554`.
- Strict rc6-g2 parity for all unaffected gates: TypeNeg **59/60**, zero changes; blind105
  **76/13/16**, executed non-skip raw stdout **83/89**, all **105** projections identical;
  official949 **754/65/130**, executed non-skip raw stdout **819/819**, all **949**
  identical; R6 Vue **23** / Hono **31** / routing-controllers **0** / ts-essentials **0**,
  check==emit, **922/922** direct-Go artifacts (461 JS + 461 map), zero
  additions/changes/removals. Main adjacent audit passed **33/33** (SHA-256
  `9A07CC4C389CA126404CC9293C13C86A423378E6FF38C929C2534AA1BAD6957A`).
- Extended gates passed with all other values unchanged: Vue six generations diagnostics
  **23**, callbacks **163,14,14,28,28,14**, reused sources 123, shadow 0; Vue API break
  **23,40,23,133,23,27,23**, callbacks 163 each, shadow 0; Hono six generations
  **31,31,31,31,32,31**, cold callbacks **204** each, warm **204,63,32,12,203,203**;
  320-step observer default **6/345/3,477**, local **7/351/3,544**, 0 failed assertions;
  stripped Vue **7 / 30 / 23 residual extras**; Zod **9/9** under **1536 MiB process+Job /
  40 s** (worst 854,765,568 process bytes / 856,125,440 Job bytes; correctness-only, no
  performance sampling); LSP and Watch host smokes pass.
- Real replay used the authorized a2 expectation update in ignored
  `audit-real-replay.ps1`: full candidate stdout is compared line-by-line against frozen
  g2 output, not just summary counts. `type-fest/check` is unchanged (3 diagnostics,
  0 removed lines). Each ky variant moves **6→3** by exactly deleting the diagnostic lines
  at `source/core/Ky.ts(516,4)`, `source/core/Ky.ts(726,31)`, and
  `source/utils/normalize.ts(89,2)` plus the single continuation line for normalize
  (4 removed stdout lines per variant, **0 added**, code counts remove 2×TS2322 + 1×TS2345).
  Each react-hook-form variant moves **27→26** by exactly deleting
  `src/logic/getValidateError.ts(16,7)` (1 removed stdout line per variant, **0 added**,
  one TS2322 removed). All other code counts, stderr, exit codes, and artifacts are
  unchanged; ky stays **62/62**, react-hook-form **120/120**, and R6 922 + new 182 =
  **1,104** byte-identical artifacts. Real replay audit SHA-256
  `8A4F01D35541232392267BDD06AC5D3085AA96AC53023DA1CDD5468D76EDB14A`; extended summary
  SHA-256 `64493844C8D91AABCDF49333E9CE6E7892E006A4C83CA6AF7FBBF11CF09388DB`.

## Independent jan blind100

- The same frozen `jan-qa-blind-20270101-v1` manifest/lock/selector from the read-only
  `j03-qa` worktree was run once with this round's AOT and retained under ignored
  `artifacts/jan/a2/blind-runs/run-01/`; no case was reselected or edited. Public hashes:
  manifest `31B254AF2D3D60E83B94F0EE04F699AE299F6C38C1D8A060E47934830F92A194`,
  selection lock `433AF031D4E36FA45E6281D980BE8A5DA424A6508D2E530CD3FCA6DAEC984C6D`,
  selector `E6FCF23D3211DA136F4C6EB861ECA2CCF925E209BBD4359E1D56C9BF5065EC5B`.
- Recomputed raw qa2 baseline remains **67/29/4** and a1 remains **68/28/4**. The a2 run
  is **68/28/4** and is substantively identical to a1 in **all 100 cases** (0 changed).
  Relative to qa2, the sole change remains the a1 scanner crash repair
  `janqa/parser-grammar/scanneres3numericliteral1-06ddcde1`; there are no new blind100
  differences to attribute to weak22 or Route A.
- Crash/skip/invalid: candidate and oracle crashes **0/0**; skips **4**, all unchanged
  `custom-lib-fixture`; invalid inputs **0**; invalid candidate/oracle outputs **0/0**.
  Executed 96 cases: raw stdout **70/96**, raw stdout+stderr pair **70/96**, parsed
  diagnostics **70/96**, exit codes **86/96**. Audit SHA-256
  `A371C15D1173CF819CA73E1058E1E8CB888358CF6B1C39843BC5CDE69BE7961F`.

## Retained rejections and boundaries

- Rejected: truncating or hash-only instantiation keys, bundling query-key/interface-key/
  relation-family/argument-vector changes, reselecting blind100, removing skips, weakening
  gates, or absorbing unexpected differences. Earlier rejected/deferred count and weak
  experiments remain in the migrated histories.
- Retained: old a1 baseline/round and frozen rc6-g2 evidence, failed/rejected historical
  records, temporary-probe withdrawal notes, and the a1 blind100 evidence for per-case diff.
- Residuals after the approved weak22 deletion: TypeNeg `056` (59/60), official949 65
  failures / 130 skips, blind105 13 failures / 16 skips with 6 raw mismatches, R6 Vue 23 /
  Hono 31, stripped Vue 23 extras, real replay ky **3** and react-hook-form **26**, and
  independent blind100 28 failures / 4 skips. Zod correctness passed; no performance claim.
