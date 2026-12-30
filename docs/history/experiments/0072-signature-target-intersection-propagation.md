# Experiment 0072: propagate target-intersection state through signature relations

Date: 2026-12-30 (Asia/Shanghai)

- Integration provenance: migrated read-only from `../tscs-day-vueday-1230` as Experiment 0072; final vueLast signature-propagation record; integrated in `945cbee` with the comment in `TsType.cs` corrected to describe signature-state re-entry accurately. Original sibling evidence paths below stay read-only references.
- Worktree / branch: `tscs-day-vueday-1230` on `day/vueday-1230`.
- Starting state: uncommitted Experiment 0071, AOT `5F32350B…801BEF`. Pinned Go
  `89d5d5b` and oracle `28FF1FEF…0936E5`.
- Status: **Accepted corrective follow-up**, supersedes 0071's narrow clearing of
  signature target-intersection state.

## Verified regression

Pinned Go, int7 and vueFix were run on `signature-propagation`: Go and int7 accept
`(() => Weak) & { extra?: boolean } = (() => Other)`; vueFix rejects the return type.
The same three-way check confirmed vueFix also over-rejects nested function returns,
construct signatures, contravariant parameter propagation, and callable/constructable
interface targets. `parameterFromOther` remains TS2322 as Go requires.

Go propagates `IntersectionStateTarget` through call/construct signature relations while
its outer intersection property pass only rechecks properties. vueFix's local member
marker was therefore cleared too early for signatures, while it correctly prevented
property and array-element leakage.

## Fix

- Add a thread-local signature-propagation scope in `TsType.cs`. The normal direct member
  marker is still consumed once, but direct function/constructor comparisons and
  object call/construct signature comparisons keep target-intersection state active for
  their parameter and return relations.
- Ordinary property and array-element comparisons remain outside that scope, preserving
  the 0070/0071 fixes for `Other[]` and nested `{ p: Other }` cases.
- Extend `ArrayWeakIntersectionRegressionTests` to 5 Facts, covering function return,
  nested function return, constructor return, contravariant parameter acceptance and
  rejection, plus callable/constructable object targets.

## Verification

- Targeted: 45/45 array/weak/Vue cohort and 47/47 relation cohort.
- Complete smoke filter: 6/6.
- r6 check: Vue 48 / Hono 67 / routing-controllers 0 / ts-essentials 0; prior Vue
  removals preserved with 0 new diagnostics.
- Fixed AOT: SHA-256
  `09A12359D639A821F20717F852D4A35774F7B9EC24556162B6DDECB4A916BCB7`,
  Version 0.4.0.
- Evidence: `artifacts/day/vueLast/` with `inputs/`, `baseline/`, `outputs/` and
  `runs/round-vueLast/`.

No commit, push, network, cleanup, full xUnit, emit rerun or performance claim was made.
