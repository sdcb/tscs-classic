# Experiment 0098: joinedA incD + leafB combination candidate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5

- Status: **Accepted combined design; integrated as part of `a43da6f`.** This is the night5 renumbering of read-only source stressA Experiment 0083. The final migrated code carries incD ambient/augmentation protections, leafB current-generation library attribution, residual-cycle local reuse, and joinedB's full library-sequence guard.
- Source provenance: read-only `../n31-stressA/docs/history/experiments/0083-joinedA-incD-leafB-combination.md` and `../n31-stressA/artifacts/night/` evidence; cross-reference to superseded Experiment 0080 updated to this tree's Experiment 0097. Source input references to incA 0079–0082 remain historical read-only provenance.
- Night5 merge/integration: 8 Core files and 2 existing test files match read-only `../n31-stressA` worktree byte-for-byte; new `SemanticIncrementalJoinedBRegressionTests.cs` and `SemanticIncrementalStressAProbeTests.cs` are byte-identical. `ProjectSnapshot.cs` was manually merged per joinedC migration notes: all hostD `applyCommandLine` fields/overloads/forwarding and both `ProjectLoader.Load(projectInputPath, applyCommandLine)` calls are preserved while `CaptureIncrementalGraph` gains pinned-global eligibility, `Compiler.CaptureProjectGraph`, source reference-library directive rejection, `ReplayMissingQueries`, `referenceTypeEdges`, and the combined constructor arguments (`captureMode, applyCommandLine, graphOnlyCapture: true`). Formal Watch.Core/CLI, README and developer-guide Watch contract remain intact; developer-guide semantic sections updated and its Experiment 0083 reference renumbered to 0098.
- Night5 verification: offline single-node Release solution build 0 warnings / 0 errors (Watch.Core and standalone Watch also compile); targeted joinedB semantic/local/probe cohort **88/88**, hostD Watch/CLI/Harness regression **36/36**; joinedC real acceptance Hono 6/6 + Vue 2/2 with cold/warm diagnostics, full library order and real Checker callbacks exact; 42-input deepCI Go matrix unaffected. Combined gate recorded in Experiment 0100.
- Boundaries retained from source record below; no project-name special case and no formal performance claim.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai; night1231 joinedA)

- Worktree / branch: `n31-stressA` on `night/n31-stressA`, starting HEAD
  `9e032c3e547948f8b0c65ef8a324b553076e8e4c` plus the previously replayed leafA
  Experiment 0080 prototype and nine StressA adversarial probe Facts.
- Fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only inputs: `../n31-incA` cumulative incD (`0079`, incB `0080`, incC `0081`,
  incD `0082`) and `../n31-leafA` leafB (`0080`, `0081`). Prior evidence under
  `artifacts/night/stressA/` and the original leafA `0080` record were not modified.
- Independent evidence root: `artifacts/night/joinedA/`, with project copies and normalized
  sequence inputs under `inputs/` and separated cold baselines / warm outputs under each
  `observations/<name>/{inputs,baselines,outputs}/`.
- No network, subagent, cross-thread message, goal, cleanup, old-evidence rewrite, commit,
  push, release, version, deployment, project-name special case, full xUnit, or performance
  claim.

## Merge boundary

The combination is based on leafB for the experimental local-reuse and current-library
attribution paths, then ports incC/incD protection without replacing leafB files wholesale.
All 11 prior leafA replay files plus the nine StressA probes were preserved as inputs; the
StressA probe file remains byte-identical at SHA-256
`DC358D043D4DF012BEE55770645EAA6F09B19E57A5E0B0189447DFFC473E1340`.

| File | Merge source | Final SHA-256 / boundary |
| --- | --- | --- |
| `Compilation/ModuleGraph.cs` | incD | `3A360481…D07021C` — external-module augmentation edges (incB) plus non-relative static references inside nested ambient module blocks and relative filter (incC) |
| `Compilation/Compilation.cs` | leafB | `AA7488AF…83FC55` — leafB per-module/query library attribution fields and scoring; no prior-library preloading; incB snapshot-only augmentation capture retained |
| `Semantic/BundledLibraryLoader.cs` | leafB | `6814B4A1…D0BD231` — current-generation query candidates, per-module query records and loaded-file dependencies; `EnsureFilesLoaded` removed |
| `Session/IncrementalDependencyPlan.cs` | incD | `5A24F3DB…314A68` — incC/incD pinned project-dependency closure, guarded ambient/global augmenter selection and `GlobalScope` invalidation on closure edits |
| `Session/IncrementalLocalReuse.cs` | leafB | `99A88371…62ED8B` — residual-cycle and classic local reuse unchanged |
| `Session/SnapshotObservation.cs` | incD | `32F1A199…494A0C` — `module-augmentation` classification plus `HasGlobalAugmentation` / `HasUnresolvedModuleAugmentation` flags |
| `Session/ProjectSnapshot.cs` | incD + leafB | `A09CEC4E…00ADF1` — identical shared baseline in both siblings, unchanged by the combination |
| `Session/IncrementalSemanticSession.cs` | leafB + incC/incD port | `8814274D…6959549` — see combined-only protection below |
| `tests/SemanticIncrementalSessionTests.cs` | incD | `745618D6…627B06` — incB/incC/incD Facts form a strict superset of leafB Session tests |
| `tests/SemanticIncrementalLocalReuseTests.cs` | leafB | `ABAFD00D…48CA8C4` — current-library attribution, shrink/overlap and incB residual augmentation Facts |
| `tests/SemanticIncrementalStressAProbeTests.cs` | preserved StressA probes | `DC358D04…73E1340` — nine adversarial Facts unchanged |

`IncrementalSemanticSession.cs` keeps leafB's `LoadedLibraryAttribution` reconstruction,
current-sequence shrink guard and experimental local reuse, while adding incC/incD:

1. compute `pinnedProjectDependencyPaths` through
   `IncrementalPinnedGlobalClosure.CollectProjectDependencyClosure`;
2. keep components containing those paths active on ordinary incremental plans;
3. allow resolved pinned-declaration edges/import-types to project source modules now that the
   closure guard keeps them active; and
4. **combined-only local-reuse protection**: when pinned mode also applies experimental local
   reuse, union the entire `pinnedProjectDependencyComponents` set back into both `activePaths`
   and `compilationPaths`. This prevents residual-cycle local reuse from skipping an ambient
   re-export target or guarded augmenter dependency that incC/incD proved must stay live.
   It is a general surface rule and does not name any project.

The old leafA `0080` record's prior-library preload claim is superseded by leafB's attribution;
the `0080` document and all old `artifacts/night/stressA/` evidence remain historical and
untouched. The earlier invalid relative-specifier `declare module` fixture in StressA remains
rejected evidence (`TS2439`); all ambient-reexport proofs here use legal `paths` mappings.

## Verification

All builds/tests were offline and single-node (`-m:1 -nr:false` or `--no-build`).

- Release build: **0 warnings / 0 errors**.
- Targeted xUnit cohort (`SemanticIncrementalLocalReuseTests`, `SemanticIncrementalSessionTests`,
  `IncrementalDependencyPlanTests`): **78/78** passed; TRX
  `artifacts/night/joinedA/observations/targeted-tests/joinedA-targeted.trx` SHA-256
  `B438A3E176C5D8238204E6588354D262E49C8E94EDD970E1396AE6AE9A493524`.
- Prior StressA probes: **9/9** passed (both nested ambient diagnostics, default
  `LoadedLibraryClosureChanged` control, residual-cycle library shrink, empty global augmentation,
  comment-reference boundary, re-export/primitive sequence, expando guard and default library
  reduction); TRX `artifacts/night/joinedA/observations/xunit-probes/joinedA-probes.trx` SHA-256
  `573F78B3FB154A3A1FBC707910360AA86D104E8F3F59D2DEC13347C10F95BF6C`.

### Counterexamples and library shrink

| Scenario | Result | Gen 1 key evidence |
| --- | --- | --- |
| incB augmentation without explicit import | **20/20** | `Incremental`, checked 3 / skipped 1, TS2666 preserved cold/warm |
| incC nested ambient re-export leaf edit | **20/20** | `Incremental`, checked 2 / skipped 2, diagnostics 0/0 |
| incC nested ambient re-export target type change | **20/20** | `FullRebuild/GlobalScope`, checked 4 / skipped 0, TS2322 cold/warm |
| incD ambient + source augmentation combo | **20/20** | `FullRebuild/GlobalScope`, checked 6 / skipped 0, TS2322 cold/warm |
| incD combo + unrelated cycle + residual local reuse | **20/20** | `Incremental`, `localReuseApplied=true`, checked 4 / skipped 4, guarded ambient closure stayed active, diagnostics 0/0 |
| Library shrink (`semantic-local`) | **30/30** | loaded libraries **8 → 8 → 0**, active bundled entries **8 → 0 → 0**, checked **5 → 3 → 3**, local reuse gen1/gen2, diagnostics 0/0/0 |

Evidence: `observations/counter-incB-augmentation-no-import/`,
`counter-incC-ambient-reexport-{leaf-edit,type-change}/`,
`counter-incD-augmentation-ambient-combo/`, `incD-combo-cycle-local-reuse/` and
`library-shrink/` (`library-shrink` summary SHA-256 `5722DD9E…9CEFFFE`).

### Real Hono 6-generation runs

`observations/hono-6gen-local-reuse/` (summary SHA-256 `AE2E5ACA…785C425`): **6/6 generations,
60/60 assertions**, exact cold/warm diagnostics and full loaded-library closure, 0 fallbacks:

| Gen | Edit | Decision | Checked / skipped | Project / active bundled entries | Loaded libraries | Local reuse | Diagnostics |
| ---: | --- | --- | --- | --- | ---: | --- | ---: |
| 0 | baseline | Baseline | 266 / 0 | 157 / 47 | 47 | false | 60 |
| 1 | cyclic leaf `helper/accepts/index.ts` | Incremental | 21 / 245 | 21 / 42 | 47 | true | 60 |
| 2 | independent `utils/filepath.ts` | Incremental | 1 / 265 | 1 / 31 | 47 | true | 60 |
| 3 | stable boolean body `utils/color.ts` | Incremental | 1 / 265 | 1 / 11 | 47 | true | 60 |
| 4 | break return type to `string` | Incremental | 156 / 110 | 156 / 47 | 47 | false | 61 |
| 5 | restore `boolean` return | Incremental | 156 / 110 | 156 / 47 | 47 | false | 60 |

`observations/hono-6gen-pinned-recovery/` (summary SHA-256 `D0AC57B6…ED2995D`): **6/6
generations, 60/60 assertions**, 0 failed:

| Gen | Edit | Decision / fallback | Checked / skipped | Project / bundled entries | Diagnostics |
| ---: | --- | --- | --- | --- | ---: |
| 0 | baseline | Baseline | 266 / 0 | 157 / 47 | 60 |
| 1 | cyclic leaf `request/constants.ts` | Incremental | 156 / 110 | 156 / 47 | 60 |
| 2 | pinned declaration closure edit | FullRebuild / PlannerFullRebuild | 266 / 0 | 157 / 47 | 60 |
| 3 | parse failure | FullRebuild / GraphCaptureUnsupported`parse-errors` | 266 / 0 | 156 / 11 | 6 |
| 4 | parse recovery | FullRebuild / SessionIneligible`parse-errors` | 266 / 0 | 157 / 47 | 60 |
| 5 | post-recovery leaf edit | Incremental | 156 / 110 | 156 / 47 | 60 |

### Default observer and both 320-step suites

- Default syntax observer (`validate --long-steps 14`, seed 20261230): **7 scenarios / 37
  generations / 369/369 assertions**; summary SHA-256 `92E52EFF…7922DA`.
- Semantic 320-step suite: **6 scenarios / 345 generations / 3,477/3,477 assertions**;
  skipped **1,015**, checked **2,814**, fallback generations **170**
  (`GraphCaptureUnsupported:68, PlannerFullRebuild:34, SessionIneligible:68`); summary
  SHA-256 `6D82BC48…3CFA946`.
- Semantic-local 320-step suite: **7 scenarios / 351 generations / 3,544/3,544 assertions**;
  skipped **2,626**, checked **1,898**, fallback generations **102**
  (`GraphCaptureUnsupported:35, LoadedLibraryClosureChanged:32, SessionIneligible:35`); summary
  SHA-256 `6C7CA6DF…5A400B75`.

### Real Vue two-generation coverage

`observations/vue-real-edit-2gen/` uses the main-tree r6 Vue project and one legal body edit in
`packages/shared/src/makeMap.ts`: **2/2 generations, 20/20 assertions**, exact cold/warm
diagnostics:

| Gen | Decision | Checked / skipped | Project / bundled entries | Loaded libraries | Diagnostics | Reason |
| ---: | --- | --- | --- | ---: | ---: | --- |
| 0 | Baseline | 259 / 0 | 127 / 36 | 36 | 48 | ineligible: `unresolved-or-dynamic-edge` |
| 1 | FullRebuild | 259 / 0 | 127 / 36 | 36 | 48 | `SessionIneligible / unresolved-or-dynamic-edge` |

Vue therefore has measured two-generation cold/warm correctness coverage but no incremental
skip claim; its conservative eligibility fallback reason is recorded explicitly. Summary
SHA-256 `5D2D4969…AFEF69F`.

## Remaining boundaries

- Hono keeps its 60 pre-existing residual diagnostics and cyclic 156-module source component;
  the local-reuse runs demonstrate checker skipping and current-library attribution, not speed.
- Vue remains ineligible at `unresolved-or-dynamic-edge`; routing-controllers/ts-essentials
  boundaries were not expanded.
- Changing a cyclic member, a complex export surface, guarded ambient/augmentation dependency,
  or shrinking library closure while skipped modules still carry bundled-library queries stays
  fail-closed. Diagnostics-only sessions do not model runtime side effects.
- No full xUnit, AOT, LSP/Watch host gate, or formal performance claim was run. Old
`artifacts/night/stressA/` evidence, rejected invalid fixtures, and prior Experiment `0080`
remain untouched for provenance.
