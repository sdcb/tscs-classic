# Experiment 0070: array and weak optional-object intersection relation

Date: 2026-12-30 (Asia/Shanghai)

- Integration provenance: migrated read-only from `../tscs-day-vueday-1230` as Experiment 0070; first-round array/weak-intersection relation record retained with its rejected experiment; product change and corrected signature-propagation comment integrated in int11 as `945cbee`, with this round superseded by Experiment 0071. Original sibling evidence paths below stay read-only references.
- Worktree / branch: `tscs-day-vueday-1230` on `day/vueday-1230`.
- Starting base: `a84f4578ccbd8c7aa1e78b6eda7049d4c8c6bfb9`. Fixed Go
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: Vue r6 false positives only, independent of the real1 flat/this inference
  work. No commit, push, release, version, deployment, network, cleanup or full xUnit.
- Status: **Superseded for final acceptance by Experiment 0071** (initial acceptance
  corrected after review counterexamples; the 0070 AOT evidence remains preserved).

## Root cause

Vue's `VNode.dynamicChildren` is `(VNode[] & { hasOnce?: boolean }) | null`. A weak
object target has only optional properties and no index or call/construct signatures.
For a direct assignment, Go rejects `VNode[]` to `{ hasOnce?: boolean }` with TS2559
because the array has apparent properties but no common property. Inside a target
intersection, however, Go's `unionOrIntersectionRelatedTo` sets `IntersectionStateTarget`,
which suppresses that common-property gate; `propertiesRelatedTo` then accepts a missing
optional property while still checking overlapping array members such as `length` and
`push`.

tscs already guarded `TryCheckWeakTypeFailure` while relating a target-intersection
member, but its `ArrayType`/`TupleType` relation branches only consulted
`IsArrayLikeTargetAssignableTo`. A weak target without an array-like marker returned
false from that helper, so the relation fell through to a mismatch. This produced the
five Vue r6 diagnostics at `componentRenderUtils.ts(308,9)`, `renderer.ts(420,9)`,
`renderer.ts(422,7)`, and `vnode.ts(273,19/20)`. The `renderer.ts` TS18047 is downstream:
the failed assignment removed flow narrowing from the preceding truthy guard.

## Change

- `src/TypeScriptCS.Core/Semantic/TsType.cs`: in target-intersection context only, relate
  array and tuple apparent members to weak optional object targets. Missing optional
  properties are accepted; overlapping members (`length`, numeric keys, resolved
  array/tuple members such as `push`) still require assignability. Direct weak-target
  assignments keep their existing weak-common-property behavior.
- `tests/TypeScriptCS.Tests/ArrayWeakIntersectionRegressionTests.cs`: three Facts cover
  array/readonly-array/tuple positive intersections, the renderer-style assignment and
  following non-null use, and negative incompatible `push`/`length`, missing required,
  and direct weak assignments.
- Provenance comment cites pinned typescript-go `internal/checker/relater.go`
  `isRelatedTo`, `unionOrIntersectionRelatedTo`, and `propertiesRelatedTo`.

## Rejected experiment

Applying the weak-object helper without restricting it to target-intersection context
made `declare const a: V[]; const w: { hasOnce?: boolean } = a` pass, contradicting Go
TS2559 and weakening the weak-type check. The negative probes in
`artifacts/day/vueDay/inputs/probes/weak-array/` and `weak-intersection-controls/`
caught this; the helper was restricted with `t_targetIntersectionRelationDepth > 0`.

The frozen 105 wrapper `run-blind-13x6.ps1`/`eng/conformance.ps1` also refused the dirty
uncommitted worktree as required. That rejection is retained at
`artifacts/day/vueDay/runs/round-v1/blind-13x6/`; without committing, the same pinned
runner SHA `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F` was invoked
directly with the same manifest, lock, upstream, oracle and candidate, then audited
against int7 per case.

## Verification

- Minimal Go/tscs probes: `array-intersection` and `renderer-flow` both exit 0;
  `weak-intersection-controls` keeps four diagnostics (incompatible `push`, incompatible
  `length`, missing required property, direct weak target); `weak-array` still rejects
  the direct weak target.
- Offline single-node Release solution build: 0 warnings / 0 errors.
- Targeted xUnit: **43/43** array-weak/optional/Vue relation cohort and **47/47** targeted
  relation cohort; new Fact file 3/3.
- AOT candidate: `440C3038B6E6B941A0DA1658FC7D7B9B3BB2696E91E09279362F4ED66C95BC6E`,
  17,884,160 bytes, `Version 0.4.0`.
- Frozen 105 (direct pinned runner + original per-case audit): **105/105** candidate,
  oracle and status projections identical to int7; 61 pass / 28 fail / 16 skip; 84/105
  candidate stdout exact matches oracle.
- r6 check and emit: Vue **53 → 48** (0 added, 0 changed, 5 removed), Hono **67 → 67**,
  routing-controllers **0 → 0**, ts-essentials **0 → 0**; full-stdout comparison
  `noNewRegressions=true` with clean anchors and identical inputs.
- Direct-Go r6 artifact audit: **922/922** artifacts byte-identical (461 JS + 461 maps),
  0 missing/extra/changed/regressed vs int7.

## Evidence

- Index: `artifacts/day/vueDay/README.md`.
- Inputs/probes: `artifacts/day/vueDay/inputs/probes/`.
- Baseline pins: `artifacts/day/vueDay/baseline/reference-pins.md`.
- Build/test logs: `artifacts/day/vueDay/outputs/` and
  `artifacts/day/vueDay/runs/round-v1/`.
- r6 comparison and audit:
  `runs/round-v1/comparisons/r6-check-emit-vs-int7-v3-full.json`,
  `runs/round-v1/audits/r6-artifacts-direct-go-v2.json`.
- Frozen 105 direct run and audit: `runs/round-v1/blind-13x6-direct/`,
  `runs/round-v1/audits/blind105-per-case-audit-v2.json`.

## Boundaries

Only the targeted cohorts, frozen 105 and r6 gates were rerun. Official 949, typeNeg,
HostSmokes and full xUnit were outside this task's gate scope. No product behavior beyond
target-intersection array/tuple-to-weak-object relation was changed; no performance claim,
commit, push, network, cleanup or old-evidence modification was made.
