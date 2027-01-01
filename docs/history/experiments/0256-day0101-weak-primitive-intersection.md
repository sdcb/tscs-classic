# Experiment 0256: primitive weak-target intersections and reverse TS2559 gate

> Integration provenance (2027-01-01): migrated from the `j03-real` uncommitted final weak22 series; originally Experiment 0249 on that branch, renumbered to 0256. Combined integration is Experiment 0262.

Date: 2027-01-01 (Asia/Shanghai)

- Starting state: clean `holiday/j03-real` at `8500b3e`; product/test sources match the rc6-g2 anchor product snapshot. Pinned Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **Accepted local uncommitted fix.** No commit, push, tag, release, version change, AOT, full xUnit, conformance suite or performance claim.

## Verified gap

- Frozen rc6-g2 real replay had ky 6 diagnostics and react-hook-form 27, all candidate extras against zero Go diagnostics.
- `LiteralUnion<..., string>` expands to literals plus `string & {_?: never}`. A target-intersection weak member suppresses Go's weak-type common-property gate. tscs propagated that direct-member state through signatures but lost it when replacing a primitive source with its apparent type, rejecting three ky sites and one RHF site.
- Reverse coverage exposed a second weak gate omission: intersection sources were skipped entirely, so `string & {_?: never}` was accepted against an unrelated direct weak target where Go reports TS2559. Direct primitives/objects/literals and recursive direct weak targets already reported TS2559.
- The first broader primitive-apparent propagation exposed a companion `any` default bug in ky: `globalThis.fetch.bind(...)` has type `any`, and tscs treated `any` as containing `undefined` when deciding whether an annotated destructuring default removes `undefined`. Go's `hasTypeFacts(any, TypeFactsIsUndefined)` is false, so the binding must remove `undefined`.

## Accepted change

- `src/TypeScriptCS.Core/Semantic/TsType.cs`: when a primitive source falls back to its apparent type for a direct weak target-intersection member, enter the existing scoped target-intersection propagation only for weak object targets. This fixes `LiteralUnion`, preserves direct TS2559, and propagates through nested property/signature checks without changing non-weak object fallback.
- `src/TypeScriptCS.Core/Semantic/TsType.cs`: add intersection-source weak common-property checking by aggregating apparent properties from flat intersection constituents. Shared properties and target-intersection member contexts still bypass the gate; unknown/unresolved constituents retain the conservative fallback.
- `src/TypeScriptCS.Core/Semantic/Checker.cs`: align annotated destructuring defaults with Go by no longer treating `PrimitiveType.IsAny` as an undefined-containing default type.
- `tests/TypeScriptCS.Tests/WeakPrimitiveIntersectionRegressionTests.cs`: five Facts cover nested/plain `LiteralUnion`, reversed intersection, number/matching/disjoint optional members, nested weak property, direct and reverse TS2559/disjoint targets, non-intersection nested failure, recursive cycles, and `any`/`bind` default inference.

## Rejected or narrowed experiments

- Initial invasive attempt applied target-intersection propagation to every primitive apparent-type object target. On the first compiled-CLI replay (`runs/real-replay/r2/`) ky reported 4 diagnostics: three intended removals plus new `Ky.ts(512,3)` fetch incompatibility. The experiment was rejected and narrowed to weak targets; the underlying `any` default mismatch was then fixed separately and validated against Go.
- Direct weak-target acceptance, intersection-order-only checks, or disabling the weak gate globally were rejected because Go requires direct primitive/object/literal/disjoint targets to retain TS2559 and requires reverse intersection-source disjoint targets to report TS2559.
- Fresh array literal `number[] & {0?: {a?:number}} = [1]` remains a pre-existing fresh-literal boundary (declared `number[]` is accepted by both); it is unrelated and was not broadened into this fix.
- The replay helper rejects dirty candidate repositories, so the first launch (`runs/real-replay/r1/`) stopped before execution; the fresh compiled-CLI run used the helper without repository metadata and recorded binary SHA checks instead. All rejected/blocked artifacts remain preserved.

## Verification

- Offline single-node restore/build with `-m:1 -nr:false`, shared compilation/build servers disabled: Release CLI 0 warnings / 0 errors. Framework-dependent CLI hashes: `tscs.exe` `BF01AF51…00C7D`, `TypeScriptCS.Core.dll` `069E2225…FEED37`, `tscs.dll` `02ED9EA6…3510`.
- Focused Go/CLI probes: `weak-positives` and `weak-controls` are exact stdout matches; controls retain five TS2559 messages including reverse intersection-source disjoint assignment.
- Targeted xUnit: final new Fact class 5/5 within a 21/21 weak/optional/non-nullable relation cohort, 0 failed, 0 skipped.
- Compiled-CLI frozen ky/RHF replay (`runs/real-replay/r3/`): ky **6→3**, RHF **27→26**, exactly three ky `LiteralUnion` sites and one RHF `getValidateError.ts:16` removed, **0 added**; emit artifacts remain byte-identical at ky **62/62** and RHF **120/120**.
- Starting rc6 baseline context retained: blind105 **76/13/16**, raw **83/89**; official949 **754/65/130**, raw **819/819**; TypeNeg **59/60**, Vue **23**, Hono **31**. Those full gates were not rerun in this targeted experiment.

## Evidence

- `artifacts/jan/weak/inputs/` contains isolated Go/CLI matrix and focused positive/control probes.
- `artifacts/jan/weak/runs/targeted/` contains offline build outputs, rejected early TRX and accepted final TRX.
- `artifacts/jan/weak/runs/real-replay/r2/` preserves the rejected new-diagnostic replay; `r3/` contains the final compiled-CLI replay, comparisons, logs and outputs.
