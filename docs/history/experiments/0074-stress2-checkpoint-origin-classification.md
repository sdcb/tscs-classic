# Experiment 0074: checkpoint-origin classification and conservative guards on int9

Date: 2026-12-30 (Asia/Shanghai)

- Integration provenance: migrated read-only from `../tscs-day-stressport-1230` as Experiment 0074; integrated with `59ea1ca`, preserving `observed=true` real checker counts and cancellation checkpoints; `artifacts/day/int11/` holds the independent rerun evidence.
- Worktree / branch: `tscs-day-stressport-1230` on `day/stressport-1230`; starting HEAD `472914c` (int9), no commit/merge/push.
- Pinned oracle: `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `../tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Provenance: ported only the uncommitted stress2 classification/observer changes from read-only `../tscs-day-stress1-1230` and adapted them to int9 local reuse, cooperative cancellation, LSP retirement/range sync, and Watch telemetry. Renumbered `0074` for int11 integration after `0067` session2, `0068` memProbe, and `0069` int10 were already assigned in this tree.
- Status: **Accepted instrumentation/guard checkpoint**. No compiler checking, diagnostic, emit, eligibility, or fallback-decision semantics changed.
- Evidence: `artifacts/day/stressPort/` with independent `inputs/`, `baselines/`, and `outputs/` for every observer run; Chinese report at `artifacts/day/stressPort/report.md`.

## Change

- Added `CompilationCheckpoint.BundledLibrarySemanticCheckEntry`. Only `BundledLibraryLoader.EnsureCandidatesLoaded` enters `CompilationFileSystem.UseBundledLibrarySemanticCheck()` around `Checker.Check()`. Default, unknown, and project/nested module checkers remain `SemanticCheckEntry`.
- Added `CompilationCheckpointKinds` (throws on unrecognized values) and `SemanticCheckEntryCounter` with total/project/bundled counts. The int9 cancellation checkpoints `ModuleParse`, `ModuleGraph`, `ModuleBind`, `BundledLibraryLoad`, plus `TopLevelStatements`, are explicitly classified as non-semantic.
- `Checker.Check()` keeps `CheckEntered = true` and calls `CheckSemanticCheckEntry()`; this preserves local-reuse on-demand tracking and all cancellation checkpoints.
- `SemanticIncrementalStats` keeps `SemanticCheckEntryCount` as the real total and adds `ProjectSemanticCheckEntryCount` / `BundledLibrarySemanticCheckEntryCount`. `SemanticIncrementalCheckpointGuard.IsExactShape` requires exact file set, project entries equal active path count, nonnegative bundled count, and total equals project plus bundled.
- int9 local-reuse behavior is retained: `_enableExperimentalLocalReuse`, `LocalReuseApplied`, `LocalReuseGuardFailed`, `compilationPaths`, `CompileProjectSelective`, `selectiveShapeMismatch`, and `SetEquals`. Selective checks compare project entries with selected paths while bundled entries remain accounted separately. `LocalReuseGuardFailed` is classified as `local-reuse-guard-failed`.
- Observer cold/warm JSON and summaries include total/project/bundled entries, fallback causes, and cold/warm checker totals. Local-reuse applied checks now require `ProjectSemanticCheckEntryCount == CheckedFileCount` plus total conservation.

## int9 merge fixes found by verification

- **Ambient observer composition:** baseline capture with the internal counter observer initially replaced the outer LSP test observer, causing two retirement/cancellation tests to time out. Capture now composes the internal and ambient observers, preserving both real baseline accounting and outer cancellation interception.
- **Baseline observation contract:** baseline generations really observe checkpoints now, so Watch/LSP baseline telemetry changes from `observed=false` to `observed=true`; LSP `entries=` remains the real total for `9fc3f51` compatibility.
- **Parse-error accounting:** the long-sequence aggregate assertion now compares candidate project entries with checked files and baseline/full-fallback project entries with same-content cold project entries. This preserves strict guards while correctly distinguishing a syntactically invalid module from an unobserved project checker.
- **Expando classification:** `local-expando` previously full-fell-back only because bundled-library callbacks inflated the total against checked files. With origin classification it now fails closed to a connected-component check (`checked=2`, `skipped=1`, `project=2`, `bundled=1`, `localReuseApplied=false`, cold parity PASS) instead of a false full fallback; its scenario assertion reflects that stronger, accurate contract.
- **Local reuse with libraries:** added a targeted test covering same-closure local reuse (`1 project + bundled library`, cold parity), library-closure shrink fallback (`LoadedLibraryClosureChanged`), and `type-directives` fallback.

## Independent validation

| Run | Gens / assertions | Cold total/project/bundled | Warm total/project/bundled | Checked / skipped | Fallbacks |
| --- | --- | --- | --- | --- | --- |
| targeted core cohort | 43 / 43 | — | — | — | — |
| targeted int9 regression cohort | 69 / 69 | — | — | — | — |
| observer semantic 320 | 6 / 345 / 3477 | 3812 / 3812 / 0 | 2797 / 2797 / 0 | 2814 / 1015 | 170 |
| observer local 320 | 7 / 351 / 3544 | 4526 / 4507 / 19 | 1900 / 1881 / 19 | 1898 / 2626 | 102 (`LoadedLibraryClosureChanged:32`) |
| r6 `ts-essentials` full | 5 / 50 | 400 / 365 / 35 | 400 / 365 / 35 | 366 / 0 | 2 explicit-declaration boundary fallbacks |
| r6-derived `ts-essentials-lib-min` | 5 / 50 | 23 / 20 / 3 | 18 / 15 / 3 | 15 / 5 | 2 `LoadedLibraryClosureChanged` |
| r6 `Hono` type-directives | 3 / 30 | 612 / 471 / 141 | 612 / 471 / 141 | 798 / 0 | 2 `SessionIneligible/type-directives` |

- Targeted int9 regression cohort covers Host syntax reuse, incremental verifier, project lifecycle/cancellation, Watch incremental (including local opt-in and cancellation/exception recovery), LSP snapshot consistency/retirement, LSP incremental diagnostics, and range-sync text changes. First run retained 5 stale `observed=false` / timeout failures; after the observer-composition and telemetry-contract fixes, a fresh `-r2` run passed **69/69**. Earlier failed evidence directories were preserved.
- All final observer runs pass per-generation diagnostic parity, cold/warm snapshot length and content-hash parity, cold checker observation, and exact project/bundled accounting.
- No full xUnit run, no performance claim, no merge/commit/push/version/deploy changes. Windows host only; real stress edits remain a directed minimum set.
