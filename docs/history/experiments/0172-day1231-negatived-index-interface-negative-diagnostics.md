# Experiment 0172: day1231 negativeD template-index, type-literal index constraint and merged-interface diagnostics

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / `d31-negativeD` independent slice.
- Migration note: migrated from the read-only sibling stage originally recorded as Experiment
  0155; renumbered here as 0172 to avoid colliding with existing anchor history. The original
  sibling evidence paths remain provenance and are not rewritten.
- Status: **Accepted base working-tree slice** — clean base `315cf4e` plus scoped Core and
  regression-test changes. TypeNeg exact-to-Go improves **45/60 → 49/60** with four
  fail-to-pass cases and zero regressions among previously exact cases. No push, release, tag,
  version, deployment, network, subagent, goal, cross-thread message, cleanup, or full xUnit
  run at this sibling stage. No performance claim.
- Provenance: pinned read-only `typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Shared r6 inputs and
  adjacent baseline evidence were read only; all new inputs, outputs, baselines, probes and
  audits live under ignored `artifacts/night/negativeD/`.

## Accepted changes

- **Template-literal index applicability** (`TsType.cs`): replaced the display-name
  `string`/`number` property filter with `IsApplicableIndexProperty`, which obtains the
  property literal key from `TypeOperations.GetPropertyKeyType` and applies
  `IsApplicableIndexType`. Both the intersection aggregate path and ordinary object member
  path now mirror pinned Go `membersRelatedToIndexInfo`. String-literal property names use
  `FormatPropertyDisplayName` in the index-signature error chain, matching Go's quoted
  symbol rendering. Fixes **006-index-template-conflict**.
- **Type-literal self index constraint** (`TypeResolver.cs`): added
  `CheckObjectTypeIndexConstraints`, following pinned Go `checkTypeLiteral`,
  `checkIndexConstraints`, and `checkIndexConstraintForProperty`. Each type-literal
  property is checked against every applicable index signature on the same literal and
  reports **TS2411** at the property name. Fixes **055-intersection-index-interface-source**.
- **Merged interface declaration diagnostics** (`Checker.ClassDiagnostics.cs`,
  `Checker.Classes.cs`): added **TS2717** for a subsequent merged property whose resolved
  type is not identical to the first property declaration, and moved interface heritage
  checking to the canonical declaration across merged extends so **TS2430** is reported at
  the first declaration's name. Both follow pinned Go
  `checkVariableLikeDeclaration`/`errorNextVariableOrPropertyDeclarationMustHaveSameType`
  and the one-time `interfaceChecked` heritage path. Fixes
  **041-merged-conflicting-property-cycle** and **042-merged-heritage-property-conflict**.

## Rejected iteration and preserved residuals

- The first merged-property implementation resolved every earlier property with raw
  `Resolver.ResolveType`, which emitted a spurious **TS2526** for `this` in untouched case
  **033** and changed **034**. Its **48/60** result with one removed diagnostic is preserved
  unchanged under `artifacts/night/negativeD/candidate/`. The accepted revision resolves
  only names present on the current declaration through
  `TryGetProvisionalInterfaceProperty`, restoring the prior diagnostics in both cases.
- A non-cyclic probe for the shape in **056-cycle-target-index-any** matches Go, while the
  original cyclic `typeof useDict` target still misses required `kind`; the probe remains
  under `artifacts/night/negativeD/probes/056-variants/`. This slice does not modify cycle
  member resolution or object display formatting.
- Remaining TypeNeg mismatches are **11/60**, dominated by intentionally untouched `this`
  and cycle cases. No enum, `this`, or flow-narrowing candidate was integrated.

## Evidence

- Frozen inputs: 60 cases plus manifest
  `inputs/manifest.json` SHA-256
  `AFCB0162164BBC01E4F57E43976A9337D63FC8824A0E6C7C2D43805C0B032307`.
- Baseline build: clean `315cf4e`, single-node Release CLI build 0 warnings / 0 errors;
  `baseline/results/summary.json` SHA-256
  `F0DEC12DF879B40112181E1F32C574C96702940B3DF45E6D2DB23A4CE09576F0`,
  candidate Go-exact **45/60**.
- Final candidate: `final/results/summary.json` SHA-256
  `0DEF4A84858C8256C4F275F30A49393C8773ECC5B35CD0C39298B6CC9C5C1D3D`,
  candidate Go-exact **49/60** (`candidateReferenceExact=56`,
  `addedVsReference=4`, `removedVsReference=1`). Final Core DLL SHA-256
  `3968076357973E9BCEAFBEE1553E41EB9F03DD6A535B91F0BFF63D4835E5BA46`.
- Per-case comparison `comparisons/baseline-vs-final.json` SHA-256
  `306067596D4B8498628CF034F4BF1EF7071D4BDD2928F5F863437F5B6466AE85`:
  exactly four changed cases (**006, 041, 042, 055**), all becoming exact to Go; delta +4.
- Targeted xUnit: new `NegativeD1231RegressionTests` **4/4** PASS (log SHA-256
  `8070F0E81C9C28C873120A7E8AAC93CC0BF7A181C9617A74DE8532DD885F223C`); adjacent
  index-signature/interface-merge/heritage cohort **55/55** PASS (log SHA-256
  `2394224955739E9CB0E6473E0A7B7EF3F696554988E95E6E96CCE412776F7F6A`).
- AOT: `aot/publish/win-x64-aot-aot/tscs.exe`, 19,874,816 bytes, SHA-256
  `04A75B23A2090F690A8D34C3F79B5423A50FDBC0FD2CD74CE6EA05AAC974E987`.
- R6 check/emit against read-only day2 `d0` baseline: check stdout comparison
  `hono 45→45`, `routing-controllers 0→0`, `ts-essentials 0→0`, `vue 42→42`, added 0,
  changed 0, removed 0; emit comparison identical with 314/214/146/248 files.
  Authoritative summary `audits/r6-check-emit-full-comparison.json` SHA-256
  `BF209E0CA69F34664B2FC47CAC513F238E373ADA32C9719F75C9AC8FAD2CB262`
  (`noNewRegressions=true`).
- R6 direct-Go artifact audit `audits/r6-artifacts-direct-go.json` SHA-256
  `549CAE4B43221A85C67948E5F569F40A4294DAEC31F1D1145A62C42C06EA3B43`:
  **922/922** artifacts match Go (461 JS + 461 source maps), missing 0, extra 0,
  changed from baseline 0, regressions 0.
- Relative manifest hashes: `r6-check-default/anchor-summary.json`
  `6A13E390668774CCC30C1B2E5771627C4D3ADA0EED52A101B4E1B0671EFDD730`;
  `r6-emit-default/anchor-summary.json`
  `DFE915B0DF4E855B50792C2F9BEF599865FED8C5210B095B3F54478F73A46E17`.
