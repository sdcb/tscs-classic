# Experiment 0177: day1231 vueFuzzD vuePath incremental-reuse counterexample matrix

- Date: 2026-12-31 (Asia/Shanghai), day1231 / vueFuzzD.
- Migration note: migrated into anchor history from read-only sibling `d31-vueFuzzD`; renumbered from 0151 to 0177; original sibling evidence paths remain read-only provenance.
- Status: **Regression found (new actual-callback shadow) — withhold zero-shadow
  ACCEPT**; cold/warm diagnostics and loaded-library order remained exact on every case.
  The narrow candidate was probed only and left unmodified; no candidate commit, push,
  release, deployment, network, full-xUnit, or performance claim.
- Worktree: `d31-vueFuzzD` at HEAD `24110ea`; temporary probe transplant of the final
  `../d31-vuePath` diff (4 Core files including `Compilation/ModuleGraph.cs`, plus tests;
  final source+test diff SHA-256
  `b336aa4c209712490d297915c8a1d7bd2961edababee09746ce2bff9f8d879cb`) matched the sibling
  Core files with zero differences, and was reverted before handoff. Sibling trees and
  main-tree shared inputs were read-only.
- Fixed oracle rechecked read-only: `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence: `artifacts/night/vueFuzzD/` with separate `inputs/`, `probes/`, `observations/`,
  `build/`, and per-run `baselines/` versus `outputs/`. Probe source
  `probes/VueFuzzProbe/Program.cs` SHA-256 `b5ff2509e4f83dcb229eaad74f1b2f6bff068d8cf5eba10da00674d5049d1b35`;
  probed final Core assembly SHA-256 `25810c8f0d6bb9b1c02985658157319fd154c8d1813b55151ea973ee50bcea4b`.

## Matrix results (candidate vs HEAD)

Authoritative final-candidate observations (7 cases, 37 generations):
`observations/matrix-r5/outputs/summary.json` SHA-256
`8efc289d0411a378f220882456257658981ef4c34464e3f5bb5adc93f4449f3a`;
HEAD control: `observations/matrix-head/outputs/summary.json` SHA-256
`5307314b6b034a7dfd8459313785c213ce16ec0c730dc97021564b8ffb88e124`.

Every generation in both matrices had `diagnosticsEqual = true`,
`librariesEqual = true`, and `initialLibrariesEqual = true`. Actual callbacks below are
actual observer counts versus cold/stats counts; `shadow` is `actual - stats` (equivalently
extra callbacks after a selective attempt followed by `FullRebuild` fallback).

| Focus | Edit / result (candidate) | Callbacks actual/cold | Shadow | HEAD comparison |
| --- | --- | ---: | ---: | --- |
| Ambient | baseline `missing-package`; leaf body edit: Incremental, local reuse | 32/39 | 0 | HEAD project ineligible; 39/39, 0 |
| Ambient | external-module augmentation `augment-only`, wildcard `wild-*`: FullRebuild fail-closed | 39/39 | 0 | HEAD ineligible; 39/39 |
| Ambient | add source import of declared `missing-package`: FullRebuild after binding-phase closure guard | **48/39** | **+9** | **HEAD ineligible, 39/39, 0 — new admitted-path overhead** |
| Ambient | remove declaration (1 diagnostic), restore declaration, identifier-change leaf edit | 39/39 | 0 | HEAD ineligible; 39/39 |
| Ambient | alias re-export in ambient module (`internal-target`), target type break: FullRebuild `GlobalScope`, consumer TS2322 | 2/2 | 0 | validated final `ModuleGraph.cs` addendum |
| Ambient | relative re-export in ambient module (`./src/target`), target type break: FullRebuild `GlobalScope`, consumer TS2322 | 2/2 | 0 | validated final `ModuleGraph.cs` addendum |
| Same identifiers | generator keyword adds checker library demand: FullRebuild fallback | 13/11 | +2 | HEAD 13/11, +2 (pre-existing) |
| Same identifiers | `bigint` constraint keyword: Incremental | 4/12 | 0 | — |
| Same identifiers | `async`/`await` keyword adds checker library demand: FullRebuild fallback | 18/13 | +5 | HEAD 18/13, +5 (pre-existing) |
| Same identifiers | literal / type-keyword / operator local diagnostic edits: Incremental, fresh diagnostics (1/2/1) | 1/10 | 0 | — |
| Same identifiers | identifier addition precheck: FullRebuild before active checker | 10/10 | 0 | HEAD Incremental 1/0, 0 (intentionally conservative) |
| Arrow/export type | arrow body-only with explicit `(key: string) => boolean`: Incremental local reuse | 27/34 | 0 | HEAD 28/34, localReuse=false |
| Arrow/export type | arrow return/param breaks keep diagnostics fresh: Incremental, no shadow | 28/34 | 0 | same path |
| Arrow/export type | arrow return changed to plain `boolean`: FullRebuild fallback | 44/34 | +10 | HEAD 44/34, +10 (pre-existing) |
| Arrow/export type | `this` parameter / generic arrow rejected; body edit rechecks dependents | 28/34 | 0 | same |
| Arrow/export type | exported type-alias field break: FullRebuild fallback, diagnostic fresh | 36/34 | +2 | HEAD 36/34, +2 (pre-existing) |
| Cycles | cyclic weak component + leaf body edit: Incremental local reuse | 27/31 | 0 | HEAD 31/31, localReuse=false |
| Cycles | cyclic-node body edit / self-cycle edit: FullRebuild fallback | 34/31 | +3 | HEAD 34/31, +3 (pre-existing) |
| Cycles | leaf adds cycle import: Incremental local reuse; post-fallback leaf restore fail-closed | 29/31; 31/31 | 0 | HEAD 31/31 for both |
| Cancel | cancel on first semantic checkpoint during full-bind leaf update: `OperationCanceledException`, pre-cancel rejected; retry on same baseline Incremental; second edit Incremental | 32/39; 32/39 | 0 | HEAD fixture ineligible, 39/39 |

The new regression is the ambient source-import case: `FullRebuild` fallback detail was
`current loaded-library closure could not be verified: binding-phase loaded-library closure changed`.
It keeps diagnostics and library order correct, but performs 9 extra project/library checkbacks
over cold and over HEAD's clean cold fallback, because the candidate newly admits the ambient
project and the active subset drops modules that contributed binding-phase library queries.
This is a deterministic actual-callback regression even though it is close to the sibling
document's acknowledged import-bearing shadow boundary.

## Real Vue API break/recovery edits (new; not the earlier six generations)

Input: main-tree shared r6 Vue project tree, read-only. Two new break/recovery pairs were run
against the candidate AOT Core path; the probe stopped after gen 4 once both required pairs
were complete (the planned third `toDisplayString` pair was not run).
Outputs: `observations/vue-r1/outputs/gen-00-warm.json` … `gen-04-warm.json`
(baselines in `observations/vue-r1/baselines/`). Every generation had exact diagnostics,
full loaded-library order, and initial loaded-library order equality.
The late `ModuleGraph.cs` addendum only collects import/re-export edges inside ambient
module blocks; the r6 Vue `packages/global.d.ts` ambient blocks (`*.vue`, `estree-walker`)
contain no such inner import/re-export, so the final diff leaves this graph unchanged.

| Gen | Edit | Decision | Diagnostics | Actual/cold callbacks | Shadow |
| ---: | --- | --- | ---: | ---: | ---: |
| 0 | baseline | Baseline | 42 | 163/163 | 0 |
| 1 | `packages/shared/src/makeMap.ts`: return type `(key: string) => boolean` → `(key: number) => boolean` | FullRebuild | 59 | **326/163** | **+163** |
| 2 | restore `makeMap.ts` signature | FullRebuild | 42 | **326/163** | **+163** |
| 3 | `packages/shared/src/general.ts`: `isString` predicate `val is string` → `val is number` | FullRebuild | 150 | **326/163** | **+163** |
| 4 | restore `general.ts` | FullRebuild | 42 | **326/163** | **+163** |

Every API-touching generation fell into `SemanticCheckEntryMismatch`: active compilation
reported `files=259/259, checkedFiles=124, projectCheckpoints=127/124,
bundledLibraryCheckpoints=36, totalCheckpoints=163, loadedLibraries=36`, then `FullFallback`
compiled the full program a second time. Diagnostics recovered exactly and library order was
exact, but API break/recovery gets no reuse and doubles full checker callbacks. The checkpoint
shape mismatch is in the pre-existing pinned-closure guard rather than newly added lines, so
this is recorded as a measured scope limitation and a follow-up target, not the new diff
regression above.

## Targeted, r6, and byte-identity gates

- Targeted existing cohort (`SemanticIncrementalLocalReuseTests`,
  `SemanticIncrementalSessionTests`, `IncrementalDependencyPlanTests`,
  `SemanticIncrementalJoinedBRegressionTests`, `SemanticIncrementalStressAProbeTests`):
  **91/91 passed on the final Core** (`observations/targeted-r2/targeted-r2.trx`, SHA-256
  `e9f7022a65fc6bf429677a4294f6c464cca2aa2398d4a1b167378cdb5ee75387`). The sibling's new
  focused Facts were not added to tracked tests; the independent probe covers those shapes.
- Candidate Native AOT: `build/aot-publish-final2/tscs.exe`, 19,866,112 B, SHA-256
  `4d13a2b4a18ca53c64be23fcc3aa2f86a4d1731fc2b4aa313d084272cfd5ea01`.
- Final R6 check/emit (`observations/r6-r5/`): candidate stdout SHA-256 matched the night14 r14
  candidate baseline for all eight project/variant combinations (Vue `de0b8bb110cd…` 42
  diagnostics, Hono `d8b54c7ddded…` 45, routing-controllers/ts-essentials empty sha 0);
  `run-summary.json` SHA-256 `c004493a06a9f6780db1a4bb963a6a44efa158faba8ec79e4d9a65980ae48776`.
- Direct-Go emit audit (`observations/r6-r6/comparisons/emit-direct-go-audit.json`, SHA-256
  `5347acebfc580180190311871ecee725c579c40a4d17e3b827c5b7cfa6bfd5aa`): **922/922** files
  byte-identical (Vue 248, Hono 314, routing-controllers 214, ts-essentials 146), 0
  missing/extra/changed, oracle exit 0.

## Rejected / superseded iterations

- `matrix-r1` and `matrix-r2` fixture `same-identifier-surface` used removed `target=ES5`
  (TS5108), so the project was ineligible; superseded by target `es2015` in `matrix-r3/r4/r5`.
- `matrix-r1` cancellation observer only wrapped the outer scope and was replaced by the
  inner checkpoint observer, so the first run did not cancel; fixed in `matrix-r2+`, recording
  `cancelled=true` and pre-cancelled rejection in `matrix-r4`.
- `matrix-r3` literal control accidentally added an identifier token and exercised the
  fail-closed precheck; `matrix-r4` balances the identifier sequence and confirms fresh
  diagnostics with Incremental reuse. `matrix-r4` and `r6-r2/r6-r4` are retained prior
  snapshot evidence; final `matrix-r5` and `r6-r5/r6-r6` include the late `ModuleGraph.cs`
  addendum and its alias/relative ambient re-export cases.
- Initial `r6-r1`/`r6-r3` invocations ran the PowerShell script under Windows PowerShell 5.1,
  where `ProcessStartInfo.ArgumentList` is null; those partial directories were retained.
  Authoritative final runs were `r6-r5` and `r6-r6` under the current shell.

## Remaining boundaries

- No warm/cold diagnostic or loaded-library-order mismatch was observed in 37 candidate
  matrix generations, 5 real Vue generations, cancellation retries, or r6/emit checks.
- Shadow fallback remains for non-leaf/import-bearing shapes; the newly admitted ambient
  source-import edit adds 9 extra callbacks over cold/HEAD, and real Vue API break/recovery
  doubles full checker callbacks (326 vs 163). The final `ModuleGraph.cs` alias/relative
  ambient re-export cases now fail closed with `GlobalScope` and zero shadow, but the
  source-import shadow remains. A pre-active fail-closed gate or corrected pinned-closure
  checkpoint shape is needed before claiming zero-shadow API-break/ambient coverage.
  Arbitrary static prediction of checker library demand is still not claimed.
