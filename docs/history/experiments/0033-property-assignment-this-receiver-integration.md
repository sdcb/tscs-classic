# Experiment 0033: Property-assignment function `this` receiver integration (HOLD)

Date: 2026-12-29 (Asia/Shanghai)

- Integration branch: `integration/plan-b-20261229` in
  `tscs-wt-plan-b-integration-20261229`; starting commit
  `aca9547bbae6f1d5d86c240d28a105b03405ddeb` (Experiment 0032).
- Candidate slice: `60d5cd02425d09cc4b952c649e8ead0e323f0014`
  (`fix: preserve property-assignment receiver for function this`).
- Explicitly excluded: `ddc866edaad85d617607f406a6322158fde08c77`
  (`feat/d2-graph-stage-a-20261229`, D2 semantic reuse and graph-only capture).
- Status: **BLOCKED / HOLD — no commit**. The `60d5cd0` slice and its test were
  applied with `apply_patch` and left uncommitted after the mandatory three-way
  check found a new `strict: false` diagnostic regression.

## Patch applied

Only the two files from `60d5cd0` were changed: `Checker.cs` adds the
`_currentThisTypeIsPropertyAssignmentReceiver` propagation flag so a function
expression assigned directly through a property access can recover its receiver
as implicit `this`, and `JsxSemanticWaveTests.cs` adds the original JSX
`<this>` regression test. The working-tree diff is 35 insertions and 1 deletion.
No D2 file, semantic-reuse hook, artifact, oracle input, baseline, or sibling
worktree was modified.

## Verification

The pinned Go oracle was the frozen `../tscs/artifacts/tools/tsgo.exe`
(SHA-256 `28FF1FEF…36E5`, pinned checkout `../typescript-go` at
`89d5d5b2849a0db0957065889ca58536fa6d2e4a`). The `0fb1fd4` baseline was built
from an archive extracted under `artifacts/plan-b/integrate3/sources/`; the
candidate was built from the current worktree.

- Release CLI builds: baseline and candidate both succeeded with 0 warnings /
  0 errors.
- Targeted tests: `JsxSemanticWaveTests` plus
  `ContextualAnyObjectLiteralThisRegressionTests` **22/22 passed**; the wider
  13-class `this`/JSX cohort **70/70 passed**. No full xUnit run or performance
  sampling was performed.
- Three-way CLI matrix: **32 cases**, **14/32** baseline cases exact-matched Go,
  **25/32** candidate cases exact-matched Go, and `candidate == baseline` on
  **18/32**. Every requested area had positive and negative cases: the original
  JSX repro, direct property assignment, object instance and prototype,
  non-direct RHS forms, nested normal functions/arrows/default parameters,
  explicit `this`, `strict`/`noImplicitThis`, and Vue contextual-`any` `this`.
- Accepted fixes: the original JSX repro changed from baseline `TS2683(8,11)` to
  Go-exact `TS2786(8,11)`. Direct object/class/prototype assignments, nested
  arrows, inner property assignments, and the `any` property receiver now match
  Go, including negative missing-member cases. Explicit `this`, non-direct
  conditional/comma/arrow/cast RHS, nested normal functions, and contextual-any
  negative cases matched Go.

## Blocking regression

With `--noEmit --strict false`, `strict-false-direct.ts` contains:

```ts
interface Target { value: number; method?: () => number; }
const invalid: Target = { value: 1 };
invalid.method = function () { return this.missing; };
```

- Go oracle: exit **0**, no diagnostics.
- `0fb1fd4` baseline: exit **0**, no diagnostics.
- Candidate: exit **2**,
  `strict-false-direct.ts(8,44): error TS2339: Property 'missing' does not exist on type 'Target'.`

`60d5cd0` assigns `_currentThisType = assignmentThisType` without checking the
effective `noImplicitThis` mode. The pinned Go `getContextualThisParameterType`
only supplies the property-assignment receiver when `noImplicitThis` is enabled.
Thus the candidate turns an implicit-`any` receiver into a concrete receiver
under `strict: false` and adds a false diagnostic. This is a real new regression
against both the baseline and the oracle, so commit was paused.

The related option boundary is narrower: C# currently has no independent
`NoImplicitThis` option field. In the matrix, `strict: false, noImplicitThis:
true` gives Go/candidate `TS2339` vs baseline none, while `strict: true,
noImplicitThis: false` gives Go none, baseline two `TS2683` diagnostics, and
candidate one `TS2339` diagnostic. Any follow-up needs an explicit
`noImplicitThis` gate and must not weaken the retained oracle cases.

## Unchanged boundaries and residual gaps

These were identical between baseline and candidate and therefore were not
introduced by this slice:

- Parenthesized function-expression RHS: Go walks parentheses and accepts it;
  baseline and candidate both emit `TS2683`.
- Element-access assignment (`target["method"] = function …`): Go supplies the
  receiver; baseline and candidate emit `TS2683`.
- Direct `this` in a default parameter initializer: Go emits `TS2683`; baseline
  and candidate emit nothing.
- Arrow inside a default parameter initializer: Go emits nothing; baseline and
  candidate emit `TS7041`.
- Vue nested-object negative: positions and `TS2339` code match Go; receiver
  display text remains `{}` vs Go's `{ method(): any; }`.

## Evidence and decision

All raw evidence is retained under the ignored
`artifacts/plan-b/integrate3/` tree: build logs, baseline snapshot identity,
targeted/cohort TRX files, per-case raw stdout/stderr/exit files for all three
tools, `matrix/initial/comparison.json`, `comparison.txt`, and SHA-256 lists.
The worktree remains dirty with the uncommitted slice and this record. No
commit, push, release, remote execution, oracle update, or performance claim
was made.
