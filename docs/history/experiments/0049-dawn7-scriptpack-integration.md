# Experiment 0049: Plan B dawn7 scriptPack integration (flowLeak accepted, global2 HOLD)

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on `integration/plan-b-safe-20261229`.
- Starting HEAD: `0fa8c77451fbed58dad22188220ff3378da4a3e7` (includes `c6db089` well-known Symbol fix, preserved unchanged).
- Final product HEAD: `0e099acc2886e3807157759a16ec0599c5f1a7ea` (revert of held `global2`; tree identical to accepted `flowLeak` commit `db1de4c71f5c0eb74cfc3f08f06d47c8bf22f0fe`; docs commit follows this record).
- Adjacent baseline: `dawn6/final2` AOT `artifacts/plan-b/dawn6/final2/publish/win-x64-aot-final2/tscs.exe`, SHA-256 `D8E00E3514FE7E4B1096A99B58EF516BA9D52483E3CC7EFC70B9F3DA2BE7EAD3`.
- Pins: pinned Go checkout `../typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean; oracle `../tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen runner `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`.
- Status: **Accepted with HOLD** — `flowLeak` accepted and retained; `global2` isolated after the combined full xUnit found four new regressions, preserved as a complete recoverable patch/HOLD record, and reverted. No push, release, network, deployment, version/config change, or performance claim.

## Migration items and commits

The reviewed uncommitted `scriptPack` contents of read-only sibling `../tscs-wt-scriptpack-20261230` were decomposed into its two source changes and committed separately on top of `0fa8c77`. Before the split, all five target files at combined state were byte-identical to the sibling; `Checker.Helpers.cs` stayed identical to `c6db089`.

| Commit | Item | Scope | Verification |
| --- | --- | --- | --- |
| `db1de4c` | flowLeak (accepted) | `ResolveValueSymbolType` captures and restores `t_activeFlowChecker` / `t_lastConstructedFlowResult` / `t_pendingForIncrementorFlowResult` in `finally`; `CheckerThreadStaticLifetimeTests` adds 2 Facts and helpers (+16 / +84 lines) | `item-flowleak/`: Release 0 warnings/errors; threadstatic 15/15, flow-import-bind-queries 31/31, mixed cache 90/90 |
| `88b7498` | global2 (HOLD) | `Checker.cs` +733/−21 program-global script/CommonJS/lazy-annotation/UMD work, `ModuleBinder.cs` +8 deferred annotation entry, `OptionalPropertyReadAndPresenceRegressionTests` 7/7 strengthened to Go TS2741, new `CrossFileGlobalScriptRegressionTests` 17 Facts, 1 combined flow/global Fact (+363); 5 files +1192/−28 | `item-global2/` targeted: cross-file 17/17, threadstatic 16/16, optional-property 28/28, global-scope 89/89, flow/import/bind 31/31, mixed cache 91/91 ×3; **failed combined full xUnit** below |
| `0e099ac` | revert global2 | Local revert of `88b7498`, leaving `flowLeak` (product tree equal to `db1de4c`) | Full final round on `0e099ac` below |

The reviewed cross-file expectation correction was rechecked against pinned Go: the strengthened `IntersectionSpreadResolvesCrossFileGlobalTsInterface` expects the Go TS2741 full display, and the `file-order` matrix case changes from legacy TS2304 to Go's `b.ts(6,7) TS2741`. On the held `global2` equivalent candidate, `matrix` is 9/9 Go-exact (8/9 `dawn6`-identical; only `file-order` intentionally improved), mixed cache is 91/91 ×3, `probe-umd-global-annotation` and module isolation/shadow match Go and `dawn6`, and CommonJS/lazy probes show the four expected Go improvements while preserving CommonJS `Hidden` TS2304 exclusion (see HOLD record).

## Combined full-xUnit regressions and HOLD

The first combined round ran on `88b7498` and is retained under `artifacts/plan-b/dawn7/{build,test-results,logs}/`. Release build was 0 warnings/errors and targeted passed, but the single full serial xUnit returned exit 1: **4,046 total, 4,042 passed, 4 failed**, TRX SHA-256 `85A4D79DB8C028E5C8CC99D6BBDDE9E3B31AF0B073E44981AF473A56B9E64FEC`. All four failures are deterministic in isolation and are new versus `dawn6/final2` (4,026/4,026) and pinned Go:

| Test | Expected (Go and `dawn6/final2`) | Actual on `global2` |
| --- | --- | --- |
| `InterfacePrimitiveHeritageRegressionTests.TypeAliasResolvingToAnyIsValidInterfaceHeritage` | empty for `type X = any; interface Bad extends X {}` (Go exit 0) | TS2312(2,23) |
| `InterfacePrimitiveHeritageRegressionTests.EntityNameReferencesResolvingToAnyRemainValidHeritage` | empty for `type Choose<T> = T extends true ? any : string; interface Bad extends Choose<true> {}` (Go exit 0) | TS2312(2,23) |
| `AuditWave4RegressionTests.GlobalThisAndUnassignedDiscriminantsRespectLexicalScope` | TS2339(2,16) and TS2339(2,38) for `let setting` via `globalThis` (Go and `dawn6/final2` both match) | no diagnostics |
| `ExcessiveDepthDiagnosticsRegressionTests.PreservesExcessiveDepthInsideGenericConditionalBranchDiagnosticPass` | TS2589(2,35) at `Loop<string>` inside `Choose` (Go and `dawn6/final2` both match) | TS2589(3,22) at `Choose<true>` |

Go-vs-baseline probe inputs/outputs are under `artifacts/plan-b/dawn7/diagnostics/go-probes/`; isolated failures are under `artifacts/plan-b/dawn7/diagnostics/four-failures-isolated/`. Initial root-cause review points to (1) bundled-library collision detection in `IsEntityNameAnyHeritageReference` now seeing program-global type aliases added to `_libraries`; (2) `ProgramGlobalScope`/`_programValues` exposing script lexical bindings (`let`/`const`/`class`/`enum`) through `globalThis` without the existing `IsGlobalObjectValueSymbol` filter; and (3) deferred program-global variable annotations resolving during `BindModules` and reporting TS2589 at the use site before source-order alias checking.

The complete `88b7498` commit patch and post-change file snapshot are preserved at `artifacts/plan-b/dawn7/hold/global2/` with `HOLD.md`; `git apply --check` succeeds against the reverted tip. No `global2` code remains in the product tree; its 17 new tests and the strengthened existing assertion are part of the recoverable patch, not silently weakened.

## Final accepted round on `flowLeak` (`dawn7/final`)

After the local revert, the accepted candidate `0e099ac` (tree equal to `db1de4c`) ran the parameterized round orchestrator once with `-m:1 -nr:false`, `UseSharedCompilation=false`, build servers disabled, and adjacent baseline pinned to `dawn6/final2`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 86,322.1 ms | `final/build/solution/` |
| Targeted serial cohorts | 8/8 exit 0: diagnostic-order-stack 4/4, optional-property 28/28, loader/snapshot 111/111, spread/heritage 103/103, semantic-context 18/18, cache 90/90, threadstatic 15/15, cross-file-global filter 72/72 | `final/test-results/` |
| Single full serial xUnit | **4,028 / 4,028 passed, 0 failed, 0 skipped**, 286,903.0 ms; TRX SHA-256 `300862A5B29CE5AD0B64CE0331DD8646E2E01111AF1E90EFECCED4E208C72CD9` | `final/test-results/full-serial/` |
| Native AOT | exit 0, 43,385.7 ms; **17,608,192 B**; SHA-256 `2907276841CE378EB4741AA25DF37ADE498A3BF252A0DAAAD7D46FE2D0FC6161`; Version 0.4.0 | `final/build/aot/`, `final/publish/win-x64-aot-final/` |
| Matrix / emit / alias | matrix **9/9** `dawn6`-identical (Go 8/9, unchanged legacy `file-order` TS2304); emit-check **3/3** `dawn6`-identical; alias **6/6** output-equivalent, inputs unchanged | `final/probes/{matrix,emit-check,alias-repro}/` |
| Frozen 105 | **60 pass / 29 fail / 16 skip**; **105/105 identical to `dawn6/final2`** (0 changed/status/candidate/oracle); results SHA-256 `F4A7BBAC26052CB5C98E430870E6979DE8101F57F2A470D736988E3704E2BCEA` | `final/blind-13x6/`, `final/comparisons/blind-vs-dawn6.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites exit 0; all 10 suites identical to `dawn6/final2` (0 candidate/oracle changes, inputs unchanged, `infraOk=true`) | `final/official949/`, `final/comparisons/official949-*-vs-dawn6.json` |
| r6 default check | all four completed without timeout: Vue **109** (33.78 s), Hono **70** (6.97 s), routing-controllers **0** (0.79 s), ts-essentials **0** (0.14 s); anchors clean, binary unchanged, env access denied 0 | `final/r6-check-default/` |
| r6 default emit | all four completed without timeout: Vue **109** (32.84 s, 248 files), Hono **70** (8.18 s, 314 files), routing-controllers **0** (214 files), ts-essentials **0** (146 files) | `final/r6-emit-default/` |
| r6 full-stdout check+emit | **noNewRegressions=true**: 0 added / 0 changed / 0 removed for check and emit, all emit artifacts byte-identical to `dawn6/final2`, anchors clean, inputs identical; strict v2 diagnostic comparison exit 0 | `final/comparisons/r6-check-emit-vs-dawn6-v3-full.{json,txt}` |

Vue default check and emit completed in 33.78 s / 32.84 s, so the conditional 240 s extension was unnecessary. The r6 full-stdout v3 comparison (complete stdout diagnostic blocks plus disk artifact hashes, not the capped extra list) is authoritative.

## Previous-round performance supplement evidence (sample-only)

These are retained supplementary records from the parent tree, recorded without new sampling in this round and with no performance claim for dawn7:

- `../tscs/artifacts/plan-b/bench2/report.md`: 3800X Vue r6 check AOT paired diagnostic retest of dawn2 `afcd73d` vs dawn3 `f82cd8a` (1 warmup + 8 balanced AB/BA pairs, 18 runs). A median 74,304.947 ms, B median 25,101.938 ms, median paired ratio B/A 0.337734 (8/8 B<A); 18/18 exit 2 / 123 diagnostics / identical stdout fingerprints. Fixed-fixture diagnostic sample only; not a global performance claim, formal gate, or merge acceptance criterion.
- `../tscs/artifacts/plan-b/cli3/report.md`: 3800X formal CLI bidirectional non-regression A/B dawn2 vs dawn3 Native AOT (9+31 samples per direction). Verdict **INCONCLUSIVE** retained: 123/124 checks passed, only `gate-ci-huge-file` failed with `ciHigh=1.02520268556948 > 1.02` (point estimate 1.003179); not retried, not relaxed, original failure preserved.
- `../tscs/artifacts/plan-b/cliPrecise/report.md`: independent new sampling (9+155 per direction, not pooled with `cli3` and not a retry). **PASS**, 124/124 checks; `huge-file` folded point 1.000113, 95% CI [0.992815, 1.009606] with upper bound ≤1.02; CI width 0.016791 (44.91% of `cli3`). Covers only dawn2 vs dawn3 AOT `version/medium/declarations/huge-file` on 3800X; sample-limited, not a dawn7 performance claim.

## Boundaries and unresolved items

- `global2` remains HOLD pending fixes for the four full-suite regressions above and a fresh complete gate; no held code is in the product tree.
- Legacy frozen-105 (29 fail / 16 skip), official-949 (70 fail / 130 skip), and r6 Vue 109 / Hono 70 candidate diagnostics versus the diagnostic-free Go oracle are unchanged from `dawn6/final2`; legacy `file-order` TS2304 and three declaration/spread emit gaps are also unchanged.
- No tests or expected results were weakened; `Checker.Helpers.cs` retains `c6db089` well-known Symbol handling; no push, release, network use, deployment, version change, or performance claim.

## Evidence map

- Independent round root and reusable scripts/USAGE/inputs: `artifacts/plan-b/dawn7/`, `artifacts/plan-b/dawn7/scripts/`, `artifacts/plan-b/dawn7/inputs/`.
- Accepted final round: `artifacts/plan-b/dawn7/final/{README.md,SHA256SUMS.txt,build,test-results,publish,probes,blind-13x6,official949,r6-check-default,r6-emit-default,comparisons,logs}/`.
- First failed combined round (retained): `artifacts/plan-b/dawn7/{build,test-results,logs}/`.
- `global2` HOLD patch, snapshot, HOLD record and review probes: `artifacts/plan-b/dawn7/hold/global2/`.
- Per-item targeted evidence: `artifacts/plan-b/dawn7/item-flowleak/`, `artifacts/plan-b/dawn7/item-global2/`.
- Go-vs-baseline regression probes: `artifacts/plan-b/dawn7/diagnostics/go-probes/`, `artifacts/plan-b/dawn7/diagnostics/four-failures-isolated/`.
