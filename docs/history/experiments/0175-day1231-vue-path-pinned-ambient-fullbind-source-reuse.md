# Experiment 0175: day1231 vuePath pinned-ambient full-binding source reuse

- Date: 2026-12-31 (Asia/Shanghai), day1231 / vuePath.
- Migration note: migrated into anchor history from read-only sibling `d31-vuePath`; renumbered from 0147 to 0175; original sibling evidence paths remain read-only provenance.
- Status: **Accepted narrow candidate** — three Core files and one focused test file; real Vue
  six-generation source-level reuse, zero shadow callbacks, cold/warm diagnostic and library
  order parity, and unchanged Hono six-generation results. No version, tag, release, deployment,
  network, commit, full-xUnit, or performance claim.
- Worktree: `d31-vuePath` on `day/d31-vuePath`, starting HEAD
  `72f6fe787ae566251707f9b1b1e8b2cb8f143c2a` (clean before work).
- Fixed oracle rechecked read-only: typescript-go commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only inputs studied: Experiments 0109–0111, 0131, 0140 and 0146;
  `../n31-vueProof/artifacts/night/vueProof/observations/run-r5/`;
  `../n31-vueNext/artifacts/night/vueNext/observations/libC-{vue,hono}/`;
  `../n31-integrate/artifacts/night/night14/` gate scripts/reports; and the pinned shared r6
  project inputs. No sibling tree or prior evidence was modified.
- Independent evidence root: `artifacts/night/vuePath/`. Immutable sequence/project inputs live
  under `inputs/`; cold/oracle records under each observation's `baselines/`; candidate warm
  records under `outputs/`; mutable compiler copies under `work/`. `run-r3` is authoritative
  for the final source; earlier `run-r1`/`run-r2` records are retained untouched.

## Prior boundary and newly quantified path

Experiment 0140 proved that a post-bind preflight cannot meet the before-any-checker boundary:
binding library queries themselves load bundled libraries and run bundled-library checker
callbacks, while checker-phase library demand is not bounded by binding or graph eligibility.
The withdrawn vueIncB path (Experiments 0109–0111) also did not deliver source reuse on Vue:
`cssVars` fallback generations paid **+14 shadow callbacks** (177 actual vs 163 stats/cold: +1
project, +13 bundled), and `makeMap` generations kept all 124 real source modules active while
reusing only 135 declarations.

The narrow path implemented here combines three checks that all execute before any active
checker callback:

1. **Exact pinned-script ambient admission.**
   `IncrementalPinnedGlobalClosure.CollectAmbientModuleSpecifiers` extracts only exact bare
   string-literal `declare module "…"` specifiers from stationary script/global pinned
   declaration files (`IsDeclarationFile && !IsExternalModule`; no JSON/generated libraries; no
   wildcard/relative/colon-prefixed specifier). Eligibility and the planner admit an unresolved
   static source edge/import-type only when its exact specifier is in that previous/next-equal
   set; the existing explicit `types:["node"]` `node:` rule is unchanged. Dynamic imports,
   relative specifiers, wildcards, undeclared bare imports and augmentations inside external
   modules remain fail-closed. The default planner path still rejects unresolved edges.
2. **Zero-dependency leaf with unchanged identifier surface.**
   For a pinned-global local-reuse candidate whose compilation closure is the changed module
   alone and whose top-level statements contain no import/import-equals/re-export/module
   declaration, the session binds every project module but checks only the local-reuse
   `activePaths`. Binding the stationary full graph preserves the physical
   `InitialLoadedLibraryFiles` order exactly without running skipped-module checkers. A pure
   scanner check requires the ordered plain-identifier stream of the changed leaf to be
   unchanged; otherwise the update returns a clean full fallback with
   `LoadedLibraryClosureChanged` before active compilation (zero shadow). This is a pre-check
   that narrows admission; every existing post-check checkpoint, attribution, project-diagnostic
   and loaded-library guard remains in force.
3. **Explicit self-contained function types in the stable export surface.**
   `StableExportSurface.IsSelfContainedStableType` now admits non-constructor/non-abstract
   function type syntax with explicit self-contained parameter and return types, no type
   parameters, no parameter modifiers/initializers and no `this` pseudo-parameter. This covers
   Vue's explicit `makeMap(str: string): (key: string) => boolean` contract without changing the
   signature comparison rule.

No library order or closure guard was relaxed: no old-library preload, no subsequence proof, no
changed-subset acceptance shortcut, and no acceptance without full cold parity.

## Quantified feasibility before product edits

The current HEAD baseline (`observations/run-r1/baselines/vue-current.json`) was still ineligible
at `packages/compiler-core/src/babelUtils.ts` (`estree-walker`, 1 unresolved source edge): 259
modules (124 source / 135 declarations), one source weak component with 89 directed-cycle nodes,
cold 127 project + 36 bundled = 163 checker callbacks, 0 source skip.

Diagnostic full-binding simulations (`observations/run-r1/outputs/vue-fullbind-g1-g3.json` and
`vue-fullbind-g3-g5.json`, before product edits) showed that a zero-dependency leaf checked alone
while all modules participated in binding reproduces the 9-library initial sequence exactly and
projects the full 36-library sequence exactly from prior attribution: `cssVars` used 1 project +
13 bundled = 14 callbacks; `makeMap` used 1 project + 27 bundled = 28. Both had zero unexpected
checker paths and diagnostic equality. This established a real source-skip path before changing
product code.

## Final real-project results

Final observer: `probes/VuePathProbe/Program.cs`; Core SHA-256
`4292e257fd51dbf5671b3398fb7684d3c911d2c6c8842845b8ec0089fe073f49`; probe SHA-256
`ffc16414d2db0fce6a54a309fa63c79fe6048f08e126f04c8e61f8c9f5448939`.
Sequence SHA-256: Vue `dd7f9167d0c5eaf7189598cd34181c3b119ac2931406eb979468048811a269ae`,
Hono `81e47cea462ac43320107bda25ed063903801bc3baec1be5e49500137b77be97`.

### Real Vue six-generation run (all five updates Incremental)

Every generation: cold 127/36/163, cold/warm diagnostics exact (42), full and initial
loaded-library order exact, external callbacks equal stats, shadow 0.

| Gen | Edit | Decision | Actual P/B/T | Shadow | Source checked/reused | Decl checked/reused |
| ---: | --- | --- | --- | ---: | ---: | ---: |
| 0 | baseline | Baseline | 127/36/163 | 0 | 124/0 | 135/0 |
| 1 | `cssVars` body v1 | Incremental | 1/13/14 | 0 | 1/123 | 0/135 |
| 2 | restore `cssVars` | Incremental | 1/13/14 | 0 | 1/123 | 0/135 |
| 3 | `makeMap` body edit | Incremental | 1/27/28 | 0 | 1/123 | 0/135 |
| 4 | restore `makeMap` | Incremental | 1/27/28 | 0 | 1/123 | 0/135 |
| 5 | `cssVars` body v2 | Incremental | 1/13/14 | 0 | 1/123 | 0/135 |

Across the five updates this is 615 source-file reuses, 675 declaration-file reuses, 630 saved
project callbacks and 717 saved total callbacks versus cold, with zero shadow.

### Real Hono six-generation regression control

Every generation: cold/warm diagnostics exact (45,45,45,45,46,45), full and initial
loaded-library order exact, callbacks equal stats, shadow 0. Callback and checked/reused counts
are identical to the pinned `vueNext` libC and night14 Hono reference.

| Gen | Decision | Actual P/B/T | Source checked/reused | Decl checked/reused |
| ---: | --- | --- | ---: | ---: |
| 0 | Baseline | 157/47/204 | 157/0 | 109/0 |
| 1 | Incremental | 21/42/63 | 21/136 | 0/109 |
| 2 | Incremental | 1/31/32 | 1/156 | 0/109 |
| 3 | Incremental | 1/11/12 | 1/156 | 0/109 |
| 4 | Incremental | 156/47/203 | 156/1 | 0/109 |
| 5 | Incremental | 156/47/203 | 156/1 | 0/109 |

## Targeted correctness and r6 gates

- Targeted cohort (`SemanticIncrementalLocalReuseTests`, `SemanticIncrementalSessionTests`,
  `IncrementalDependencyPlanTests`, `SemanticIncrementalJoinedBRegressionTests`,
  `SemanticIncrementalStressAProbeTests`): **95/95 passed**, TRX SHA-256
  `257aba31e93820ae8157da5c2d38892dcb10977ad0d91d00af4d758126783efb`.
- New focused Fact covers: exact pinned ambient admission plus source reuse with full cold
  parity; unchanged initial and full library sequences; plain-identifier change failing closed
  before active Checker callbacks with observer == stats (zero shadow); undeclared and
  external-module-augmentation shapes remaining fail-closed. Existing `StableExportSurface`
  theory now covers the explicit function-type contract and negative external/generic cases.
- Final Native AOT candidate: `Version 0.5.0`, 19,865,600 B, SHA-256
  `c2796f95842acf1757524f7237cd004a27f19d87c3417a8e086132b6d21bd5ce`.
- R6 check: candidate stdout is byte-for-byte identical to the night14 baseline candidate for
  all four projects — Vue **42**, Hono **45**, routing-controllers **0**, ts-essentials **0**.
- R6 emit/direct-Go artifact audit: **922/922** emitted files byte-identical to fresh pinned
  `tsgo.exe` output (Vue 248, Hono 314, routing-controllers 214, ts-essentials 146), with 0
  missing/extra/changed; candidate and oracle per-project tree hashes match. Candidate emit
  stdout is also exact to the night14 baseline for all four projects.

## Rejected / superseded iterations

- Re-enabling the old vueIncB ambient-only path was rejected: it adds no real Vue source skip
  and reintroduces +14 shadow callbacks on `cssVars` fallbacks.
- A bind-only or post-bind preflight was rejected as the primary gate: it already executes
  bundled-library checker callbacks (0140).
- The first identifier-surface preflight used `IsIdentifierKind()` (which includes type and
  contextual keywords) and wrongly compared `number` with `string` in the JoinedB recovery
  test. It was rejected and replaced by plain `SyntaxKind.Identifier` tokens; the JoinedB test
  and all 95 targeted tests pass.
- Full binding without the identifier pre-check was tightened: a leaf edit that introduces a
  new library-demand identifier now fails closed before active checking, so the logged shadow
  remains zero for that rejected path as asserted by the new Fact.
- The first r6 emit-audit JSON attempted to hash a directory instead of a file map and was
  retained unchanged as `emit-direct-go-audit.json`; authoritative
  `emit-direct-go-audit-v2.json` hashes the per-file relative-path maps and records 922/922.

## Evidence hashes

- Vue final summary: `observations/run-r3/vue-6gen-final/outputs/summary.json`
  SHA-256 `1640137a766d9afe5f48aad8ed41957f4c3c491d8137fa6be332a0f716545d60`.
- Hono final summary: `observations/run-r3/hono-6gen-final/outputs/summary.json`
  SHA-256 `ee807beac44816558a9d4011143a9ae3e6af995b4e4e707b1024881edde65144`.
- R6 run summary: `observations/run-r3/r6/outputs/run-summary.json` SHA-256
  `c004493a06a9f6780db1a4bb963a6a44efa158faba8ec79e4d9a65980ae48776`.
- Check comparison: `observations/run-r3/r6/comparisons/check-baseline-comparison.json`
  SHA-256 `c0b3ad98e860f41cc3c32a1f0e7230ebd28b154ecad68dfd1e4f7608fa0a528c`.
- Direct-Go v2 audit: `observations/run-r3/r6/comparisons/emit-direct-go-audit-v2.json`
  SHA-256 `d66d6fd388e0fa047099d557cd81b1e0773a632c08dc48331537453688581542`.
- Evidence manifest (11 entries): `outputs/evidence-manifest.json` SHA-256
  `e7cdccafa31d04321cca36c11570ed0cd249b438ce05a21666d2fdf26c15ae8d`.

## Remaining boundaries

- The identifier pre-check is deliberately conservative and rules out leaf edits that change
  the ordered plain-identifier surface before active checking. Edits that keep that surface but
  change checker library demand, or non-leaf/import-bearing local-reuse shapes, still rely on
  the existing post-check attribution/closure guards and can cleanly fall back with shadow;
  arbitrary static prediction of checker-phase library demand is not claimed.
- The real six-generation results are directed r6 fixtures, not an exhaustive edit universe.
  No full xUnit, AOT performance sample, host/LSP gate, network, commit, push, release, version,
  tag, or deployment change was performed.
