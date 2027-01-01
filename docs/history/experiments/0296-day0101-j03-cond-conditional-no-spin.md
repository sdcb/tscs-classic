# Experiment 0296: day0101 j03-cond conditional no-spin branch laziness and diagnostic fidelity

> Integration provenance (2027-01-01): migrated from `j03-cond` uncommitted final change; originally Experiment 0263 on that branch, renumbered to 0296. Combined integration is Experiment 0316.
>
> Erratum (2027-01-01): the sibling draft's "fixed Go baseline has 11 diagnostics" was a counting typo; the raw fixed-Go output has **12 diagnostic entries**. The target expectation is Go's 12 diagnostics.

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-cond` focused repair.
- Status: **Accepted local focused fix**, with offline Release build, bounded executable checks,
  and targeted xUnit only. No AOT, full xUnit, full blind105/official949/R6 gate, release,
  version change, performance sample, or performance claim was made.
- Provenance: pinned Go HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed Go executable
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, frozen rc6-g2
  executable SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  Baseline gates, tests, and version remained unchanged.

## Diagnosed case

`blind13x6/conditional/conditionaltypedoesntspinforever-0a30a6a0` on frozen rc6/a2 emitted
five extra `TS2589` diagnostics at 19:33, 31:45, 32:30, 61:35, and 73:51, and omitted Go
diagnostics at 94:21, 96:41, and 97:71. The a2 and rc6 stdout matched byte-for-byte. The
fixed Go baseline has **12 diagnostics** and no `TS2589`.

## Accepted local changes

- `TypeResolver.ResolveConditionalTypeCore`: determine deferred operands once; keep branches
  lazy when an operand is deferred or the permissive/restrictive decision is inconclusive.
  Retain `CheckConditionalBranchDiagnostics` only for the original unresolved-environment path.
  Provenance: pinned `getConditionalType` (checker.go 24495-24555).
- `DeferredTypes.EvaluateConditionalBranch`: pass the conditional and materialize only the
  selected branch. The previous argument evaluation forced both `TrueType` and `FalseType`,
  recursively re-entering the unselected false branch and triggering the same-key depth guard.
  Both branches remain forced for `any` and distributed-union paths that need them.
- `Checker.ResolveValueSymbolTypeCore`: when a top-level arrow initializer is resolved while
  diagnostics are suppressed, register it for the existing deferred-body pass. The normal
  top-level statement check then lifts initializer-flow suppression and emits 94/96/97 once.
- `TsType.AreComparableDirectional`: apply the `keyof T` base constraint
  `string | number | symbol` in the comparable relation, matching pinned `getApparentType`
  (checker.go 21843-21871); assignability rules are unchanged. This removes the candidate-only
  `TS2352(96,29)`.
- `Symbols.MergeObjectMembers`: for own methods merged across bundled-library interfaces,
  place the incoming declaration group before existing groups, matching pinned
  `reorderCandidates` (checker.go 9047-9094). The `Object.keys` fallback now reports the later
  es5 parameter type `object` instead of `{}`; user/inherited overload ordering is unchanged.
- Added `tests/TypeScriptCS.Tests/ConditionalNoSpinRegressionTests.cs` with five permanent
  facts covering the reduced false-positive case, real same-key recursion, generic `keyof`
  array assertions, merged `Object.keys` diagnostics, and all 12 old blind case diagnostics.

## Verification

- Offline single-node Release restore/build (`-m:1 -nr:false`, shared compilation and NuGet
  audit disabled, local package cache only): **0 warnings / 0 errors**.
- Targeted xUnit, wrapped by the cross-process build permit, all passed: 11/11 core
  conditional/depth facts; 507/507 conditional, depth, instantiation, assertion, overload, and
  caching cohort; 368/368 contextual/initializer/deferred-flow cohort; 84/84 library-merge and
  overload-diagnostic cohort. Filters overlap, so these are not an additive independent count.
- Bounded executable checks (Windows Job, 2 GiB memory limit, 15 s timeout, capped output,
  0 timeouts) under ignored `artifacts/jan/co/`:
  - Target case normalized with the frozen harness line-ending rule: Go and candidate both
    1,690 chars with SHA-256
    `2F4896DD93D118BA5220227D90DC59B3AC3359B50CED0010290EA38F6EA9995C`.
  - Reduced three-line probe: Go/candidate exit 0 with empty stdout; a2 reports `TS2589(1,60)`.
  - Genuine recursive branch regression: Go/a2/candidate all retain `TS2589(8,7)` and
    `TS2589(14,7)` plus the same surrounding diagnostics.
  - `keyof_cast` and `object_keys` probes match Go stdout exactly after the same normalization;
    candidate-only `TS2352` and `{}` fallback wording are gone.
  - j03-zod `same_key_loop` remains `TS2589(2,10)` for Go/a2/candidate. Existing growth/deep
    finite-chain gaps remain unchanged (a2 and candidate both exit 0 where Go reports TS2589
    or TS2322 at 999/1000); this fix does not claim to close those paths.

## Rejected alternatives

- **Lazy resolver only:** the first candidate changed only `ResolveConditionalTypeCore`.
  Built and run against the reduced probe and blind case, it produced `TS2589(1,60)` and the
  unchanged 14-diagnostic old case because `EvaluateConditionalBranch` still forced both
  branch getters. Rejected as incomplete; evidence retained in `artifacts/jan/co/runs/fix1/`.
- **Budget increases/resets:** raising or resetting Materialize/conditional budgets was not
  attempted; j03-zod already rejected that path for wrong spans, unstable behavior, and
  broader resource risk. Active same-key and depth guards are unchanged.
- **Global suppression lift or global overload reversal:** rejected to avoid duplicate or
  reordered diagnostics outside the two narrow boundaries above; the initializer change uses
  the existing deferred-body mechanism and overload reversal is limited to own methods merged
  across bundled-library interfaces.
- **Case-specific hardcoding/baseline edits:** not used; no gate, baseline, expected output, or
  existing test was weakened.

## Limits and follow-up gates

- This closes the five false `TS2589` reports and the remaining three end-of-case differences
  for the targeted case. It does not establish updated blind105/official949/R6 totals; those
  require the repository's full serial correctness gate in an authorized integration step.
- Direct Windows console capture preserves native CRLF differences; the frozen JSON harness
  normalizes line endings before raw stdout comparison. The normalized raw strings are exact.
- No performance claim is made; the change removes speculative recursive branch forcing and
  does not alter any numeric budget.
