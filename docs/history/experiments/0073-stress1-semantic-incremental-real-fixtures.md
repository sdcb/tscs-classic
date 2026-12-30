# Experiment 0073: stressed semantic-incremental observation on real r6 fixtures

Date: 2026-12-30 (Asia/Shanghai)

- Integration provenance: migrated read-only from `../tscs-day-stressport-1230` as Experiment 0073; product/tool/test changes integrated as `59ea1ca`, with directed and 320-step observer validation recorded under `artifacts/day/int11/`. Original sibling evidence paths below stay read-only references.
- Worktree / branch: `tscs-day-stressport-1230` on `day/stressport-1230`; starting HEAD `472914c` (int9).
- Pinned oracle: `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `../tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Provenance: ported only the uncommitted stress1 instrumentation from read-only `../tscs-day-stress1-1230` (base `983e214`) onto int9. This tree already contains deepHost `0066`, session2 `0067`, memProbe `0068`, and int10 `0069`, so this record is renumbered `0073` for int11 integration; earlier records and evidence were left unchanged.
- Scope: no network, subagents, goals, cleanup/deletion, commits, pushes, version/deployment edits, or full xUnit run. All new evidence is under `artifacts/day/stressPort/`.
- Status: **Accepted observation/tooling checkpoint**. Telemetry and observer instrumentation only; eligibility decisions, planner selection, checking, diagnostics, and emit behavior are unchanged.

## Instrumentation changes

- Plumbed optional internal `CompilationCheckpoint` observers through `ProjectSnapshot` and `SyntaxReuseSession`. Baseline and full-fallback semantic generations record actual `SemanticCheckEntry` callbacks instead of copying the file count and marking them unobserved.
- Added stable `SemanticIncrementalFailureDetail(Reason, Code, Subject)` to statistics and observer JSON. `SessionIneligible` retains the previous generation's `EligibilityDetail`; combined eligibility gates were split without changing decisions into `config-diagnostics`, `type-directives`, `explicit-declaration-files`, and `parse-errors`.
- Detailed `SemanticCheckEntryMismatch` reports actual/expected file count, checkpoint count, and loaded-library count. Observer cold generations install the same checkpoint observer; invariants compare cold/warm snapshot lengths and content hashes on every generation and aggregate `semanticFallbackCauses`.
- Because int9 also has outer ambient observers (used by LSP retirement/cancellation tests), capture now composes the internal checkpoint observer with the ambient observer rather than replacing it. This keeps genuine baseline observation while preserving outer cancellation interception.

## Observed semantic 320-step run

Independent run: `artifacts/day/stressPort/observer/semantic-320-r2`.

| Scenario | Gens / assertions | Cold checker entries | Warm checker entries | Semantic checked / skipped | Fallback causes |
| --- | --- | --- | --- | --- | --- |
| semantic-public-api | 3 / 33 | 65 | 23 | 23 / 10 | none |
| semantic-cycle | 3 / 33 | 65 | 17 | 17 / 16 | none |
| semantic-error-recovery | 5 / 54 | 108 | 59 | 41 / 14 | parse-errors fallback/recovery |
| semantic-add-delete | 6 / 65 | 115 | 61 | 61 / 5 | unresolved/dynamic edge and planner rebuilds |
| semantic-global-third-party | 7 / 76 | 138 | 69 | 69 / 10 | global/declaration fallback/recovery |
| semantic-long-sequence | 321 / 3216 | 3321 | 2568 | 2603 / 960 | 160 fallback generations |

Suite total: **6/6 scenarios, 345 generations, 3477/3477 assertions**, cold project checkers `3812`, warm project checkers `2797`, `bundledLibrary=0`, all 345 cold/warm generations observed. The difference between logical checked files (`2814`) and real project checker entries (`2797`) is the 17 parse-error full rebuilds whose syntactically invalid module is not semantically entered; full fallback generations are checked against the same-content cold project count.

## Validation and limits

- Offline single-node Release builds: tests graph and observer both **0 warnings / 0 errors**. Restore used only the local NuGet cache (`--source %USERPROFILE%\.nuget\packages`) because this fresh worktree had no assets file.
- Targeted core cohort: **43/43** (`SemanticIncrementalSessionTests`, `SemanticIncrementalLocalReuseTests`, `CompilationCancellationCheckpointTests`), including the new bundled-library/local-reuse/type-directive test.
- No full xUnit run and no performance claim. The real-project stress sequences are a directed minimum set, not an exhaustive type-directive/library universe.

Evidence and Chinese report: `artifacts/day/stressPort/report.md`.
