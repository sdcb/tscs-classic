# Experiment 0048: Plan B dawn6 field2, keys3, and union2 integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: tscs-wt-plan-b-safe-20261229 on integration/plan-b-safe-20261229.
- Starting commit: 7052573 (Experiment 0047 documentation).
- Final product HEAD: c6db0892e8f63553890d7b923959175b06bb2e6b (docs commit follows this record).
- Adjacent reference: dawn5/final AOT artifacts/plan-b/dawn5/final/publish/win-x64-aot-final/tscs.exe, SHA-256 109A223E88BFEC46C31A8BE1CDAAE1DD76E07E42A64E6EFCBEAC88A12A79CB02.
- Status: **ACCEPTED**. Three reviewed uncommitted sibling changes were migrated and committed separately, with two integration-repair commits required by full-gate findings. Final full round evidence is under artifacts/plan-b/dawn6/final2/. No push, release, network, deployment, version change, or performance claim.

## Accepted commits and exact migration

| Commit | Scope |
| --- | --- |
| 85ff6ea | field2 from read-only tscs-wt-field1-20261230: optional class property initializer target in TsType.cs/Checker.Classes.cs plus 5-Fact OptionalClassPropertyInitializerRegressionTests; 3 files, +272/-2 |
| c3c73aa | keys3 from read-only tscs-wt-keys-dawn-20261230: 14 source files plus 28-Fact UniqueSymbolPropertyIdentityRegressionTests; 15 files, +3244/-560 |
| a6df72e | union2 from read-only tscs-wt-union-dawn-20261230: Checker.cs/DeferredTypes.cs/TsType.cs write distribution, mapped templates, compound assignment precedence, key-aware write metadata, plus 6-Fact UnionKeyWriteRegressionTests and 4-Fact Union2WriteRegressionTests; 6 files, +1806/-99 |
| 92c38d9 | keys3 full-suite repair: provisional dynamic property lookup, computed binding-pattern key identity, deferred indexed-access type resolution, and unquoted TS2783 overwrite name; 3 files, +54/-13 |
| c6db089 | well-known Symbol.* non-literal object-literal key identity; fixed the heldout-v9 arrayfromasync-03334874 new diagnostic; 1 file, +31 |

All three sibling trees were read-only. 86c0f14 was the three-way base for keys3/union2 and 6dbf308 was the base for field2. git merge-file combined the shared files without textual conflicts; the merged-vs-sibling diffs matched the mainline deltas line-for-line. New tests were copied byte-identically: field2 D7F63972...32C2, keys3 0CF818F7...5A15, union2 6D656F0C...7DA1 and 3D113519...59D9.

Integration adaptations preserved existing mainline semantics:

- keys3 keyed constituent lookup uses BindContextualPropertyThis for both Type and WriteType; the keyed direct element-read branch also binds contextual this (preserves dawn4/dawn5 this/WriteType).
- keys3 tuple flow narrowing computes the owning tuple's .length path by replacing the last element-access segment instead of appending to it, restoring optional-tuple narrowing (args.length === 0).
- union2 element-access writes use TsPropertyKey identity, an added key-aware TryGetPropertyMetadataForWrite overload, and the generalized union/intersection keyed resolver. Exact optional unique-symbol writes use property.WriteType ?? property.Type, GetOptionalPropertyWriteType, and BindContextualPropertyThis; same-display string and unique-symbol keys no longer collide in exact/union writes.
- TryResolveIndexedAccessWriteConstraintForRelation resolves ObjectType/MappedType properties by TsPropertyKey instead of display name.
- Well-known Symbol.* object-literal keys retain TsPropertyKey.Symbol(name); dynamic non-unique computed symbol keys keep the previous duplicate-key behavior.

## Retained failed attempts and repairs

The first full serial xUnit run on a6df72e is preserved under artifacts/plan-b/dawn6/test-results/full-serial/ (TRX SHA-256 60F987F642D92022B0F8729D5AD83B5148CBC30FB1EE0BEAD4630CADABFA5A1A): **4,026 total, 4,023 passed, 3 failed**:

1. ImplicitAnyParameterBindingRegressionTests.ComputedBindingKeysAndArrayRestElementsMatchTs7031Rules - unique-symbol computed binding key was not assigned TsPropertyKey in SynthesizeBindingPatternParameterType; fixed in 92c38d9.
2. SemanticWave3ConformanceTests.ReportsRecursiveMappedTypeCircularityDiagnostics - ResolveIndexedAccessType eagerly materialized deferred keyof T through TryFromType, changing mapped-cycle diagnostics; fixed in 92c38d9 by recording only resolved unique-symbol literal identities.
3. JsxChildrenSpreadContextWaveTests.NonAnySpreadStillReportsExplicitExcessProperty - TS2783 displayed the quoted literal declaration name twice; fixed in 92c38d9 by using spreadProperty.Name.

The first completed final round on 92c38d9 is preserved under artifacts/plan-b/dawn6/final/. Its official949 comparison showed one candidateChanged entry on heldout-v9 heldout8/esm-modules/arrayfromasync-03334874: an extra TS2345 for { [Symbol.iterator](): never; } (dawn5 had only the pre-existing TS2488; Go has 0 diagnostics). The cause was object-literal [Symbol.iterator] being keyed as a dynamic symbol index instead of a named well-known symbol key. Commit c6db089 fixes this while preserving the shadowed Symbol() duplicate-key test; the reduced probe now matches dawn5's single TS2488. The final round was then rerun from clean HEAD c6db089 into artifacts/plan-b/dawn6/final2/.

## Final full round on c6db089 (dawn6/final2)

All gates ran serially with -m:1 -nr:false, UseSharedCompilation=false, build servers disabled, pinned oracle SHA-256 28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5, Go checkout 89d5d5b2849a0db0957065889ca58536fa6d2e4a clean, and frozen runner A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 51,768 ms | final2/build/solution/ |
| Targeted xUnit cohorts | **352/352**: optional-property 28, cache 88, diagnostic-order stack 4, project loader/snapshot 111, semantic context 18, spread/heritage 103 | final2/test-results/ |
| Single full serial xUnit | **4,026 / 4,026 passed, 0 failed, 0 skipped**, 188,558.8 ms; TRX SHA-256 D057B3577A033DB8AEE73101C3B578D4B4546CDB429888B16B8A90F942BCF3D9 | final2/test-results/full-serial/ |
| Native AOT | exit 0, 27,147.2 ms; **17,598,464 B**; SHA-256 D8E00E3514FE7E4B1096A99B58EF516BA9D52483E3CC7EFC70B9F3DA2BE7EAD3; Version 0.4.0 | final2/build/aot/, final2/publish/win-x64-aot-final2/ |
| Diagnostic/emit matrix | matrix **9/9** dawn5-identical (Go 8/9, unchanged legacy file-order TS2304); emit-check **3/3** dawn5-identical | final2/probes/{matrix,emit-check}/ |
| Alias counterexamples | **6/6** output-equivalent, inputs unchanged (allEquivalent=true) | final2/probes/alias-repro/ |
| this2 matrix (25 cases) | 0 regressions vs dawn5/pre-fix when baseline matched Go; Go-exact **13/25**, code/position **16/25**; one changed probe 11-class-computed-static-field-no-initializer now emits Go's TS2339(15,18) while still missing Go TS1166/TS2465 (partial closure, not a Go regression) | final2/probes/this2-matrix/ |
| union2 original 9+4 | strict **6** / exact **23** diagnostics, both Go multiset-match; stdout SHA-256 strict 5EA6EC18D46F3AF000FEF004C7D27E525BF82FC2A80184478844D0D6D7139A12 and exact BD7246D42991314F3CCDEAC130BB487E61DB29DE6729B1DA267C3331E6B79116 identical to union2 final | final2/probes/union2-9plus4/summary.json |
| Symbol write probes | 3 cases (same-display + reversed order, cross-file, mapped partial) x strict/exact = **6/6 Go-exact** exits and diagnostic multisets | final2/probes/symbol-writes/summary.json |
| field2 11 Vue targets | **11/11** expected optional-class-property-initializer Vue diagnostics removed; 3 additional Vue removals from keys3 (runtimeHelpers TS2353 + 2 BaseTransition TS7006); check/emit removal sets identical | final2/comparisons/field2-11-targets.json |
| Frozen 105 | **60 pass / 29 fail / 16 skip**; **105/105 identical to dawn5/final** (0 status/candidate/oracle changes); results SHA-256 9B8527D40F14AF2F67550A940D7750346A810F3A8641E7C6DB5D61DB562CC087 | final2/blind-13x6/, final2/comparisons/blind-vs-dawn5.json |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites exit 0; infraOk=true, inputs unchanged; **all 10 suites identical to dawn5/final** (0 changed/added/removed/oracle changes) | final2/official949/, final2/comparisons/official949-*-vs-dawn5.json |
| r6 default check | all four completed without timeout: Vue **109** (26.54 s), Hono **70** (6.32 s), routing-controllers **0** (0.55 s), ts-essentials **0** (0.14 s); anchors clean, binary unchanged, env denied 0 | final2/r6-check-default/ |
| r6 default emit | all four completed without timeout: Vue **109** (48.17 s, 248 files), Hono **70** (12.82 s, 314 files), routing-controllers **0** (214 files), ts-essentials **0** (146 files); anchors clean | final2/r6-emit-default/ |
| r6 full-stdout check+emit | **noNewRegressions=true**, 0 added/changed diagnostics for check and emit; Hono removed 6 (76->70), Vue removed 14 (123->109), routing/ts-essentials unchanged; allArtifactsIdentical=true, inputs identical | final2/comparisons/r6-check-emit-vs-dawn5-v3-full.json |

The strict r6 v2 report is retained as a diagnostic and exits 1 only because the intentional diagnostic removals change the capped comparison; the full-stdout v3 report is authoritative and passes with no added or changed diagnostics and identical emit artifacts.

## Boundaries and unresolved items

- Frozen 105 remains 29 fail / 16 skip; official 949 remains 70 fail / 130 skip. No expectations or baselines were weakened.
- r6 residual candidate diagnostics versus the diagnostic-free Go oracle remain Vue 109 and Hono 70; both improved from dawn5's Vue 123/Hono 76 with zero added or changed diagnostics.
- Legacy file-order TS2304 in the 9-case matrix and declaration-emit differences in the 3-case emit check are unchanged from dawn5.
- union2's known union-receiver generic intersection-key boundary (Go TS2536 vs candidate TS2322) and keys3's pre-existing display/internal symbol-name gaps remain documented boundaries; the reviewed 9+4 and symbol-write probes are Go-exact as recorded above.
- The retained this2 Go mismatches (13/25 Go-exact, 16/25 code/position) are unchanged except the partial 11-class-computed-static-field-no-initializer improvement noted above; 0 baseline-matched-Go regressions.
- Formal performance testing is independent; elapsed times are diagnostic metadata only and support no performance claim.

## Evidence map

- Final round root, metadata, SHA256SUMS, scripts, pins: artifacts/plan-b/dawn6/final2/, artifacts/plan-b/dawn6/scripts/.
- Build, targeted, full xUnit, AOT: artifacts/plan-b/dawn6/final2/{build,test-results,publish}/.
- Probes and counterexamples: artifacts/plan-b/dawn6/final2/probes/{matrix,emit-check,alias-repro,this2-matrix,union2-9plus4,symbol-writes}/.
- Blind 105, Official 949, r6 raw evidence and comparisons: artifacts/plan-b/dawn6/final2/{blind-13x6,official949,r6-check-default,r6-emit-default,comparisons}/.
- Per-item migration/targeted evidence: artifacts/plan-b/dawn6/item-{field2,keys3,union2}/.
- Repair checks and retained failed/superseded rounds: artifacts/plan-b/dawn6/{repair,repair2,test-results,work}/, artifacts/plan-b/dawn6/final/ (first completed round before the well-known symbol fix), artifacts/plan-b/dawn6/final2/ (accepted final).

