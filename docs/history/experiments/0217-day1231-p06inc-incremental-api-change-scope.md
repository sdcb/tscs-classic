# Experiment 0217: day1231 p06-inc bounded API-change dependent recheck scope

- Date: 2026-12-31 (Asia/Shanghai), day1231 / p06-inc.
- Status: **Accepted candidate migrated into `p06-anchor`.** Source, test and record content
  were migrated from read-only `p06-inc`, renumbered from conflicting sibling 0212; targeted
  verification was rerun before the item commit and the combined gate is Experiment 0222.
  Original rejected attempts remain preserved below; no push, release, tag, deployment, version
  change, configuration change, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed main-tree oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Read-only reference
  material included the day11 gate evidence, the scopePatchD `g1` gate evidence, and the
  scope-audit-v2 records. Original sibling evidence is under `artifacts/night/inc/`, with inputs,
  cold baselines, warm outputs, logs, and final gate runs separated; independent a2 evidence
  is under `artifacts/night/a2/` (Experiment 0222).

## Product change

- Added `IncrementalApiChangeScope` as a bounded, syntax-level dependency projection for a
  single changed source module in an acyclic external-module component. The previous and next
  `StableExportSurface` projections must both build; changed export names are the added,
  removed, or signature-changed entries.
- An unreferenced changed export name rechecks only the changed module when its unselected
  imports still pass the existing link-only safe-surface check. A directly referenced changed
  export name rechecks the changed module plus that consumer when its public surface is
  unaffected and all remaining unselected imports still pass the existing link-only safe-surface check.
  Dependents of that stable-API consumer remain reused.
- The planner is fail-closed beyond this small scope. Re-export of a changed name, inferred or
  otherwise tainted exported API, type-query/import-type references, literal string export
  names, unresolved or malformed edges, declaration/JSON/global/generated participants,
  unsupported syntax, and cyclic or residual-cycle updates return to the existing conservative
  component or full-rebuild guard. The residual-cycle path itself remains unchanged and still
  requires a stable surface.
- `AreImportsSafeForLinkOnlyDependencies` now allows a statically matched checked target in the
  narrow checked set while retaining the old `StableExportSurface` requirement for every
  unselected link-only target. No telemetry, observer assertions, expected results, or existing
  tests were weakened.

## Verification

- Final targeted offline single-node Release test (`-m:1 -nr:false`, shared compilation and
  build servers disabled), filtering the local-reuse, session, dependency-plan, and JoinedB
  classes: **96/96 passed**, 0 failed, 0 skipped. `LocalReuse` contains **40/40** tests (four
  added), including unreferenced/direct API changes across four generations, stable consumer
  stop, inferred/re-export conservative fallback, unsafe unselected import fallback, exact
  pinned loaded-library sequence, cancellation, recovery, and zero shadow. TRX SHA-256
  `9457BF028C33D28D731E5CA03976092777FC16CF02B0EAFB1C06CB52D7904C86`.
- Serial observer local suite (`semantic-local-suite-r4`, 320 seeded steps): 7 scenarios,
  351 generations, **3,544/3,544** assertions passed, 0 failed. Report SHA-256
  `B96F81CA799C3D2B216F9F2BA20EF34AC1C2EA710350F1F79BA9925E5CC2D24E`.
- Real Vue probe on the frozen day11 vue-stripped input and a five-edit API-break/recovery
  sequence (`vue-probe-api-r2`; Core assembly SHA-256
  `973A803C3F4DBAEF50975869560BE5E85EE31FBFFF8B0B40189E1A45ECFE77CC`): baseline actual/cold
  callbacks **163/163**, diagnostics 40, shadow **0**; generations 1/2/5 (stable `cssVars`
  edits) used local reuse with actual callbacks **1/13/14**, cold **163**, shadow **0**,
  checked/reused source **1/123**, diagnostics 40; generations 3/4 (`makeMap` API break and
  restore) kept conservative fallback with actual callbacks **127/36/163 = 163**, cold
  **163**, shadow **0**, checked source **124**, diagnostics **57/40**. Every generation had
  `diag=True`, exact full-library and initial-library order (`lib=True`, `init=True`). Summary
  SHA-256 `398ACABFCE39ABF1287F42912770F84680E4F132632470DE96EBF5B134A72FE1`.
- Real Hono probe on the frozen r6 Hono input and five-edit sequence (`hono-probe-r2`):
  generations 0-5 actual callbacks `204, 63 (21/42), 32 (1/31), 12 (1/11), 203 (156/47), 203`;
  diagnostics `39, 39, 39, 39, 40, 39`; shadow **0** throughout; `diag=True`, `lib=True`,
  `init=True` throughout; checked/reused sources `0, 21/136, 1/156, 1/156, 156/1, 156/1`.
  Summary SHA-256 `BFE6EEBD5121008537F930C6334EAC1CBEDE56AADC26B572B32F6DD0B383EFA6`.
- The separate generic `observe` run `vue-api-break-recovery-r1` recorded 58/60 assertions;
  its two failures are the untouched generic invariant `candidateProjectCheckerEntries=127
  expected=124` for pinned declaration checkpoints (the known three-declaration delta), while
  the real Vue probe above confirms cold callback equality, exact library order, diagnostics,
  and shadow 0. The observer failure was retained without weakening it.
- Final Native AOT candidate: `runs/g2-final/publish/win-x64-aot-g2-final/tscs.exe`, **19,989,504
  B**, SHA-256 `C28874C0BFDC92585DCA9ACA7BA78AE0BAA51DD6EA98DCC796515543D64712C8`, reporting
  `Version 0.5.0` unchanged.
- Final r6 default check and emit completed without timeout (`workerExitCode=0`): Vue **33**,
  Hono **39**, routing-controllers **0**, ts-essentials **0** candidate diagnostics in both
  modes. Anchor summaries: check
  `2204E3EC1B4D0E5F47F7CCA17FF25C6819BAB2BCCF5191515B04A80E99A0123E`, emit
  `2338DC7D02EA282AA16779FFA9B9239FEA0EF7A56915AB50A933AA9D57129441`.
- Strict four-project check/emit comparison against read-only day11 `g0`:
  `allFourProjectsCheckAndEmitEquivalent=true`, all disk/artifact checks true, output SHA-256
  `4EB1DE05F1C892DF5A3BBC7A60CBD2DB9116870C545A381A639B8DBB9187E539`.
- Direct-Go emit audit: **922/922** byte-identical artifacts (**461** JS + **461** maps), 0
  missing, 0 extra, 0 changed from baseline, 0 regressions; audit SHA-256
  `94AD40669139D63406E683AB9BAC5CE5F94115F8FA545EE97B9540E5FAC89B2D`.

## Rejected or superseded attempts

- The first implementation propagated changed export names through re-export and inferred
  export chains. `semantic-local-suite-r1` failed five assertions, including the existing
  `local-reexport` conservative-fallback expectations and long-sequence counters. That broader
  propagation was rejected and tightened to the bounded non-reexport/stable-API scope above.
- `semantic-local-suite-r1` and `semantic-local-suite-r2` use only 28 seeded steps and cannot
  satisfy the suite's 300-step coverage gate. They are preserved as rejected/incomplete runs;
  the accepted 320-step runs are `r3` (pre-final-guard) and `r4` (final source).
- The first AOT attempt `runs/g1` failed with MSBuild `MSB1008` when an offline source path with
  whitespace was split by the gate wrapper; it produced no executable and was superseded by
  `runs/g1-r2` and then the final `runs/g2-final` after the last conservative guard.
- Early targeted fixtures using `String(value)` / `value.length` triggered the intended
  `LoadedLibraryClosureChanged` guard; the fixtures were adjusted to signature-only edits so
  the API-scope assertions isolate dependency selection. The intermediate run directories are
  retained unchanged.

## Remaining boundaries

- Vue/Hono public API changes reached through re-exports or inferred exported types still take
  the conservative component check (Vue `makeMap` break remains 124 checked / 163 callbacks);
  the new narrow path does not claim to solve transitive API propagation through barrels.
- Residual-cycle API changes remain on the existing conservative fallback, and a declaration
  or ambient/global boundary still forces full rebuild.
- No full xUnit, new performance sample, commit, push, release, tag, deployment, or version
  change was performed; this record makes no performance claim.
