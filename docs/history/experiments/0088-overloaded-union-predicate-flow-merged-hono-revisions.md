# Experiment 0088: overloaded union predicate flow — merged honoA/honoB/honoC revisions

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night3

- Status: **Accepted final honoC candidate; integrated into n31-integrate as `769f5b5`.** The three source records in `../n31-honoA` were numbered 0079, 0080 and 0081, colliding with this tree's night1 records 0079–0081; per the night3 instruction they are consolidated here as one numbered record with all failed/rejected revisions and corrections preserved below.
- Source starting state: `../n31-honoA` on `night/n31-honoA`, uncommitted final honoC working tree on int12 `9e032c3`; fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; read-only oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Integration base was night2 `d1deb05` (after vueB), with compC committed first as `03d3f7f`.
- Night3 integration: exact source diff for `Checker.Flow.cs`, `Checker.Helpers.cs` and `Checker.cs` applied without conflict on top of compC; the three added test files are byte-identical to the source (SHA-256 `3D2F8C836EABF366571F15B22D0FEFF7289927126DDDCA18C4913EC9BE7B6ED8` ArrayEveryOverloadFlowRegressionTests.cs, `B0D1D18E6C3C7EAD7525BF542E9AE4AD7490C3F1F6CB94EF5C60D430FD70A785` OverloadedUnionPredicateFlowRegressionTests.cs, `CB53D995D1804CBE73D0A17F3DEF5C1E33161421D092D3B55FD8C5CC4F092A4E` UnionTypePredicateFlowRegressionTests.cs), committed as `769f5b5` after `8969df1` allowed the `artifacts/night/night3` WarmLab evidence root. The source records' rejected r1 Vue regression, honoB union-predicate HOLD and final honoC overloaded-union matching correction are retained in full below; none of the sibling evidence was modified.
- Independent night3 targeted evidence: offline single-node Release build 0 warnings / 0 errors; original 80-case cohort **80/80** TRX `artifacts/night/night3/runs/targeted-honoC/original-80/targeted.trx` SHA-256 `9BA343C6A94F3A64FE9EA31AF534EF040215BC77F942A951D1C639BF6749DD0B`; supplemental 53-case cohort **53/53** TRX `artifacts/night/night3/runs/targeted-honoC/supplemental-53/targeted.trx` SHA-256 `A75FF53E62189DE06DC10008DCF07CB83009CF7BFAA9109AA9612289D1DD948F`; new overloaded/union regression cohort **7/7** TRX `artifacts/night/night3/runs/targeted-honoC/new-overload-union-7/targeted.trx` SHA-256 `619783165325CB1125343D8A73B30D48261B50B45F4C1FF86815D0AACC2FA100`.
- Fixed Go positive/negative guards: six source fixtures (old positive/negative, union positive/negative, overloaded-union positive/negative) were copied read-only into `artifacts/night/night3/inputs/generic-guard/`; the candidate-vs-Go exact exit/stdout check is run after the combined AOT publishes and recorded under `artifacts/night/night3/runs/r3/guards/` and summarized in Experiment 0089.
- Boundaries: source AOTs and r6 48→54 results are historical targeted evidence from `../n31-honoA`; combined night3 gate against night2 (Vue 45 unchanged, Hono 59→53, 922/922 byte-identical) is recorded in Experiment 0089.

## Round 1 source record — honoA / source Experiment 0079

Date: 2026-12-30/31 (Asia/Shanghai), night 1231

- Worktree / branch: `C:\Users\sdfly\tscs-workspaces\n31-honoA` on `night/n31-honoA`.
- Starting baseline: `9e032c3e547948f8b0c65ef8a324b553076e8e4c` (Experiment 0078,
  int12 final); baseline AOT `DED7B3C6113A4E45D245917C0AEDFC5DB0B6B9104FC052FD6745FE21FEE6D791`.
- Fixed Go: `C:\Users\sdfly\source\repos\typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: one generic-overload common-cause fix, focused tests, fixed Go guards, one final AOT
  publish, and four-project r6 check/emit audits. No full xUnit, commit, push, release, version,
  deployment, network, cleanup, or performance claim.

## Common cause and change

`Checker.Flow.TryGetTypePredicateCall` previously selected the first call signature carrying a
type predicate without running ordinary overload applicability. `Array.prototype.every` declares
`every<S extends T>(...): this is S[]` ahead of `every(...): boolean`, so a boolean-only callback
such as Hono's `htmlArray.every((html) => !html.callbacks?.length)` was treated as the type
predicate overload. After the early-return branch, the false flow state narrowed `htmlArray` to
`never`, producing `src/jsx/components.ts(206,16)` and five linked implicit-`any` diagnostics.

The fix mirrors pinned Go `narrowTypeByCallExpression -> getEffectsSignature ->
getResolvedSignature`: call signatures are matched in ordinary invocation order with
`TryMatchSignature` and `ArgumentsAssignable`, and only the selected overload supplies a flow
effect. A matching non-predicate overload yields no predicate narrowing. Explicit predicate
overloads still narrow, including generic `this is S[]` and parameter predicates.

The first candidate (`round-honoA`, AOT `8DC5EDEC0624C858E3866FDC0C7EDE5333B672D852B00E107EAF96575A30A470`)
removed the six Hono diagnostics but caused Vue `48 -> 50` at
`transformExpression.ts(317,42)` and `(317,49)`: `isStaticProperty(parent!)` failed overload
applicability because `ResolveFlowExpressionType` returned the pre-assertion nullable flow type
for `parent!`. That rejected candidate and its evidence remain intact under
`artifacts/night/honoA/outputs/{aot/round-honoA,r6-check}`. The final candidate makes
`ResolveFlowExpressionType` honor non-null assertions before matching and restores Vue to 48.

`tests/TypeScriptCS.Tests/ArrayEveryOverloadFlowRegressionTests.cs` adds six Facts covering:
Hono-shaped boolean `every` after early return, no element-union narrowing from a boolean
callback, preserved explicit `every` predicate narrowing, custom generic type-predicate overload
selection, rejection of an incorrect narrowed type, and non-generic predicate selection with a
non-null-asserted argument.

## Fixed Go positive/negative guards

- `artifacts/night/honoA/inputs/generic-guard/positive.ts`: Go exit 0, final AOT exit 0, exact
  stdout match. It covers the Hono boolean-`every` shape, explicit predicate narrowing, custom
  generic overload selection, ordinary generic identity/map inference, and `parent!` predicate
  flow.
- `artifacts/night/honoA/inputs/generic-guard/negative.ts`: Go exit 2 with six diagnostics, final
  AOT exit 2 with byte-identical stdout. It keeps ordinary boolean callbacks un-narrowed, keeps
  explicit and custom generic predicates narrowing, and preserves ordinary generic inference
  errors.
- Baseline and candidate outputs, hashes, and `allExact=true` are recorded under
  `artifacts/night/honoA/baseline/generic-guard-final/` and
  `artifacts/night/honoA/outputs/generic-guard-final/` (summary SHA-256
  `13146077F1B70185E5A66B52677965EDBEF6871427121BC0FEC47BA529294827`).

## Verification

- Offline single-node (`-m:1 -nr:false`, shared compilation/build servers disabled) Release
  CLI and test builds: 0 warnings / 0 errors.
- Focused predicate/overload/generic cohort: **80/80**, TRX SHA-256
  `00DB3AE2886E3DDC287BD210CB744F81C3E45A925A9E6D77EAEAA24F3419C83F`.
- Additional non-null/predicate/flow/generic cohort: **53/53**, TRX SHA-256
  `163226E848D5D21FE11DD8E11489A6AFF9BEFF191F82A748ECE346E1D3C5C4F3`.
- Final Native AOT `artifacts/night/honoA/outputs/aot/round-honoA-r2/publish/win-x64-aot-honoA/tscs.exe`:
  SHA-256 `BF524A55D5D7A948C3A7FD63C8D9DE0239EFE03470EB3407AF3CD1BA8EB9149F`,
  17,900,032 B, Version 0.4.0 (48.7 s, offline restore from local NuGet cache).
- Independent r6 inputs were materialized from the read-only main-tree snapshot into
  `artifacts/night/honoA/inputs/r6-projects`; all 4,253 manifest files, bytes, and tree digests
  for Vue, Hono, routing-controllers, and ts-essentials match the frozen manifest
  (`baseline/r6-inputs-verification.json` SHA-256
  `13886CB392AD6AD4470B5A213D6F8E92C645772A83429AB0EEEE297D4FDC2C2C`).
- Final four-project check and emit audit (`outputs/audits/r6-bitwise-audit-final.json`, SHA-256
  `2F11DE9F4A3F3710EFD856893F3A30BC705812A2B73A93C724F33ABFD4D12B4D`):
  - check: Vue **48 -> 48**, Hono **60 -> 54**, routing-controllers **0 -> 0**,
    ts-essentials **0 -> 0**; exactly **6 removed / 0 added / 0 changed sites**.
  - emit: the same **6 removed / 0 added / 0 changed sites** in every project count above.
  - 922 emitted files: **922/922** match Go by per-file SHA-256 (**461 JS + 461 maps**),
    0 missing, 0 extra, 0 changed versus int12 baseline, 0 regressions.
  - All four projects retain immutable input match and stable oracle exit/output in both
    variants; no timeout or memory-cap event.

## Evidence layout and remaining work

Independent evidence is separated under `artifacts/night/honoA/`:
`inputs/` (Go guards, probes, staged r6 projects), `baseline/` (Go guards, int12 r6 check/emit,
input verification), `outputs/` (AOT, tests, final/rejected runs, audits), and `scripts/`
(reproducible orchestration). Rejected r1 runs and the initial assertion-only test failure are
retained. `git diff --check` is clean.

Hono residuals are now 54 in check and emit; the shared reduction in both is complete in both
variants. Inherited Vue 48 and other project residuals are unchanged. This targeted run does not
claim the full serial xUnit gate, frozen 105, official 949, Linux CI, or performance.


---

## Round 2 source record — honoB / source Experiment 0080

Date: 2026-12-30/31 (Asia/Shanghai), night 1231

- Worktree / branch: `C:\Users\sdfly\tscs-workspaces\n31-honoA` on `night/n31-honoA`.
- Starting state: uncommitted Experiment 0079 candidate (`Checker.Flow.cs`, six Array.every
  regression Facts, 0079 record/index, old `artifacts/night/honoA/` evidence) on top of int12
  `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Fixed Go: `C:\Users\sdfly\source\repos\typescript-go` @
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe`,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: reproduce and repair the independent-review union-predicate HOLD, add positive/negative
  regression coverage, then rerun the original focused cohorts, fixed-Go guards, AOT, r6
  check/emit and 922-file audit. No full xUnit, commit, push, release, version/deployment,
  network, cleanup, old-evidence rewrite, or performance claim.

## Confirmed regression from Experiment 0079

The review's minimal counterexample was reproduced against fixed Go, int12 AOT (`DED7B3C6…FEE6D791`)
and the r2 candidate AOT (`BF524A55…B9149F`):

```ts
declare const guard:
  | ((x: string | number) => x is string)
  | ((x: string | number) => x is number);

export function f(x: string | number): string {
  if (guard(x)) {
    return x;
  }
  return "";
}
```

Go and int12 both report `TS2322` at `return x` because the composite predicate is
`x is string | number`; r2 incorrectly enumerated union-member signatures and selected the first
member predicate `x is string`, producing zero diagnostics. This was a newly introduced missed
error, not an inherited boundary.

Pinned Go `getSignaturesOfType`/`getUnionSignatures` first synthesizes a union call signature;
`getUnionOrIntersectionTypePredicate` then combines constituent non-assertion predicates of the
same kind and parameter index into a union (for union signatures) of asserted types, while
permitting a union constituent that returns literal `false` to be ignored. The candidate now:

- obtains flow-call signatures through `TryGetCallSignaturesOfType`, so callable unions expose
  their synthesized composite signatures rather than independent member callbacks;
- combines constituent non-assertion predicates by predicate kind and parameter index, emits the
  combined parameter name for flow lookup, and ignores literal-`false` constituents only for
  unions; assertions and non-`false` predicate-less constituents suppress a composite predicate.

Changes are confined to `Checker.Flow.cs` and `Checker.Helpers.cs`. Experiment 0079's record and
all `artifacts/night/honoA/` evidence remain untouched.

## Regression coverage and fixed-Go guards

- New `tests/TypeScriptCS.Tests/UnionTypePredicateFlowRegressionTests.cs` contains three Facts:
  the review counterexample still reports `TS2322`; a wider `string | number | boolean` union
  narrows true to `string | number` and false to `boolean`; different parameter names match by
  index and a literal-`false` member preserves the remaining predicate.
- New guards: `artifacts/night/honoB/inputs/generic-guard/union-positive.ts` (Go/candidate exit 0,
  byte-identical) and `union-negative.ts` (Go/candidate exit 2, three byte-identical diagnostics,
  including rejection of first-member-only narrowing and a non-false `boolean` member).
- The original `artifacts/night/honoA/inputs/generic-guard/{positive,negative}.ts` guards were
  rerun read-only and remain byte-identical to Go; `/honoB` records the fresh outputs.
- Targeted xUnit: union predicate **3/3**, original cohort **80/80**, supplemental flow/generic
  cohort **53/53**. All passed with 0 skipped.

## Final smoke evidence

- Fresh Native AOT `artifacts/night/honoB/outputs/aot/round-honoB/publish/win-x64-aot-honoA/tscs.exe`:
  17,900,544 B, Version 0.4.0, SHA-256
  `31F35FB3CF7AF556DB935294D58ACD859B5C61BBFF872EC6E5D28E4D33C9BC09`
  (78.9 s, offline single-node restore/publish).
- Independent `honoB` r6 inputs: 4,253 manifest files and all four source tree digests match the
  frozen manifest (`artifacts/night/honoB/baseline/r6-inputs-verification.json`, SHA-256
  `809E40BB47B0B42D0B7A2F7C95FFDBA61AE0F3318FD4F57C0B69443CD42A08B0`).
- Final `r6-bitwise-audit-final.json` (SHA-256
  `3939FF95A6D126BBF9A0712CFCD12E8B53D4FF2DB31ACAC2DADBBD2AFC1864F6`) gates all true:
  - check and emit each: Vue **48 -> 48**, Hono **60 -> 54**, routing-controllers **0 -> 0**,
    ts-essentials **0 -> 0**; **6 removed / 0 added / 0 changed sites** per variant.
  - emitted artifacts **922/922** match Go by per-file SHA-256 (**461 JS + 461 maps**),
    0 missing/extra/changed versus int12, 0 regressions; binaries unchanged during runs.
- Evidence is separated under `artifacts/night/honoB/{inputs,baseline,outputs,scripts}/`; the
  r2 HOLD counterexample output remains preserved in `inputs/probes` and the new correction is
  recorded here without rewriting 0079 or `/honoA` evidence. `git diff --check` passes.

Hono remains at 54 diagnostics in check/emit; Vue remains at 48. Inherited non-target and full
gate boundaries remain unchanged; no full-suite or performance claim is made.


---

## Round 3 source record — honoC / source Experiment 0081

Date: 2026-12-30/31 (Asia/Shanghai), night 1231

- Worktree / branch: `C:\Users\sdfly\tscs-workspaces\n31-honoA` on `night/n31-honoA`.
- Starting state: uncommitted Experiments 0079/0080 (`Checker.Flow.cs`, `Checker.Helpers.cs`,
  two regression groups, records/index, read-only `artifacts/night/honoA` and `/honoB`) on
  int12 `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Fixed Go: `C:\Users\sdfly\source\repos\typescript-go` @
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: reproduce the independent review HOLD with four-way measurements, align callable-union
  signature pairing with pinned Go, add positive/negative regressions for overloaded union
  members plus ordinary generic overload/generic union matching, and rerun targeted tests, guards,
  AOT, r6 check/emit and 922-file audit. No full xUnit, commit, push, release, version/deployment,
  network, cleanup, old-evidence rewrite, or performance claim.

## Confirmed regression

The review counterexample is `artifacts/night/honoC/inputs/probes/overloaded-union-predicate-counterexample.ts`:
`A | B` has two overloads per constituent with swapped parameter lists
(`string | number` vs `string | number | boolean`) and different predicates. Four-way measured
outputs in `artifacts/night/honoC/outputs/four-way/summary.json`:

- fixed Go and int12 AOT both report `TS2322` at `return x` (`string | number` is not assignable
  to `string`);
- 0079 r2 AOT (`BF524A55…B9149F`) and 0080 honoB AOT (`31F35FB3…C9BC09`) both incorrectly
  report zero diagnostics;
- 0081 honoC final AOT matches Go/stdout exactly (`TS2322`).

The bug was in `Checker.cs` `CombineUnionCallSignatures`: when multiple union constituents
carried overloads, it paired the first signature with the first generic-compatible signature in
each other list instead of applying Go `getUnionSignatures -> findMatchingSignatures`. It paired
`A`'s `string | number` overload with `B`'s `string | number | boolean` overload, combining the
two `string` predicates and narrowing the true branch to `string`.

## Correction

`CombineUnionCallSignatures` now follows pinned Go's matching contract:

- non-generic union signatures match by full signature shape (parameter count, minimum argument
  count, effective rest parameter, parameter types, `this` type), trying exact identity matches
  before Go's optional/rest partial fallback;
- generic signatures require the same type-parameter count, constraints and defaults, mapped
  parameter/return types and identical predicate kinds/parameter positions in every constituent,
  and are taken only from the first constituent;
- matched signatures are deduplicated ignoring return types only for the result-membership check,
  then combined through the existing union/intersection member combiner; this combiner now also
  preserves the combined explicit `this` parameter.

Changes are in `Checker.cs` and `Checker.Helpers.cs`; 0079/0080 records and all `/honoA` and
`/honoB` evidence remain untouched.

## Regression tests and fixed-Go guards

- `tests/TypeScriptCS.Tests/OverloadedUnionPredicateFlowRegressionTests.cs` adds four Facts:
  overloaded-union counterexample still reports `TS2322`; overloaded matched signatures still
  narrow true to `string | number` and false to `boolean`; identical generic union functions keep
  exact inference; ordinary generic overload resolution still rejects a wrong return type.
- Guard fixtures in `artifacts/night/honoC/inputs/generic-guard/` add an overloaded-union positive
  (exit 0) and negative (exit 2, three exact diagnostics). The runner also reruns the read-only
  0079 and 0080 positive/negative pairs: all six fixtures match Go exit/stdout byte-for-byte.
- Targeted xUnit: overloaded union **4/4**, prior union **3/3**, original cohort **80/80**,
  supplemental flow/generic/overload cohort **53/53**, all passed with zero skipped.

## Final smoke evidence

- Fresh Native AOT `artifacts/night/honoC/outputs/aot/round-honoC/publish/win-x64-aot-honoA/tscs.exe`:
  17,905,152 B, Version 0.4.0, SHA-256
  `54F6AFC3CFCBC59C3D00DAB9A107E4D66A5361858A7540A7A42EAD86239167A8`
  (61.5 s, offline single-node restore/publish).
- Independent `/honoC` r6 inputs match all 4,253 manifest files and four tree digests
  (`baseline/r6-inputs-verification.json`, SHA-256
  `5886C69A521E32486166EA94E4C0AA58C1F1100A52603E406CF4F1D79FD20866`).
- `outputs/audits/r6-bitwise-audit-final.json` (SHA-256
  `A757A449ADCCDC44175ED58BB9F0203E8BC85F83BD55046951D962FDA0803CA7`) gates all true:
  check and emit each retain Vue **48 -> 48**, Hono **60 -> 54**, routing-controllers **0 -> 0**,
  ts-essentials **0 -> 0**, with **6 removed / 0 added / 0 changed sites** per variant.
- Emitted artifacts **922/922** match Go by per-file SHA-256 (**461 JS + 461 maps**),
  0 missing/extra/changed versus int12, 0 regressions; both binaries unchanged during runs.
- Evidence is separated under `artifacts/night/honoC/{inputs,baseline,outputs,scripts}/`;
  `git diff --check` passes. The four-way summary is preserved at
  `outputs/four-way/summary.json` (SHA-256
  `FC7A3E8EE4E7799D2E4D471C3947C6AEE1F5B4BE5A3CD6F977FD97F724D8C274`).

Hono remains at 54 diagnostics in check/emit; Vue remains at 48. Full-suite and inherited
boundaries remain unchanged; no performance claim is made.
