# Experiment 0027: Narrow union residual inference for `filter(Boolean)`

Date: 2026-12-29 (Asia/Shanghai)

- Starting main: `5115d47eae50a06313c1bea66829c3cebd545fbf`; product tree remains `bc516125287f4c093e0c57081d26e1d91e1ea1c7`.
- Isolated branch: `fix/filter-boolean-union-inference-20261229` in `tscs-wt-filter-boolean-20261229`.
- Constraints preserved: no tag/Release changes, no fixture rebuild, no test weakening, no oracle update; main-thread gates and independent read-only review remained separate.

## Root cause

`Boolean` is a callable object whose generic call signature is `<T>(value?: T): boolean`. Instantiating that signature against a union argument such as `string | false | undefined` reaches `TypeRelations.InferFromType`'s union-to-union branch with `T | undefined` on the generic side. The previous loop skipped non-parameter members such as `undefined`, then paired the remaining generic member with `remaining[0]`, binding `T` to only canonical `string`. `Boolean` was consequently seen as accepting only `string | undefined`, producing TS2769 for Hono `sse.ts` and Vue `parser.ts` even though pinned `tsgo` accepts both.

## Accepted narrow fix

Only when a union-to-union inference has exactly one unmapped naked type parameter and every other generic-side constituent is a `PrimitiveType` or `LiteralType`:

1. Consume all contextual constituents matching the fixed primitive/literal members using simple base identity (`string`/`number` primitives match literals of the same base; numeric literals also compare by parsed numeric value so `1` and `1.0` match).
2. Bind the single naked type parameter to the union of the residual contextual constituents (or the original contextual union when none remain).

All other union, object, array, tuple, function, overload and intersection paths are left exactly as in `5115d47`. The change in `src/TypeScriptCS.Core/Semantic/TsType.cs` is +64 lines; no other product file changed.

## Rejected broad approach and carry-over

An initial implementation broadened the patch to a general two-phase exact/nominal-close union matcher plus hand-written object/function identity (about 488 lines). Independent reviewers repeatedly found new edge regressions in that reimplementation (anonymous object identity, different structurally identical interfaces, method/property flags, generic signature alpha-renaming, type-predicate parameter index/name, private/protected declaration identity, numeric literal identity). Even after those were repaired, the approach still differed from pinned `inferFromMatchingTypes` on all-pairs matching, depth ordering and multi-candidate aggregation, and invasive intersection matching. It was abandoned because a narrow local fix delivered the target semantics with far less risk.

The following remain explicit pre-existing carry-over, not claimed fixed:

- tuple/function/anonymous-object/readonly-array union close-match discrepancies;
- `T | U` return-only over-acceptance (`callable-two-params-return-gap.ts`) and wrapped two-parameter cases;
- intersection-to-intersection inference still uses the original coarse key/fallback;
- full `inferFromMatchingTypes` all-pairs/depth/candidate-union alignment.

## Verification

- Focused regression tests: `FilterBooleanUnionInferenceRegressionTests` **11/11 passed** (Hono SSE shape, three union constituent orders, callable object generic optional callback, without-undefined and reversed order, narrow non-generic predicate negative, positive control, result retains `false | undefined`, numeric literal `1`/`1.0`, two-unbound-parameters negative).
- Pinned oracle probes in `artifacts/goal-20261229-2100/probes/filter-boolean/` and `.../filter-boolean-risks/`: baseline candidate produced four extra TS2769s (Hono shape plus three orders); patched candidate matches oracle modulo the pre-existing `Type 'false'` vs `Type 'boolean'` detail text on the intentional narrow-predicate negative. Across all risk probes, no diagnostic was newly rejected or accepted relative to baseline when oracle passed.
- Real-project r6 check on the final candidate (`AE0411CF…C1D6`, oracle `28FF1FEF…36E5`): **Hono 82→81** (only `src/helper/streaming/sse.ts(41,17)` TS2769 removed), **Vue 148→147** (only `packages/compiler-core/src/parser.ts(881,43)` TS2769 removed), routing-controllers 14 unchanged, ts-essentials 0/0 exact pass. Full block diff: added=0, changed=0; only the two expected diagnostics removed. Evidence: `tscs-wt-filter-boolean-20261229/artifacts/real-projects/filter-boolean-final-20261229-r6-check/summary.json` and raw stdout files.
- Final serial full xUnit: **3,777/3,777 passed**, 0 failed/skipped, 2m47s, TRX `artifacts/goal-20261229-2100/gates/filter-boolean/filter-boolean-final-full.trx` (single testhost, `eng/xunit.serial.runsettings`).
- Independent read-only final verdict (Linnaeus): **PASS** for the narrowed diff; no new P0/P1; only the documented carry-over outside this patch remains.

## Files

- `src/TypeScriptCS.Core/Semantic/TsType.cs`
- `tests/TypeScriptCS.Tests/FilterBooleanUnionInferenceRegressionTests.cs`
- `docs/history/experiments/0027-filter-boolean-union-inference.md`
- `docs/history/index.md`
