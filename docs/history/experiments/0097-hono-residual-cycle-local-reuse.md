# Experiment 0097: Hono residual-cycle local reuse

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5

- Status: **Accepted historical leafA prototype — retained provenance; superseded by joinedB Experiments 0098/0099.** This is the night5 renumbering of read-only source leafA Experiment 0080 (preserved in `../n31-stressA/docs/history/experiments/0080-hono-residual-cycle-local-reuse.md`). The later leafB attribution (Experiment 0098) replaces the old `BundledLibraryLoader.EnsureFilesLoaded` prior-library preload described below; final integrated code uses current-generation per-module/query attribution with no old-library preloading.
- Source provenance: read-only `../n31-leafA/artifacts/night/leafA/` and stressA replay history; not modified.
- Night5 integration context: final Core files migrated from `../n31-stressA` at `a43da6f` include residual-cycle local reuse, pinned declaration closure protections and the joinedB library-sequence guard. Formal hostD `TypeScriptCS.Watch.Core`/CLI watch and the night4 developer-guide text are preserved.
- Independent night5 verification of the combined final implementation: targeted semantic/local/joinedB cohort **88/88**; joinedC real acceptance Hono **6/6** generations (53 diagnostics each except breaking-export gen 4 = 54, cold/warm exact, full 47-library order exact, real checker callbacks 204/63/32/12/203/203), Vue **2/2** generations (42 diagnostics, 36-library order exact, real callbacks 163, conservative `SessionIneligible/unresolved-or-dynamic-edge` retained), library-order **20/20**, Map-shrink **30/30**, default validate 7/37/369, semantic 320 suite 6/345/3,477, semantic-local 320 suite 7/351/3,544. Combined gate recorded in Experiment 0100.
- Boundaries: the source record's old preload design and 60-diagnostic counts are historical; final residuals are Vue 42 / Hono 53. No formal performance claim.

## Retained source record (read-only provenance)

Date: 2026-12-30/31 (Asia/Shanghai; night1231 leafA)

- Worktree / branch: `n31-leafA` on `night/n31-leafA`, starting HEAD
  `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only shared input: `../n31-incA/artifacts/night/incA/inputs/hono-r6/work` (copied to
  `artifacts/night/leafA/inputs/hono-r6/work`); edit sequence
  `artifacts/night/leafA/inputs/sequences/hono-cyclic-local-reuse.json` SHA-256
  `DFF496C6C14B3E5522AD618D3DAB3467C35CA5B93E14EF3158DDABE77A3DF06D`.
- No network, push, release, version, deployment, cleanup, full xUnit, performance claim, or
  project-name special case. Evidence separates inputs, cold baselines and warm outputs.

## Replay boundary

The starting tree and `../n31-incA` both pointed at `9e032c3`. Only the sibling's 5 Core files and
its modified `SemanticIncrementalSessionTests.cs` were replayed through `apply_patch`; the
replayed bytes matched the sibling worktree exactly at that boundary:

| File | SHA-256 |
| --- | --- |
| `Compilation.cs` | `C4A34EAAE09AB55E4BED1DD6D9F242C85A85356B618D5A5DB2F3FB070AFDD73F` |
| `IncrementalDependencyPlan.cs` | `59F97AF905C21608C4315DC3027CFCC2436EFC5882377339144A9E840D54C484` |
| `IncrementalSemanticSession.cs` | `F84F4F471671334F826CDCCCAFAB0769DC690D216AE20300642E60D105CE7D7E` |
| `ProjectSnapshot.cs` | `A09CEC4E44B0E1016B5CE8ADDB644CAE84E41D5A19CC9AF4D11144BBF500ADF1` |
| `SnapshotObservation.cs` | `181D0DC9E16ADA07C8938AB6091F96DCF7F9AAEDB024706F987B0942743584BA` |
| `SemanticIncrementalSessionTests.cs` | `E7CE15064BDC3845B5DC9962BBF6F6EAC4170EA9FD34457EF7F74F4D463D77AD` |

Sibling documentation was read but not replayed or overwritten: `developer-guide.md`
`5FF09486…69E0B3`, `history/index.md` `AD7D7BBB…66077B`, and sibling Experiment 0079
`1D374FDC…73F645`. Experiment 0080 is this tree's own record.

## Why local reuse did not trigger

The real r6 Hono graph has 266 modules: 157 source files plus 109 pinned declarations. Static graph
inspection and observer evidence both show 156 source modules in one weak component (largest SCC
17, with 6- and 2-node SCCs; 44 source modules have no dependents) and one independent source
module, `src/utils/filepath.ts`.

Four independent blockers prevented the existing experimental local-reuse planner from running:

1. `IncrementalSemanticSession` guarded the call with `!pinnedClosureMode && !cycleOnlyFallback`;
   Hono always entered the pinned `cycleOnlyFallback` path, so local reuse was never attempted.
2. `IncrementalReusePlanner` recorded `CycleDetected` for the 156-module component. Even if
   called, `IncrementalLocalReusePlanner.TryCreate` requires `plan.Decision == Incremental` and
   `CycleResidualNodeCount == 0`, so any residual cycle rejected local reuse.
3. Most real Hono leaf consumers import complex declarations such as `src/types.ts`. The old
   acyclic planner's `AreImportsSafeForLinkOnlyDependencies` requires every imported target to
   pass `StableExportSurface`, which deliberately admits only explicit primitive/literal exports;
   enabling the old path alone would still fail closed on representative leaves.
4. Selective compilation omits unselected pinned declarations from `CompilationResult.Files`, and
   lazy bundled-library loading meant a narrowed subset did not reload every library used by the
   skipped full program. The first post-fix trial (`post-fix-hono-local-reuse`) therefore rejected
   both reuse attempts with `LoadedLibraryClosureChanged`; it is retained as a rejected experiment.

## Narrow residual-cycle support

The opt-in `SemanticIncrementalSession(enableExperimentalLocalReuse: true)` now has a separate
`TryCreateResidualCycle` path. Default sessions, `--driver semantic`, Watch/LSP defaults and the
existing acyclic local-reuse path are unchanged.

- Admitted only when there is exactly one directly changed module, only `CycleDetected` is present
  in the planner fallback set, and the changed module is an external non-declaration source file
  with no global/ambient scope effect and is not itself on a directed cycle.
- A leaf consumer rechecks its complete transitive dependency closure (rather than treating
  complex imported declarations as link-only), so every type it consumes is freshly checked.
- A producer with dependents is admitted only when the previous and next complete
  `StableExportSurface` signatures match exactly. Any export-surface change, cyclic member edit,
  global/ambient edit, parse/config/edge/range change, or extra planner fallback returns `null`
  and rechecks the whole cyclic component.
- Pinned declarations and source-level ambient/global modules remain in the selective compilation
  subset as support. Their detached diagnostics are reused only under exact stationary closure and
  content-version checks. The real checker-entry guard still rejects any on-demand checker entry
  into an unselected module or mutation of its diagnostics.
- Pinned selective compilation calls `BundledLibraryLoader.EnsureFilesLoaded` with the prior full
  program's ordered library list before binding. Each library is actually parsed and checked (47
  bundled checker entries per Hono generation), and the existing exact loaded-library sequence guard
  remains enabled. This avoided weakening the guard while keeping ambient globals identical.

## Verification

All commands were offline and single-node (`-m:1 -nr:false` or debug asset test runner):

- Release build: **0 warnings / 0 errors**.
- Targeted tests: `SemanticIncrementalLocalReuseTests`, `SemanticIncrementalSessionTests` and
  `IncrementalDependencyPlanTests` **65/65** passed, TRX
  `artifacts/night/leafA/observations/targeted-tests-65/targeted-65.trx` SHA-256
  `B2785DC0067F5890065A1B7D5F03A7770658942127B4507192074073F76DCB8A`. Two new Facts cover the
  non-pinned and pinned residual-cycle leaf/stable-export paths, library preloading, exact cold
  parity, and breaking-export invalidation; the existing
  `ExperimentalLocalReuse_CycleRemainsFailClosed` Fact remains unchanged and passes.
- Real r6 Hono sequence (baseline, real leaf consumer
  `src/helper/accepts/index.ts`, stable explicit `getColorEnabled(...): boolean` body edit in
  `src/utils/color.ts`, then breaking its return type to `string` as invalidation
  counterexample): **40/40** observer assertions, exact cold/warm diagnostic parity on every
  generation.

Pre-fix replay `artifacts/night/leafA/observations/pre-fix-hono-local-reuse`
(`summary.md` SHA-256 `27F5633A…9077D`): 4 generations, 40/40 assertions,
`semanticChecked=734`, `semanticSkipped=330`, every incremental generation checked 156 project
files, skipped 110 files (1 source + 109 conservative declarations), actual project checker entries
156, `localReuseApplied=false`, `planFallbackReasons=CycleDetected:6`.

Rejected first post-fix trial `artifacts/night/leafA/observations/post-fix-hono-local-reuse`
(`summary.md` SHA-256 `6C4B472C…F811`): 4 generations, 40/40 assertions, both local attempts
rejected by `LoadedLibraryClosureChanged` and rebuilt 266 files.

Accepted post-fix evidence
`artifacts/night/leafA/observations/post-fix-hono-local-reuse-v2`
(`summary.md` SHA-256 `8F40ABF3…CACBE`): **4/4 generations, 40/40 assertions**, no session
fallback, exact diagnostics at every step:

| Gen | Edit | Decision | Checked files | Skipped files | Warm project checker entries | Bundled checker entries | Local reuse | Diagnostics |
| ---: | --- | --- | ---: | ---: | ---: | ---: | --- | ---: |
| 0 | baseline | Baseline | 266 | 0 | 157 | 47 | false | 60 |
| 1 | real leaf consumer `helper/accepts/index.ts` | Incremental | 21 | 245 | 21 | 47 | true | 60 |
| 2 | stable explicit export body `utils/color.ts` | Incremental | 1 | 265 | 1 | 47 | true | 60 |
| 3 | break exported return type to `string` | Incremental | 156 | 110 | 156 | 47 | false | 61 |

Warm observed checker entries total 523 (project 335, bundled 188) versus cold 816 (project 628,
bundled 188). Relative to the pre-fix 156 project entries, the leaf consumer skips 135 source
checker entries and the stable export edit skips 155; these are actual
`CompilationCheckpoint.SemanticCheckEntry` callbacks, not cache-hit or declaration counts. The
breaking signature edit does not reuse dependents and finds the new
`src/middleware/logger/index.ts` TS2345 at line 78 in both warm and cold results.

## Remaining limits

- This is an explicit experimental local-reuse prototype; default product paths remain unchanged.
- A changed module that is itself on a directed cycle still forces the existing component check
  (the 17-node Hono SCC is untouched), and complex exported type changes still force full component
  checking.
- Leaf reuse checks its full transitive dependency closure; leaves near the core therefore skip
  less than leaves with narrow dependencies. Some Hono leaves may still load library closures that
  fail closed.
- Hono's 60 residual diagnostics and all inherited semantic gaps are unchanged. No full xUnit or
  formal performance claim was made.
