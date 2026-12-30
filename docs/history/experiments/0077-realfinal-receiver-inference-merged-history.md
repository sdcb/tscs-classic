# Experiment 0077: realFinal receiver inference — merged four-round history

Date: 2026-12-30 (Asia/Shanghai)

- Source: read-only `../tscs-day-real1-1230` uncommitted realFinal candidate, originally based
  on `7f31281` (int6 Work in progress base); fixed Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF…0936E5`.
- This single record intentionally merges the provenance and failure/fix history of the four
  sibling experiments 0062–0065 rather than copying their conflicting numbers into this tree.
  Original historical records and evidence under `../tscs-day-real1-1230/docs/history/` and
  `artifacts/day/{real1,real2,real3,realFinal}/` remain read-only and are not rewritten.
- Product integration in this tree is commit `e0b0401`: five Core files migrate the cumulative
  realFinal behavior; `FlatReceiverInferenceRegressionTests.cs` and
  `ExplicitThisReceiverInferenceRegressionTests.cs` are byte-identical to the read-only
  candidate (11 Facts total). Four source files are byte-identical; `Checker.cs` is a clean
  three-way merge against sibling base `7f31281`, preserving int9/int11 cancellation,
  classification and local-reuse changes.

## Mechanism and accepted result

The Hono cluster is generic `Array.prototype.flat` receiver inference:
`flat<A, D extends number = 1>(this: A, depth?: D): FlatArray<A, D>[]`. The cumulative patch
infers method type parameters from the implicit receiver before ordinary arguments, preserves
`thisParameter` through declared-default/contextual signature reconstruction, infers array
element types through the apparent `ReadonlyArray<T>` source shape, simplifies concrete
indexed-access depth arguments before recursive alias construction, and refreshes bound
priority when a higher-priority receiver candidate replaces an existing binding.

The sibling realFinal evidence records r6 check/emit **Vue 53, Hono 60,
routing-controllers 0, ts-essentials 0**, with Hono 67→60: exactly the seven flat-receiver
diagnostics removed, 0 added/0 changed, direct-Go artifacts 922/922, frozen 105 61/28/16
identical, and LSP/Watch smokes PASS. This tree reruns the complete combined gate independently
against int11 in Experiment 0078; the final expected comparison is Vue 48 unchanged and Hono
67→60 with exactly 7 removals and no added or changed diagnostics.

## Failed and superseded revision summary

1. **real1 initial** (candidate AOT `31198F3D…1ACEE`): introduced receiver inference and
   recursive FlatArray simplification; Hono 67→60. Independent review found an explicit-`this`
   merge regression: for `m.f(x)` with `x: string | number`, real1 returned TS2345
   `string | number` vs `string` while Go and int5 were clean because the receiver candidate
   was written directly instead of merged with ordinary argument candidates. Four flat-receiver
   Facts and the failing probe evidence were retained.
2. **real2 explicit-this repair** (AOT `D0739259…1BA5A`): separated receiver and ordinary
   argument candidates and merged them by inference priority; the explicit-`this` regression
   became clean and the Hono seven removals remained. This revision was then superseded after
   over-generalizing re-inference to every prior identity: the ordinary generic counterexample
   `f(literal, wide)` widened to `string` and produced TS2322 where Go/int5 were clean.
3. **real3 priority-scope repair** (AOT `183F875B…CFC14`): limited re-inference/merging to
   receiver-inferred identities and restored ordinary generic priority behavior; the ordinary
   counterexample was fixed. Independent review then found a receiver-priority refresh
   regression: for `m.f("b", "u")`, real3 exited 0 while Go and real2 reported TS2345 at
   `(7,5)`, because `_boundPriorities` retained a stale first priority after a higher-priority
   binding replaced the mapping.
4. **realFinal bound-priority refresh** (AOT `8A6C3E6C…48106`): writes the new priority to
   `_boundPriorities` on higher-priority replacement, restoring the Go/real2 TS2345 result
   while keeping compatible calls clean and preserving all prior explicit-`this`, ordinary
   generic and Hono outcomes. This is the revision integrated in `e0b0401`.

The rejected probes and historical boundaries also remain recorded in the read-only sibling:
`VNode[] & { hasOnce?: boolean }` weak-intersection cluster (later addressed separately by
vueLast Experiment 0072), JWT conditional destructuring, `flat-stages`, alias-display
differences, `BadReceiver` TS2684, and the pre-existing `priority-merge-negative` wording
boundary. None was expanded into this final integration.

## Evidence paths

- Sibling historical records:
  `../tscs-day-real1-1230/docs/history/experiments/0062-real1-flat-receiver-inference.md`,
  `0063-real2-explicit-this-candidate-merge.md`,
  `0064-real3-inference-priority-scope.md`,
  `0065-realfinal-bound-priority-refresh.md`.
- Pre-fix/failed and repaired audits: sibling
  `artifacts/day/real1/`, `artifacts/day/real2/`, `artifacts/day/real3/`, and
  `artifacts/day/realFinal/{inputs,baseline,outputs,audits,comparisons,smokes}/`.
- This tree's migration hashes, targeted test, full gate and final comparison evidence:
  `artifacts/day/int12/`.

No source was developed beyond this single authorized candidate; no test was weakened, no
existing experiment was modified, and no formal performance claim is made.
