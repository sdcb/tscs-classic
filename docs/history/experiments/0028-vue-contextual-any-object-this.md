# Experiment 0028: Contextual `any` receiver for object literal methods

Date: 2026-12-29 (Asia/Shanghai)

- Starting main: `d2828b66a02c7c96e7ae539e1e1c6f83dca297df` (after Experiment 0027).
- Isolated branch: `fix/vue-contextual-any-this-20261229` (`940a9ee`), cherry-picked to main as `6849226`.
- Scope: Vue `packages/reactivity/src/arrayInstrumentations.ts` 24×TS2740 caused by `<any>{ ... }` object-literal methods receiving the literal type as `this` instead of `any`. No tags/Releases/fixtures or oracle checkout changed.

## Root cause and fix

`RegisterContextualExpressionTypes` returned early for an `any` contextual type at `Checker.cs:7494–7506`, before registering `_contextualObjectThisTypes` for an object literal. Methods inside `<any>{ ... }` therefore fell back to the object literal's own type during checking, and typed array instrumentation methods (`this: unknown[]`) rejected calls with TS2740.

The accepted patch:

- Registers `this: any` for an object literal under an `any` context and propagates that narrow contextual-this information through conditionals, logical/comma expressions, spread, non-null assertions, and array elements, without registering `any` as a general contextual expression type.
- Tracks explicit `ThisType<T>` with `_contextualObjectThisTypeMarkers` so `ThisType<T>` (including `ThisType<any>`) keeps its propagation semantics, while ordinary `<any>` does not leak into nested object properties.
- Removes the ordinary-function fallback to an outer `_currentThisType` at the parameter/body entry points; explicit `this` parameters, contextual function receivers, class/constructor receivers, and arrow-function capture retain pinned Go semantics, while nested normal functions correctly report TS2683 when they have no own `this`.

## Verification

- `ContextualAnyObjectLiteralThisRegressionTests` **11/11 passed**, including `<any>` methods/accessors, `ThisType<T>`, `ThisType<any>` direct/nested, explicit `this`, method-inner arrows, nested normal functions, bare `<any>function`, and `@ts-expect-error`/TS2578.
- Pinned oracle matrix: `matrix` 10/10 positions and codes match (only a pre-existing receiver display-text difference in the negative no-context case); `extra` 3/3 positions/codes match (array/conditional/logical/nested/non-null/default-param); `ThisType<any>` exact 0/0; `TS2578` exact 1/1. Evidence in `tscs-wt-vue-array-this-20261229/artifacts/vue-array-this-20261229/evidence/` with `comparisons.json`, `compiler-runs.json`, `SHA256SUMS.txt` (69/69 hashes).
- Targeted regression suites after the patch: Zod **54/54**, FpTs **25/25**, plus 11 new Facts; TRX files reviewed and archived in the worktree evidence directory.
- r6 Vue check isolated diff: **148→124**, exactly 24 TS2740 removed from `arrayInstrumentations.ts`, `added=0`, `changed=0`; the file's existing 3 diagnostics (TS2578 at 326 and two TS18046 at 334/351) remain, Vue-wide TS2578 stays 6→6.
- Merged-tree gate on main after cherry-pick (`6849226`): serial full xUnit **3,788/3,788 passed**, 0 failed/skipped, 2m54s, TRX `artifacts/goal-20261229-2100/gates/vue-array-this/full.trx`; r6 check on main `artifacts/real-projects/final-d2828b6-20261229-r6-check/summary.json`: Vue **123** (148 baseline minus 1 parser filter fix and 24 TS2740), Hono **81**, routing-controllers **14**, ts-essentials **0/0 exact**. Build Release 0 warnings/0 errors.
- Independent read-only verifier (Laplace): **PASS**, P0=0/P1=0 for the 24×TS2740 scope after evidence gaps were filled. Initial HOLD was for missing evidence, not a product defect found.

## Carry-over

- `<any>{ fn: function () { return this.x } }` still emits TS2683 on C# while pinned Go accepts it; `case08-carry-over.md` and oracle/candidate outputs are preserved. This is a pre-existing neighboring `utilities.go:1120` gap and was intentionally not widened into this patch.
- Receiver-type display text differences in negative diagnostics (for example `{ x: 1; }` versus Go's structured display) remain pre-existing; positions and codes match.
- Remaining Vue/Hono/routing-controllers extras are unchanged and tracked as separate root causes; this experiment does not claim Vue/Hono all-green or clear the performance HOLD.

## Files

- `src/TypeScriptCS.Core/Semantic/Checker.cs`
- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`
- `tests/TypeScriptCS.Tests/ContextualAnyObjectLiteralThisRegressionTests.cs`
- `docs/history/experiments/0028-vue-contextual-any-object-this.md`
- `docs/history/index.md`
