# Experiment 0176: day1231 vueBday ambient re-export invalidation review and fix

- Date: 2026-12-31 (Asia/Shanghai), day1231 / vueBday.
- Migration note: migrated into anchor history from read-only sibling `d31-vuePath`; renumbered from 0148 to 0176; original sibling evidence paths remain read-only provenance.
- Status: **Accepted safety follow-up** — one additional Core file (`ModuleGraph.cs`) and two
  focused regression Facts on top of the uncommitted vuePath patch; all prior vuePath evidence
  and source edits are preserved. This review disposition supersedes the initial Experiment
  0175 acceptance label without rewriting the 0175 record.
- Worktree: `d31-vuePath` on `day/d31-vuePath`, HEAD
  `72f6fe787ae566251707f9b1b1e8b2cb8f143c2a` with the preserved vuePath changes.
- Fixed oracle rechecked read-only: typescript-go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/vueBday/`; inputs, baselines and outputs are
  separate. Earlier `artifacts/night/vuePath/` and sibling-tree evidence were read-only.
- No network, subagent, cross-thread message, goal, cleanup, deletion, old-evidence rewrite,
  version/tag change, commit, push, release, deployment change, full xUnit, or performance claim.

## Review counterexample verification

The independent review fixture (`paths: {"internal-target": ["./src/target.ts"]}`, script
`global.d.ts` re-exporting `internal-target` from `declare module "ambient-pkg"`, and a consumer
importing `ambient-pkg`) was tested before any new fix. It was **already fail-closed**: the
snapshot graph captured the non-relative ambient re-export edge, `CollectProjectDependencyClosure`
classified `src/target.ts` as a pinned project dependency, and the planner's existing
`pinnedProjectDependencyPaths.Contains(change.Path)` guard forced `GlobalScope` full rebuild.
The warm diagnostic contained the expected `consumer.ts TS2322` and matched cold exactly. This
exact non-relative fixture therefore did not reproduce a wrong incremental diagnostic on the
current source.

Investigating the surrounding path exposed a real regression in the same contract area: when the
ambient module block used a **relative** re-export (`export { value } from "./src/target"` in
`global.d.ts`), `ModuleGraph.ProcessModule` snapshot capture deliberately skipped relative
specifiers inside script/global ambient module blocks. The observation therefore lacked the
`global.d.ts -> src/target.ts` edge, `src/target.ts` was not in `pinnedProjectDependencyPaths`,
and changing its type from `number` to `string` entered local reuse/full-binding while skipping
`consumer.ts`. Before the fix, `PinnedAmbient_RelativeReExportInsideAmbientModule_InvalidatesAmbientConsumer`
failed cold parity with candidate 0 versus cold 1 diagnostic in `consumer.ts` (`TS2322`).

## Fix

`ModuleGraph.ProcessModule` now resolves relative import/re-export/import-equals specifiers in
the `captureModuleAugmentationEdges` snapshot-only branch for script/global ambient module
blocks, just as it already did for non-relative specifiers. Normal full-compile module graph
capture (`captureModuleAugmentationEdges: false`) is unchanged. The pinned provenance comment
now records why snapshot dependency capture goes beyond upstream `file.Imports` for relative
entries: the checker resolves them, and omitting them loses invalidation of ambient consumers.

With the edge retained, the target enters the existing pinned project dependency closure and
the existing `GlobalScope` guard rechecks the ambient consumer on its type change; no library
order, closure, checkpoint, attribution, or cold-parity guard was relaxed. Existing pinned
declaration re-export fallback behavior is preserved.

## Targeted and smoke results

- Two new regression Facts pass together (**2/2**):
  - the exact non-relative reviewer `paths` fixture remains fail-closed (`FullRebuild` +
    `GlobalScope`, `consumer.ts TS2322`, cold parity);
  - the formerly failing relative ambient re-export fixture now records the observation
    re-export edge, falls back with `GlobalScope`, emits `consumer.ts TS2322`, and matches cold.
- Existing targeted cohort (semantic incremental local reuse/session/planner/joinedB/stressA):
  **97/97 passed**, TRX `observations/run-r1/targeted-cohort/cohort.trx` SHA-256
  `d5011e8539a0f639f10c1fccb351f4d8b5eef4b02e5be27b684ba8e0a12d7cd4`.
- Snapshot/ModuleGraph smoke classes (capture next/dedupe, diff, overlay, directive scan):
  **52/52 passed**, TRX `observations/run-r1/snapshot-modulegraph/snapshot-modulegraph.trx`
  SHA-256 `609c32a64b7adaae74cc90a8b3828fe5c67627ff4cf186ed2eb00c062fdc65ae`.
- **Vue six-generation smoke** (`vue-6gen-final`): unchanged result after the fix — baseline
  127/36/163; all five updates `Incremental` with callbacks `1/13/14`, `1/13/14`, `1/27/28`,
  `1/27/28`, `1/13/14`, shadow 0; each update checks 1 source and reuses **123 source** + 135
  declarations; cold/warm diagnostics (42) and initial 9/full 36 library order exact.
- **Hono six-generation smoke** (`hono-6gen-final`): unchanged baseline and regression control —
  callbacks `157/47/204`, `21/42/63`, `1/31/32`, `1/11/12`, `156/47/203`, `156/47/203`; shadow 0;
  cold/warm diagnostics (45,45,45,45,46,45) and library order exact.
- **R6 check/emit**: AOT candidate `Version 0.5.0`, 19,865,088 B, SHA-256
  `7ce2f2fad96c67e33a650c458ebf15dd47271f9bba23d9d9f8f746d9338a33df`; check stdout exact to
  night14 baseline (Vue 42, Hono 45, routing-controllers 0, ts-essentials 0); emit outputs
  **922/922 byte-identical** to fresh pinned direct-Go `tsgo.exe` (Vue 248, Hono 314,
  routing-controllers 214, ts-essentials 146; 0 missing/extra/changed).
- The earlier `artifacts/night/vuePath/observations/run-r3/targeted-cohort` failure is retained
  untouched as chronology; its identifier-surface `IsIdentifierKind` issue was already fixed in
  the saved `cohort-b`/final records. Current vueBday reruns are from the fixed source.

## Evidence hashes

- Pre-fix failure baseline: `baselines/pre-fix-relative-reexport.json` SHA-256
  `68c56f49b92479db6ee2391ec67962a02d363ebd6dc2c7a0a4ce1bf483309d86`.
- Reviewer path fixture / relative fixture `global.d.ts` hashes: `cfb74856…9ac7d13` and
  `3139f72b…c8366`.
- Vue summary: `observations/run-r1/vue-6gen-final/outputs/summary.json` SHA-256
  `f07252702239e7e7864a06e0fab996e5eae28565d16972e1bf20ed3e102ec4f4`.
- Hono summary: `observations/run-r1/hono-6gen-final/outputs/summary.json` SHA-256
  `ae2cb64653784dbcb06ddd1d71e91b09f9cff29dd7e3c912176c23511dd29c22`.
- R6 check audit: `observations/run-r1/r6/comparisons/check-baseline-comparison.json` SHA-256
  `26403df0d7567956f2edb05bc6a1d160bbf2f5eae5ec49e0c9a34485bc241250`.
- R6 direct-Go emit audit: `observations/run-r1/r6/comparisons/emit-direct-go-audit.json`
  SHA-256 `98ac613b632762f1578937bffad5d8a4a1023bf03df63b62c13da77f817572a2`.
- Final Core assembly SHA-256 `670213cab7b5c8e75088a47fa4bf004b96b752ab18bb94756a83d43beb10b4f9`;
  observer probe SHA-256 `cf26f8c45d925fe779e26f7ebc686c50d7089d7735a0250322c6ec7f66fb69e0`.
- Evidence manifest (13 entries): `outputs/evidence-manifest.json` SHA-256
  `de2374681cdc69fa572bb68cd9467a1e02f97ec29ee79606bdbf7869dad55116`.

## Remaining boundaries

- The exact non-relative reviewer fixture was not a failing counterexample in this source; the
  confirmed relative ambient-block re-export gap is fixed fail-closed. The broader post-check
  checker library-demand fallback/shadow boundary and conservative identifier-surface gate from
  Experiment 0175 remain unchanged.
- No full xUnit, formal performance sample, host/LSP gate, commit, push, release, version/tag,
  deployment, or network operation was performed.
