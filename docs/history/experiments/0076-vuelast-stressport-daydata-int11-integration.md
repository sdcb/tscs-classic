# Experiment 0076: int11 vueLast, stressPort and dayData integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting and adjacent baseline: `769c16b887f0c1efa364255ebcc0522584153292` (int10 final,
  Experiment 0069), full-gate evidence `artifacts/day/int10/runs/round-int10`; baseline AOT
  SHA-256 `E63C5CECBB30B6EB7648F8ABE1B8F7E266D9862B3075EE7C5B5CBF56429A7E70`.
- Fixed Go `../typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Migrated only three authorized inputs: vueLast, stressPort and dayData. Hono was not merged;
  its r6 diagnostic count remains 67.
- Status: **Accepted after one complete serial full gate**. No push, release, version change,
  deployment change, network access, cleanup, old-experiment rewrite or formal performance claim.

## Commits and documentation numbering

- `945cbee` migrates vueLast's `TsType.cs` relation/signature logic and five-Fact
  `ArrayWeakIntersectionRegressionTests.cs`. The test is byte-identical to the candidate; the
  `TsType.cs` logic matches the candidate while the misleading comment was corrected to say that
  property/array-element comparisons consume the direct marker, whereas signature relations
  explicitly re-enter the scoped target-intersection state.
- `59ea1ca` migrates all 23 stressPort source/tool/test files byte-identically to the read-only
  candidate (six Core files, ten test files, seven IncrementalObserver files including its
  README).
- `2e8f272` migrates and renumbers the historical records after this tree's existing
  0068 (memProbe) and 0069 (int10):
  - [Experiment 0070](0070-array-weak-intersection-relation.md) (superseded first vue round),
    [Experiment 0071](0071-vuefix-intersection-state-narrowing.md) (superseded counterexample
    round), [Experiment 0072](0072-signature-target-intersection-propagation.md) (accepted
    signature-propagation round). All three rounds and their positive/negative/rejected cases
    are retained.
  - [Experiment 0073](0073-stress1-semantic-incremental-real-fixtures.md) and
    [Experiment 0074](0074-stress2-checkpoint-origin-classification.md) preserve stress1/stress2
    instrumentation and guard review history.
  - [Experiment 0075](0075-day-evidence-cli-editor-warm-querycost.md) preserves dayData's formal
    CLI failures, editor/WarmLab measurement boundaries, and the rejected `queryCost`
    experiment, and appends post-memFix `warmMem` and `472914c` real-LSP `liveSkip`
    references.
  - `docs/developer-guide.md` and README now describe the classified checker counts and current
    fallback boundaries instead of the obsolete bundled-library `SemanticCheckEntryMismatch`
    attribution. Existing experiments were not rewritten.

## Directed and tooling validation

- vueLast relation/optional/Vue cohort: **23/23** including all five new Facts; stressPort
  related Core/LSP/Watch/cancellation/lifecycle/range-sync cohort: **113/113**.
- Both final-code 320-step observer suites passed with real checkpoint observation
  (`coldCheckerEntriesObservedGenerations` and `warmCheckerEntriesObservedGenerations` equal
  total generations in both suites):
  - semantic-existing: **6 scenarios / 345 generations / 3,477/3,477** assertions;
    cold total/project/bundled **3,812 / 3,812 / 0**, warm **2,797 / 2,797 / 0**;
    checked/skipped 2,814/1,015, 170 fallback generations.
  - semantic-local: **7 scenarios / 351 generations / 3,544/3,544** assertions;
    cold **4,526 / 4,507 / 19**, warm **1,900 / 1,881 / 19**; checked/skipped 1,898/2,626,
    102 fallback generations including 32 `LoadedLibraryClosureChanged`.
- Cancellation checkpoints remain exercised by the targeted cancellation/lifecycle/Watch/LSP
  tests; baseline and fallback telemetry now reports `observed=true`, and ambiguous or
  unaccounted checker callbacks still fail closed.

## Complete gate `round-int11` against int10

The single complete run exited **0**:

- serial full xUnit **4,317/4,317**, TRX SHA-256
  `7851FE9846E8E5C47AD442AC5627EB2E33AB481C9EB161267D2D73773CBC9798`;
  IncrementalTargeted **56/56**, TRX `875DEF70…60FE04`.
- AOT `publish/win-x64-aot-round-int11/tscs.exe`: SHA-256
  `1E93E44F428A917E98DEF4E06876691C9C1A3E959FB0A9D560A43EBA986F5158`,
  17,893,376 B, Version 0.4.0.
- frozen 105: 61 pass / 28 fail / 16 skip, 105/105 full projections identical to int10;
  official 949: 749 pass / 70 fail / 130 skip, 949/949 identical, 944 stdout exact Go.
- r6 check and emit: Vue **53→48** with exactly **5 removed / 0 added / 0 changed** in both
  variants, Hono **67→67**, routing-controllers **0→0**, ts-essentials **0→0**; direct-Go
  artifact audit **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/changed/
  regressed. The strict v2 diagnostic comparison exited 1 for the Vue removals and remains
  diagnostic-only; authoritative full-stdout v3 reports `noNewRegressions=true`,
  `allAnchorsClean=true`, `allInputsIdentical=true`, `allArtifactsIdentical=true`.
- TypeNeg: 45/60 Go-exact and 60/60 int10-exact, 0 added/removed; probes 9/9 + 3/3 + 6/6;
  LSP and Watch host smokes PASS; every independent audit gate is true.

## Follow-up evidence references

- Post-memFix same-machine `warmMem` report
  (`../tscs/artifacts/day/warmMem/report.md`): 100+3 post-GC heap reduced from
  56,663,155 B / 732,034 objects to 3,210,847 B / 19,612 objects; first-to-last working-set
  drift +56.2422→+9.2656 MiB. Its two-module fixture still reported `localReuseApplied=false`
  and `skipped=0` for all 1,034 checker lines, so no latency attribution is made.
- `472914c` real-LSP `liveSkip` evidence
  (`../tscs-day-liveskip-1230/artifacts/day/liveSkip/README.md`): 12 generations, 302/302
  assertions, 12/12 cold and Go parity; `localReuseApplied=true` on generations
  1/2/3/6/9 with `observed=true`, parse-error recovery fallback on generations 7/8
  (`GraphCaptureUnsupported`, then `SessionIneligible`), and 320-step local observer
  2,842/2,842. This is functional checker-skip evidence, not a speed claim.

Independent int11 evidence is under `artifacts/day/int11/{baseline,inputs,scripts,runs,observer}`
with input/output/baseline separation. The inherited 105/949 residuals above are unchanged;
Hono remains separately pending. Windows was exercised; Linux CI was not run.
