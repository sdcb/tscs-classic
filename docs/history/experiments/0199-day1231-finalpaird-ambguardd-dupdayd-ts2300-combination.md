# Experiment 0199: day1231 finalPairD ambGuardD + dupDayD TS2300 exact combination

- Date: 2026-12-31 (Asia/Shanghai), day1231 / finalPairD.
- Migration note: migrated from read-only sibling `d31-finalPairD`; renumbered 0189→0199. Reference-only combination evidence; renumbered 0189→0199. Final anchor integration is verified independently in Experiment 0200.
- Status: **Accepted non-regressive combination; integration recommended with one
  pre-existing Go residual recorded.** All requested directed tests and gates pass, and no
  new regression against the day9 product was found. Changes remain uncommitted. No commit,
  push, release, version/tag change, deployment change, network access, subagent, cross-thread
  message, goal, cleanup/deletion, full xUnit run, or performance claim was made.
- Base: clean day9 `b772a73` (expectComboD + blindPairD + TS2315 test correction).
  Overlay sources: read-only sibling `d31-ambPairD` final ambGuardD and only the new TS2300
  increment from `d31-dupDayD`. Pinned typescript-go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence root: `artifacts/night/finalPairD/`, with fixture inputs, frozen/adjacent
  baselines, generated build/test outputs, comparisons, and audit scripts in separate
  subdirectories.

## Exact source boundary

- ambGuardD was overlaid in full for `ModuleGraph.cs`, `Checker.Classes.cs`,
  `Checker.cs`, `ModuleBinder.cs`, `ModuleSymbols.cs`,
  `SemanticIncrementalLocalReuseTests.cs`, and the new
  `AmbientRelativeImportExportRegressionTests.cs`.
- From `d31-dupDayD`, only the 113-line `ModuleBinder` type-alias augmentation merge
  (`MergeAugmentedTypeAlias` and its conflict-location helpers) and the new five-Fact
  `TypeAliasModuleAugmentationRegressionTests.cs` were taken. Its blindPairD overlay was
  not reapplied.
- Day9 blind/expect changes were preserved: `Checker.Helpers.cs` and `TypeResolver.cs`
  are untouched, while `Checker.cs` and `Checker.Classes.cs` differ from day9 only by
  the three ambGuardD lines. `git diff --check` is clean.

## Directed correctness

- Single-node offline test-project build: **0 warnings, 0 errors** (MSBuild `-m:1 -nr:false`).
- Directed xUnit filter across the ambient, type-alias augmentation, incremental reuse,
  BlindEnd, BlindNext, class-heritage, and Vue TS2578 cohorts: **97/97 passed, 0 failed,
  0 skipped** (`test-results/directed.trx`, SHA-256
  `94B1A11F781EF08FDB5C0AABA09498DD4F7645310AFC8F49F4A336DEE003716E`).
- Native AOT candidate: 19,946,496 B, Version 0.5.0, SHA-256
  `8FCDE0A6D6B3A589ABEC18A0696008073E0CBDF58A498A880F77E8C12AE589BB`.

## Real-Go adjacent matrix and warm/cold behavior

The independent matrix covers script-ambient relative `import()` queries, relative named
re-exports, path-mapped bridges, external-module augmentations, type-alias collisions, and
error recovery. Each scenario has three generations (initial, break, recovery) and runs
through both the `semantic` and `semantic-local` IncrementalObserver drivers. Every
generation compares the AOT CLI, pinned Go, fresh observer cold, and observer warm outputs.

- Aggregate: **9/10 scenarios fully passed**, **18/20 case-driver runs**, **56/60
  generations** (`comparisons/adjacent-matrix-audit.json`, SHA-256
  `5EFB707645AB7BAE987E5C1907802E91FD07D9697DEA38B996414AC935A9BA0D`).
- Positive interaction examples:
  - `ambient-query-target-augmentation`: generation 1 makes both Go and the combined
    candidate report `src/target.ts(1,15) TS2300 Duplicate identifier 'Value'.`; the
    amb-only and day9 pre-pair controls report 0, while dup-only and combined report the
    TS2300. All three generations match Go across CLI/cold/warm in both drivers.
  - `ambient-relative-reexport-target-augmentation`: the unresolved relative aliased
    re-export inside the script ambient module coexists with target-module augmentation;
    all three generations match Go in both drivers, including the TS2300 collision and
    recovery.
- One retained pre-existing residual, `relative-reexport-in-augmentation`: a relative
  named re-export alias placed inside an external module augmentation is followed by a
  second augmentation type alias. Go reports 0 diagnostics initially and after recovery;
  the combined candidate reports `consumer.ts(1,15) TS2305` on both cold and warm paths
  in both drivers. At the collision generation both happen to report 0. Read-only controls
  show the identical TS2305 on day9 jointFixD pre-pair, ambGuardD-only, and dupDayD-only
  candidates (`outputs/adjacent-controls/attribution-v2.json`, SHA-256
  `1E18D50629EFC8D5996EFF4201B2BF7D75579020A93C363B53AD2B4C99C4E4BC`).
  This boundary therefore predates the combination and is not introduced by it.

## Blind105 and TypeNeg per case

- blind105: **74 pass / 15 fail / 16 skip** over 105 cases. Strictly separating the 16
  double-missing skips, raw stdout matches Go on **81/89 executed cases**, with 8 executed
  mismatches and 0 one-sided/missing outputs
  (`comparisons/blind105-strict-per-case.json`, SHA-256
  `A9E96A07382CBBBCA72F305766A3338672C07A2E67537FED09F021E495381E13`).
  Relative to the adjacent pre-pair baseline, 104/105 candidate projections are identical;
  the sole change is `blind13x6/module-resolution/mergesymbolreexportedtypealiasinstantiation-1190f497`
  from fail to pass, with candidate/oracle codes `[2300,2300]` and stdout exact to Go.
  Oracle projections are identical on 105/105 cases.
- TypeNeg: **49/60** Go-exact by the established per-case exit/location/code key
  comparison, **60/60** identical to the day9 adjacent baseline, with 0 altered cases
  (`comparisons/type-neg-per-case-v2.json`, SHA-256
  `B2F010A831A4A6B199D0F25F9F82946262295C0E35F148ED81651A04A657C856`). The 11
  historical `this`/keyof/heritage residuals are unchanged. Full message text matches Go
  on 36/60 cases; the established gate intentionally compares exit/location/code keys.

## R6 check/emit and direct-Go artifacts

- Both variants completed with Vue **33**, Hono **39**, routing-controllers **0**, and
  ts-essentials **0** diagnostics. Against the adjacent day9 baseline, check and emit each
  have zero added, removed, or changed diagnostics and byte-identical stdout for all four
  projects.
- Strict check/emit v2: all four projects have
  `checkEquivalent=emitEquivalent=checkDisk=emitDisk=emitDiskArtifacts=True`;
  emitted file counts are Vue 248, Hono 314, routing-controllers 214, ts-essentials 146
  (`comparisons/r6-check-emit-v2.json`, SHA-256
  `ABAF19C1F5B09A332152C35C38B29CB4243A31C7FC00C79284B604276E3393B0`).
- Full-stdout v3: `allAnchorsClean=True`, `allProjectsCompleted=True`,
  `allInputsIdentical=True`, `allNoAddedDiagnostics=True`,
  `allArtifactsIdentical=True`, `noNewRegressions=True`
  (`comparisons/r6-check-emit-full.json`, SHA-256
  `6765D531BFCD16DE458F1C5E7843DBD012EDD27C8A748A8148140D9B1909438C`).
- Direct-Go artifact audit: **922/922** byte-identical (461 JavaScript + 461 source maps),
  0 missing, 0 extra, 0 changed, 0 regressions
  (`comparisons/r6-artifacts-direct-go.json`, SHA-256
  `43DC91A613C1767F342D7382AFB7A78E60B0982DEF27BFA5BC8EE05C8F37E1AB`).

## Integration recommendation and boundaries

- Recommend integrating the exact pair. It closes the intended stale alias-reuse TS2300
  differential without regressing day9, its blind fixes, 105/TypeNeg cohorts, or R6
  artifacts.
- Retain `relative-reexport-in-augmentation` as a separately tracked baseline gap: a
  relative re-export alias inside an external module augmentation is not visible to the
  consumer. It should be fixed in a dedicated experiment rather than folded into this
  no-logic-change combination.
- No formal performance measurement was run; timing fields in protocol outputs are
  correctness-run telemetry only. Full xUnit and official949 were not run.
