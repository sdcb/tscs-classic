# Experiment 0223: p06-forin C9 index-type and Extract hardening

- Date: 2027-01-01 (Asia/Shanghai), p06-forin follow-up on the migrated Experiment 0219 candidate.
- Status: **Accepted incremental candidate migrated into `p06-anchor`.** Only the for2 delta
  with patch SHA-256 `A988A82D277B8FB7322EB8A9C630F320B93F07E65AEDEC3CB182F4C6F54EF503`
  was applied on top of 0219; original evidence under `artifacts/night/for2/` remains read-only,
  targeted verification was rerun before the item commit, and the combined gate is Experiment
  0231 (independent a3 evidence under `artifacts/night/a3/`).
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`, 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- No push, release, tag, version change, configuration change, deployment, network use, or
  performance claim was made.

## Counterexample audit

- Plain `--noLib`: fixed Go and the initial candidate both stop on the ten missing core-global
  TS2318 diagnostics; this setup does not exercise the `Extract` fallback. A controlled minimal
  `noLib` library declaring those ten core interfaces without `Extract` does exercise it.
  There, fixed Go reports `TS2318 Cannot find global type 'Extract'` plus TS2405 for the literal
  target; the initial 0219 candidate accepted the code (exit 0), while the pre-0219 logic
  rejected it. That is a confirmed new candidate regression, now fixed so the target check falls
  back to `string` and reports TS2405. The extra no-location TS2318 is a pre-existing global
  diagnostic gap in this checker and is retained as a documented boundary.
- Generic `function f<T>(x: T, k: keyof T) { for (k in x) {} }`: fixed Go and the initial
  candidate both accepted this direct `keyof T` target. The review's static TS2405 claim was not
  reproduced. Confirmed neighboring regressions were fixed: the initial candidate rejected a
  `string` target for generic RHS `T`, accepted `keyof T` for `T | undefined` and for
  `T extends { a: number } | undefined` (fixed Go rejects both), and accepted a numeric target for
  `T` (both reject).
- Additional measured regressions in the initial local Extract filter:
  - false TS2405 rejections for function and namespace RHS with `string` target, and for
    matching `keyof` targets on arrays, tuples, and namespaces;
  - false acceptance of `"length"` for arrays, `"0" | "1" | "length"` for tuples, and
    `"0"` for `{ 0: number }`;
  - missing TS2405 on primitive string/number RHS with narrow `"length"`/`"toString"` targets;
  - a concrete `keyof { 0: number }` target must remain numeric `0`, so `"0"` from a string-keyed
    source must be rejected.

## Product change

- `GetForInIndexTypeOrString` now mirrors pinned `checker.go getExtractStringType`: when the
  global `Extract` type alias exists, it instantiates that real alias with
  `[getIndexType(rightType), string]`; otherwise it returns `string`.
- `GetForInIndexType` mirrors `getIndexTypeEx` for the relevant type families: deferred generic
  index types, unions/intersections, primitive apparent global interfaces, arrays through
  `ResolveArrayKeyOf`, tuples via the apparent array keys plus tuple indices/length, object
  properties via numeric/string/symbol key preservation, namespaces via named exports, and
  callable/constructable types with no own properties as `never`. The initial custom
  `ExtractForInStringKeyType` filter was removed.
- The for-in RHS uses `RightHandSideType` unchanged unless it contains nullishness, matching
  Go's `getNonNullableTypeIfNeeded` for bare type parameters versus `T | undefined`.
- Because the shared relation dispatch handles target `keyof` before source-conditional default
  constraints, the for-in check applies Go's default/distributive conditional constraints locally.
  It also keeps the NonNullable substitution identity distinct for `keyof T` targets and compares
  concrete `keyof` targets against the matching index keys rather than the older partial tuple or
  namespace `ResolveKeyOf` view.
- Flow handling from 0219 (assigned true, assignment-reduced union flow even after TS2405) is
  unchanged. No hard-coded source locations, file names, or messages were added.

## Rejected intermediate stages

- The 0219 custom key filter is rejected for this hardening round because it caused the false
  accepts/rejects listed above; its outputs remain unchanged under `artifacts/night/forin/`.
- An intermediate build that instantiated global `Extract` without the local conditional-constraint
  fallback reported TS2405 for the generic `keyof T` positive case because the shared relation
  dispatched to `RelateKeyOfTarget` before source-conditional constraints.
- A second intermediate relying only on `GetDefaultConstraint()` accepted `T | undefined` and
  constrained nullable generic targets because this representation keeps `T`'s identity behind
  its non-null assertion marker; the local `IsForInKeyOfAssignableTo` identity check fixed it.

## Verification

- Offline single-node Release restore/build/test (`-m:1 -nr:false`, shared compilation disabled,
  local package cache only): **0 warnings / 0 errors**. Targeted related filter:
  **25/25** PASS (`runs/g1/test-for2-related/for2-related.trx`), including the new class **7/7**.
  No full xUnit suite was run.
- Final Native AOT `outputs/aot-g1/tscs.exe`: **19,970,048 B**, SHA-256
  `1B1246684B669D4C09017F2031CD330655DFA74A0F5E04985808D659423D4ED3`, `Version 0.5.0`.
- Fixed-Go/AOT probes (`comparisons/probes-audit.json`): **15/16** cases have exit and
  LF-normalized stdout exact (including frozen `for-in-keyof.ts`, generic, nullable, function,
  namespace, array, tuple, primitive, numeric-key, mapped, and union/intersection controls). The
  controlled minimal-lib/no-Extract case matches exit **2/2** and restores TS2405; fixed Go has
  the additional pre-existing TS2318 Extract diagnostic (2 vs 1 diagnostic lines).
- TypeNeg: **49/60** strict Go diagnostic-key matches, **60/60** candidate diagnostics identical
  to day11, **35/60** raw LF-normalized stdout exact; 0 added/removed.
- blind105: **74 pass / 15 fail / 16 skip**; raw stdout exact **81/89** executed non-skip
  (8 mismatches, 16 double-missing skips excluded, 0 one-sided); **105/105** projections
  identical to day11 and to the initial 0219 candidate; 0 added/removed diagnostics.
- official949: **754 pass / 65 fail / 130 skip**; raw stdout exact **819/819** executed non-skip
  (130 skips excluded, 0 mismatches, 0 one-sided); **949/949** projections identical to day11
  and to the initial 0219 candidate; 0 added/removed diagnostics.
- Real r6 default check and emit: Vue **31**, Hono **39**, routing-controllers **0**,
  ts-essentials **0**; candidate stdout/stderr check equals emit for every project. Versus the
  initial 0219 candidate, strict removed/added lines are **0/0**; versus day11, the only removals
  are the same two Vue `parser.ts` TS2405/TS2454 lines in check and emit, with **0** additions.
- Direct-Go emit artifacts: **922/922** byte-identical (**461** JS + **461** maps), 0 missing,
  0 extra, 0 changed; identical to both day11 and the initial 0219 candidate.

## Evidence map

- Initial snapshot and baselines: `artifacts/night/for2/baselines/initial/`,
  `artifacts/night/for2/baselines/go/`.
- Candidate outputs: `artifacts/night/for2/outputs/aot-g1/`.
- Runs and tests: `artifacts/night/for2/runs/g1/`, `artifacts/night/for2/runs/g2/`.
- Audits: `artifacts/night/for2/comparisons/probes-audit.json`, `type-neg-summary.json`,
  `blind105-vs-day11.json`, `blind105-vs-initial.json`, `official949-vs-day11.json`,
  `official949-vs-initial.json`, `r6-vs-day11.json`, `r6-vs-initial.json`.
- Incremental patch relative to the initial 0219 candidate: `artifacts/night/for2/for2-incremental.patch`.

## Remaining boundaries

- Vue retains **31** residual R6 diagnostics and Hono **39**; prior C1 work is not imported.
- The controlled missing-Extract environment still lacks the no-location TS2318 global diagnostic
  that fixed Go emits before its TS2405; the C9 false acceptance is fixed and the TS2405 matches.
- Other pre-existing checker relation/display differences (for example general `keyof` display
  ordering) are outside this local for-in delta. No performance claim is made.
