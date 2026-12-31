# Experiment 0204: day1231 exactRisksD Array static-review risk scope

- Date: 2026-12-31 (Asia/Shanghai), day1231 / exactRisksD.
- Migration/audit note: documentation-only record of read-only sibling `d31-exactRisksD`
  evidence under `artifacts/night/exactRisksD/` (sibling note 0190, renumbered 0204);
  the product source and built product behavior were not changed by this audit.
- Status: **Array false-positive claim not reproduced for the specified shadow shape
  (no product source fix); type-query TS2774 newly confirmed and left open by scope.**
  Acceptance of the Experiment 0172 combination candidate remains deferred until TS2774
  is handled separately.

## Actual version and provenance

- Base: clean `040af724b161b32f3b5f2d4538ef4fa6b14913e6`; pinned oracle
  `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and shared `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Candidate Core DLL SHA-256
  `582C85F1346504E3ACF9E0F4D149485BC12A9668FF4FEB476E234B499406B347`.
- Evidence separates `inputs/`, `outputs/{oracle,candidate}/`, `baselines/9ca0cf7/`,
  `comparisons/`, `scripts/` and `test-results/`.

## Refuted Array risk scope

- Exact reported shape (`inputs/array-shadow.ts`): module-local
  `interface Array<T> { custom: T }`, `class X extends Array<string>`, and `x["push"]`
  under `--strict --noEmit`.
- Fixed Go, pre-change baseline `9ca0cf7` and the current candidate all exited `0` with no
  diagnostics. On `inputs/array-push-assignment.ts`, all three reported the same TS2322
  and message `Type '(...items: string[]) => number' is not assignable to type 'string'.`,
  proving the inherited `push` function property was resolved rather than missing or
  `any`.
- Controls: `array-shorthand-shadow.ts` (array shorthand under local type-only `Array`)
  was exit `0`/clean in all three tools. Two true negatives,
  `negative-value-class-array.ts` (value-space `class Array`) and
  `negative-interface-heritage-array.ts` (type-space interface heritage), both exit `2`
  with TS7053 in fixed Go and the current candidate, with the same missing-`push` detail;
  baseline `9ca0cf7` was silent because it predates the new implicit-any path.
- Therefore the new implicit-any path adds TS7053 only on the two Go-correct negatives
  and does not regress legal inherited array property indexing for this tested
  module-local type-only shadow shape. No production source change was made in
  `TypeResolver.cs`, `Checker.Helpers.cs` or `Checker.cs`.

## Permanent tests and targeted verification

- Three tests were added to
  `tests/TypeScriptCS.Tests/TypeResolverHeritageResidualRegressionTests.cs` (SHA-256
  `0116523BD4BA821DE8596EDDD8E1F65BB0DD26BCE1E39675F3C598CF48EE15D2`): the legal
  inherited-member positive, the value-space class-shadow TS7053 negative, and the
  interface-heritage TS7053 negative. The existing
  `LocalTypeOnlyArrayDoesNotShadowGlobalArrayValue` test was retained unchanged.
- Target filter covering `TypeResolverHeritageResidualRegressionTests` and
  `ApparentTypeAugmentationRegressionTests` passed **16/16** (`0` failed, `0` skipped;
  TRX SHA-256 `3A15F2326BB0C2221199A02334E467B72D550B565DAF7D586958E2AE9A373046`).
  The pre-test-addition run is preserved separately at **13/13** (TRX SHA-256
  `EF27A65F2021D3DDEBC969E974DBFC1FF902F409041AD27EB0EFF32B881290F9`).

## Open risk outside the refuted scope

- `inputs/type-query-only.ts` remains a confirmed new false positive: fixed Go and
  `9ca0cf7` exit `0`, while the current candidate exits `2` with TS2774 at line 2,
  column 5. It was verified only, not fixed.
- The Array result refutes only the reported module-local type-only shadow
  `x["push"]` claim and its tested controls; it is not a blanket statement over all
  Array shadowing, indexed access or type queries.
- Because only permanent tests were added and product source/built behavior was
  unchanged, R6 check/emit and the 922-artifact comparison were not applicable. No full
  xUnit run or performance claim was made.
