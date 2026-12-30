# Experiment 0109: vueInc ambient unresolved eligibility (first round, historical)

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night7

- Status: **Historical source round; not present in final night7 product after vueIncB withdrawal.** This is the night7 renumbering of read-only source vueInc Experiment 0085. It preserves the ambient-unresolved negative-query-to-positive probe work and failed/rejected revisions.
- Source provenance: `../n31-vueInc/docs/history/experiments/0085-night1231-vue-inc-ambient-unresolved.md` and read-only evidence under `../n31-vueInc/artifacts/night/vueInc/`; not modified.
- Night7 disposition: vueIncB delta was attempted as local commit `9f90c18` and reverted/isolated by `79e3e86` after independent joinedC Vue 6-generation acceptance found real warm Checker callback mismatch on fallback generations (see Experiment 0110). Recovery patch and failure evidence are preserved under `artifacts/night/night7/vueIncB-recovery/` and `artifacts/night/night7/joinedC/hono6-vue6/`. moduleA remains integrated; no audit was weakened.
- Boundaries: source record remains read-only provenance; no vueIncB source/tool/test changes are present at final night7 HEAD.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai; night1231 vueInc)

- Worktree / branch: `n31-vueInc` on `night/n31-vueInc`, starting HEAD
  `d1deb05` (night2 vueB integrated; Vue baseline 45 diagnostics / Hono 59).
- Fixed Go oracle checked read-only: `C:/Users/sdfly/source/repos/typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/vueInc/`, with sequence inputs under
  `inputs/`, cold baselines under each observation's `baselines/`, and warm outputs under
  `outputs/`. Historical sibling evidence was read-only and never rewritten.
- No network, subagent, cross-thread message, goal, cleanup, deletion of prior evidence,
  commit, push, release, version, deployment config, project-name special case, full xUnit,
  or performance claim. Builds/tests used `-m:1 -nr:false`; restores used only the local
  NuGet cache.

## Replay boundary

The necessary joinedA worktree increment was replayed with `apply_patch` into this tree:
the ten tracked Core/test files plus untracked `SemanticIncrementalStressAProbeTests.cs`
(byte-identical to the sibling copy, SHA-256
`DC358D043D4DF012BEE55770645EAA6F09B19E57A5E0B0189447DFFC473E1340`). Sibling documentation
was read but not copied. Candidate changes were then limited to the explicit semantic
incremental session, planner, internal checked-path accounting and observer accounting.

## Exact diagnosis

The joinedA Vue baseline first failed eligibility at:

```
unresolved-or-dynamic-edge:C:\...\vue\work\packages\compiler-core\src\babelUtils.ts:import-value:estree-walker-><unresolved>
```

This is a static value import, not a dynamic import and not an import-type reference.
`estree-walker` has a package manifest but its active exports block the declaration file
target during file resolution, so the module graph edge has no resolved file target. The
type is nevertheless supplied ambiently by `packages/global.d.ts`:

```ts
declare module 'estree-walker' {
  export function walk<T>(...): ...
}
```

The blanket "unresolved graph edge" rejection therefore conflated a file-resolution leaf
with an ambient-module declaration already pinned in the program.

## General safe rule and guards

Only exact ambient module specifiers declared by a **script/global pinned declaration file**
are admitted. String-literal module declarations inside external modules remain augmentations
that must resolve first; relative, colon-prefixed/non-node and undeclared bare imports remain
fail-closed. This is a general policy keyed on declaration shape and specifier, with no Vue
or package-name branch.

1. `IncrementalPinnedGlobalClosure.CollectAmbientModuleSpecifiers` extracts exact
   `declare module "name"` specifiers from pinned non-external declaration files.
2. Eligibility admits an unresolved static edge/import-type only when it is not
   `dynamic-import` and its specifier matches that pinned ambient set (or the existing
   pinned `node:` rule from joinedA).
3. Graph-only capture still resolves every module through the real resolver and records all
   negative directory/package/file probes; `ReplayMissingQueries` preserves prior queries.
   Resolution result flips, added declarations/modules, changed edges, dynamic imports,
   relative imports, undeclared packages and non-stationary pinned declarations all remain
   full-rebuild boundaries.
4. `IncrementalReusePlanner.Plan` receives the ambient set as an explicit optional argument
   from the pinned session only. The default planner path still counts unresolved and dynamic
   edges as fail-closed; `Plan_UnresolvedAndDynamicEdges_FailClosed` remains unchanged.
5. `CompilationResult.CheckedModulePaths` now records unique `Checker.CheckEntered` paths.
   The session guard requires every active path to be checked, allows extra checked paths only
   from stationary pinned declarations, and accounts for repeated `Checker.Check()` callbacks
   (on-demand import checks followed by the main loop). The observer asserts path-level
   accounting (`checkedModulePaths >= checkedFiles`, no unexpected paths, callbacks >= unique
   paths) instead of assuming one callback per module.

The loaded-library guard was deliberately left fail-closed. A single `cssVars.ts` leaf edit
changes the binding-phase `InitialLoadedLibraryFiles`, so local reuse returns
`LoadedLibraryClosureChanged` and rebuilds fully; no preload or library-guard weakening was
attempted.

## Verification

- Targeted xUnit cohort (`SemanticIncrementalLocalReuseTests`,
  `SemanticIncrementalSessionTests`, `IncrementalDependencyPlanTests`,
  `SemanticIncrementalStressAProbeTests`, `SemanticIncrementalPinnedUnresolvedProbeTests`):
  **90/90 passed**, TRX
  `artifacts/night/vueInc/observations/targeted-tests/vueInc-targeted.trx` SHA-256
  `878C3E857D3C16612AB81FA25CD7A3CC544554E77B7407D25835DB01ED43D4B3`.
  New probes cover preserved negative queries, ambient-declared resolution change forcing
  full rebuild, dynamic-import/relative/undeclared/default fail-closed controls.
- Real Vue 6-generation warm/cold run
  (`observations/vue-6gen-candidate-r2/outputs/summary.md` SHA-256
  `36C8D37DD04F678188EB5F9559206162B185558A4DB5E7477D6CB7991F934136`): **6/6
  generations, 60/60 assertions**, each generation exact cold/warm 45 diagnostics:
  
  | Gen | Edit | Decision | Checked / skipped | Project entries (warm) | Fallback |
  | ---: | --- | --- | ---: | ---: | --- |
  | 0 | baseline | Baseline | 259 / 0 | 127 | none |
  | 1 | `cssVars.ts` body v1 | FullRebuild | 259 / 0 | 127 | `LoadedLibraryClosureChanged` |
  | 2 | restore `cssVars.ts` | FullRebuild | 259 / 0 | 127 | `LoadedLibraryClosureChanged` |
  | 3 | `makeMap.ts` body edit | Incremental | 124 / 135 | 127 (124 unique) | none |
  | 4 | restore `makeMap.ts` | Incremental | 124 / 135 | 127 (124 unique) | none |
  | 5 | `cssVars.ts` body v2 | FullRebuild | 259 / 0 | 127 | `LoadedLibraryClosureChanged` |

  Gen 3/4 skip the 135 stationary declarations while keeping all 124 source modules live
  (the source graph is one cyclic weak component; `makeMap` has a non-stable explicit export
  surface). Gen 1/2/5 prove the library guard still fails closed.
- Real Hono 6-generation regression
  (`observations/hono-6gen-regression/outputs/summary.md` SHA-256
  `504C075DDC54AF1EF81755BC57D8BB9E2FFC4F56C90C10A2313E7F57971E93CF`): **6/6
  generations, 60/60 assertions**, 1 Baseline + 5 Incremental, 0 fallbacks, 995 skipped,
  warm checker entries 717 vs cold 1224, final diagnostics 59 (night2 baseline), exact
  cold/warm parity.
- All six joinedA counterexample/control observations replayed under
  `observations/counterexamples/`: incB augmentation without import (20/20), incC ambient
  re-export leaf edit (20/20), incC type change fallback (20/20), incD ambient/source combo
  fallback (20/20), incD combo cycle local reuse (20/20), library shrink 30/30.
- Baseline diagnosis `observations/vue-diagnose/outputs/summary.md` SHA-256
  `1605136BC6C238A13C8E9EDF0517F505281CD0924F90086D041FEB2BF01C50E0`.

## Rejected experiments retained

- `observations/vue-2gen-candidate-r2/` and `vue-2gen-candidate-r3/`: eligibility reached
  the planner, but the old checkpoint guard rejected Vue because repeated `Checker.Check()`
  callbacks produced 127 project entries for 124 active source files.
- `observations/vue-6gen-candidate/` (summary SHA-256
  `63FF8D7F525617F38DE76CF0819A69079102559140E0615B92F5CD0859C08989`): same sequence
  before path-level observer accounting; 58/60, both failures were 127 vs 124 accounting,
  while cold/warm diagnostics already matched on all six generations. The evidence was not
  overwritten; the accepted rerun is `vue-6gen-candidate-r2`.
- `observations/vue-2gen-candidate/` was a stale observer-binary run before the candidate
  Core was copied into the observer output; retained as a diagnostic artifact only.

## Remaining boundaries

- `cssVars.ts` single-leaf local reuse is not admitted because its active subset changes the
  binding-phase loaded-library closure; safely reusing it requires proving/preloading the
  full library closure, which is outside this experiment.
- Eligibility now safely admits the exact ambient-declared static edge, but this does not
  imply source-level checker skipping for every Vue edit; cycle-only declaration reuse and
  full fail-closed fallbacks are verified above.
- No full xUnit, AOT, LSP/Watch host gate, or formal performance claim was made.
