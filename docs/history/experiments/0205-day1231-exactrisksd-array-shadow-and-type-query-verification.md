# Experiment 0205: day1231 exactRisksD array-shadow and type-query verification

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / `d31-exactRisksD`.
- Migration note: migrated from read-only sibling `d31-exactRisksD`; renumbered 0190→0205. Companion scope record is 0204; Array 3 tests are permanent and TS2774 remains open/unfixed.
- Status: **Independent verification complete — Array false-positive claim not
  reproduced (no product source fix); type-query TS2774 confirmed as new and left
  unfixed by scope.** The Experiment 0172 combination-candidate acceptance should remain
  held/deferred until TS2774 is handled separately. No commit, push, release, tag,
  version, deployment, network, subagent, goal, cross-thread message, cleanup, deletion
  of prior evidence, or full xUnit run occurred. No performance claim is made.
- Base: clean `040af72` on `day/d31-exactRisksD`. Provenance: pinned read-only
  `typescript-go` commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed
  `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Candidate Release CLI build used single-node MSBuild
  (`-m:1 -nr:false -p:UseSharedCompilation=false`): 0 warnings / 0 errors;
  `TypeScriptCS.Core.dll` SHA-256
  `582C85F1346504E3ACF9E0F4D149485BC12A9668FF4FEB476E234B499406B347`;
  `tscs.dll` SHA-256
  `2714E78163EE169D0B235069BEAFE47B5292242663847067884306ECD5C0DE50`.
- Independent evidence is isolated under `artifacts/night/exactRisksD/` with separate
  `inputs/`, `outputs/{oracle,candidate}/`, `baselines/9ca0cf7/`,
  `comparisons/`, `scripts/`, and `test-results/` paths.

## Counterexample 1: inherited array member through type-only Array shadow

Input `artifacts/night/exactRisksD/inputs/array-shadow.ts` reproduces the reported
module-local `interface Array<T> { custom: T }` plus
`class X extends Array<string>` and `x["push"]` under `--strict --noEmit`.

- Fixed Go: exit 0, no diagnostics.
- Current candidate: exit 0, no diagnostics.
- Pre-existing `9ca0cf7` baseline CLI build (same semantic checker/resolver source):
  exit 0, no diagnostics.
- Read-only Experiment 0172 combination-candidate build (`TypeScriptCS.Core.dll`
  SHA-256 `0A8A6D6D9F5935C5BED27267E873B5A94AE568CF303F9FC5971DDB979DB627A9`):
  exit 0, no diagnostics.
- `inputs/array-push-assignment.ts` assigns `x["push"]` to `string`. All three tools
  report the same TS2322 and message
  `Type '(...items: string[]) => number' is not assignable to type 'string'.`,
  proving that the inherited function property is resolved rather than missing/any.
- Controls: `inputs/array-shorthand-shadow.ts` (array shorthand under local type-only
  `Array`) is exit 0/no diagnostics in all three tools. The true-negative
  `inputs/negative-value-class-array.ts` (value-space `class Array`) and
  `inputs/negative-interface-heritage-array.ts` (type-space interface heritage) are
  both exit 2/TS7053 in fixed Go and the current candidate, with the same missing
  `push` property detail. The `9ca0cf7` baseline reports no diagnostics on those
  negatives because it predates the new implicit-any diagnostics path.

Conclusion: on the exact requested module-local type-only shadow, the new implicit-any
path does not regress the legal inherited array property index. It adds TS7053 only on
the two Go-correct negatives. No production source change was made in
`TypeResolver.cs`, `Checker.Helpers.cs`, or `Checker.cs`.

Three permanent tests were added to
`tests/TypeScriptCS.Tests/TypeResolverHeritageResidualRegressionTests.cs`:

- `LocalTypeOnlyArrayPreservesInheritedGlobalArrayMembers` locks the positive
  `x["push"]` behavior and the Go-exact inherited function type.
- `ValueClassNamedArrayStillRejectsBracketArrayMemberIndex` locks the value-space
  shadow negative TS7053.
- `InterfaceHeritageUsesLocalTypeOnlyArrayAndRejectsGlobalMember` locks the
  type-space interface-heritage negative TS7053.

The existing `LocalTypeOnlyArrayDoesNotShadowGlobalArrayValue` test was retained
unchanged.

## Counterexample 2: type-query-only reference and TS2774

Input `artifacts/night/exactRisksD/inputs/type-query-only.ts`:

- Fixed Go: exit 0, no diagnostics.
- Pre-existing `9ca0cf7` baseline CLI build: exit 0, no diagnostics.
- Current candidate: exit 2 with TS2774 at line 2, column 5:
  `This condition will always return true since this function is always defined. Did you
  mean to call it instead?`
- The read-only Experiment 0172 combination-candidate build reports the same exit 2 /
  TS2774.

This confirms a new false positive not present at `9ca0cf7`. Per task scope, TS2774
was verified only; neither the checker nor tests for TS2774 were changed.

## Targeted verification and hashes

- Differential summary
  `artifacts/night/exactRisksD/comparisons/summary.json` SHA-256
  `1E30C72203525D4B4285F136CA5847C82127147C79A923936C9F8AA6251BA246`.
- Target filter covering `TypeResolverHeritageResidualRegressionTests` and
  `ApparentTypeAugmentationRegressionTests` passed **16/16** (0 failed, 0 skipped),
  TRX SHA-256
  `3A15F2326BB0C2221199A02334E467B72D550B565DAF7D586958E2AE9A373046`.
  The pre-test-addition run is preserved separately at 13/13.
- Updated regression test file SHA-256
  `0116523BD4BA821DE8596EDDD8E1F65BB0DD26BCE1E39675F3C598CF48EE15D2`.
- R6 check/emit and the 922-byte artifact comparison were not applicable because the
  product source and built product behavior were unchanged; only permanent tests were
  added. No full xUnit run or performance claim was made.

## Residuals

- TS2774 on type-query-only references remains open by explicit scope; therefore the
  Experiment 0172 combination-candidate acceptance remains deferred.
- Previously documented TypeNeg 018/021 false TS7053 behavior is unchanged old
  boundary, not a new blocker here. `Ref<any, unknown>` versus `Ref<any, any>`
  wording and the absence of a full xUnit run are likewise not listed as blockers for
  this slice.
