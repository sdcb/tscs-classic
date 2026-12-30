# Experiment 0071: narrow target-intersection weak-object relation semantics

Date: 2026-12-30 (Asia/Shanghai)

- Integration provenance: migrated read-only from `../tscs-day-vueday-1230` as Experiment 0071; second-round narrowing and counterexample corrections retained; superseded for signature propagation by Experiment 0072. Original sibling evidence paths below stay read-only references.
- Worktree / branch: `tscs-day-vueday-1230` on `day/vueday-1230`.
- Starting state: uncommitted Experiment 0070 on base `a84f457`, candidate AOT
  `440C3038…BC6E`. Pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **Superseded for signature propagation by Experiment 0072**; 0071's array,
  tuple, property and nested-array/property corrections remain valid.

## Counterexample verification

The independent review was tested with the pinned oracle, int7 baseline and the 0070 AOT
before editing:

- `string[] & { 0?: number }`: Go has no diagnostic, int7 accepted, 0070 AOT rejected
  TS2322. Confirmed new regression from the helper's synthetic array numeric-property
  branch; ordinary arrays have a numeric index signature, not a concrete `"0"` property.
- `[undefined] & { 0?: number }`: Go has no diagnostic, int7 accepted, 0070 AOT rejected
  TS2322. Confirmed new regression: the helper compared against the raw optional target
  type without non-exact optional-property `undefined`.
- `Other[]` to `Weak[] & { extra?: boolean }` and `{ p: Other }` to
  `{ p: Weak } & { extra?: boolean }`: Go rejects both with weak-property failures; 0070
  accepted both, and int7 rejected the array case. Confirmed target-intersection state was
  leaking into nested element/property comparisons.
- `string[] & { toString?: number }`: Go, int7 and the 0070 AOT all reject TS2322; the
  predicted acceptance did not reproduce on the candidate. The fixed candidate keeps the
  rejection and adds it to negative coverage.

## Fix

- Replace the propagated `t_targetIntersectionRelationDepth` counter in `TsType.cs` with a
  direct target-intersection member marker that is consumed by the immediate relation call
  and cleared before nested properties, elements, or signatures are compared.
- Keep the array/tuple weak-object helper only for a direct weak object constituent,
  remove the synthetic `ArrayType` numeric-property branch, and apply the same optional
  property `undefined` view used by ordinary property relations.
- Preserve the 0070 array/tuple positives (`hasOnce?`, `length?`, `push?`) and add review
  counterexamples plus nested propagation negative Facts in
  `ArrayWeakIntersectionRegressionTests.cs` (now 4 Facts).

## Verification

- Go/tscs probe evidence: `artifacts/day/vueFix/inputs/` and `outputs/`, with int7/0070
  baselines retained under `artifacts/day/vueFix/baseline/`.
- Targeted xUnit: **44/44** array-weak/optional/Vue cohort and **47/47** relation cohort.
- Complete smoke filter (`SemanticBundleAndSmokeTests` + byte-identical compilation smoke):
  **6/6**.
- New AOT: SHA-256 `5F32350BEFFB08EABFCDB0635D05842E1FB0125D438476E862559C9A02801BEF`,
  17,884,672 bytes, Version 0.4.0.
- r6 check rerun: Vue **48**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
  Vue keeps the 5 expected removals from int7 with 0 new/changed diagnostics.
- Old Vue positive/negative probes (`array-intersection`, `renderer-flow`,
  `weak-intersection-controls`, `weak-array`) retain prior outcomes.

## Remaining boundary

The pre-existing direct intersection `Other` to `Weak & { extra?: boolean }` still differs
from Go (Go TS2559; int7 and this fix accept); it predates 0070 and was not broadened into
this correction. Fresh tuple-literal contextual normalization also remains separate. No
commit, push, network, cleanup, full xUnit, emit rerun or performance claim was made.
