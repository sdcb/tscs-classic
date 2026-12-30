# Experiment 0058: bench2 semantic observer driver and path-guard overlay

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `853e427` (int2); prerequisite item: `4f9e37e` (Experiment 0057 inc2).
- Item commit: `f050427` (`feat: integrate bench2 semantic observer driver`, 24 files,
  +1,763/-97). Applied the exact 24-file `observer-bench2-overlay` from read-only
  `../tscs-day-bench-1230/artifacts/day/bench2/tool-increment/` over the int2 observer;
  all 24 overlay files are SHA-256 identical to sibling.
- Status: **Accepted tooling checkpoint**. No new regression; no formal performance claim.

## Overlay and preservation

The overlay adds `SemanticScenarioDefinitions.cs`, the checked-in `SemanticDailyProject`
fixture, `semantic-suite` / `--driver syntax|semantic`, neutral compilation views,
`SemanticIncrementalWarmDriver`, real per-file `WasChecked`/`WasReused` and skip/check-entry
accounting, fallback/plan reason reporting, and `RelativePathGuard` hardening.

Int2 invariants were preserved: `EvidenceLayout.cs`, `ScenarioAssertions.cs`,
`TypeScriptCS.IncrementalObserver.csproj`, and `Fixtures/DailyProject/**` have zero diff;
non-empty `--out-root` refusal remains; `SyntaxReuseWarmDriver` remains present and the default
for `scenario-suite`, `validate`, and `observe` (`--driver semantic`/`semantic-suite` are
explicit opt-ins). The upgraded `OverlayPlan.cs` forbids `.`/`..` segments, rooted/drive/colon
paths, empty segments, and fixture-root escapes via `RelativePathGuard.Normalize`, with a
9-rejection/1-acceptance validator.

## Build, short sequence, and 320-step run

- Offline single-node Release build: exit 0, 0 warnings / 0 errors, 35.43 s.
- Default syntax regression (`validate --long-steps 14 --seed 20261230`): 7/7 scenarios,
  37 generations, 295/295 assertions PASS; driver
  `SyntaxReuseSession+ProjectSnapshot`; path guard PASS (9 rejected probes).
- Semantic short sequence (`observe --driver semantic` on `SemanticDailyProject` /
  `semantic-smoke.json`): 7 generations, 56/56 assertions PASS; actual semantic skipped 20,
  checked 58, fallback generations 2; path guard PASS.
- 320-step semantic suite (`semantic-suite --long-steps 320 --seed 20261230`): 6 scenarios,
  345 generations, **2,787/2,787** assertions PASS; total semantic skipped **1,015**, checked
  **2,814**, check entries **2,814**, fallback generations **170**. Long sequence: 321
  generations, skipped **960**, checked **2,603**, check entries **2,603**, fallbacks **160**;
  decisions `Baseline:1, Incremental:160, FullRebuild:160`; fallback reasons
  `GraphCaptureUnsupported:64, PlannerFullRebuild:32, SessionIneligible:64`; plan fallbacks
  `CycleDetected:384, ConfigurationChanged:32, FileCreated:16, FileDeleted:16,
  ModuleAdded:16, ModuleRemoved:16, QuerySurfaceChanged:96, ResolutionQueryChanged:32`.
- True-skip audit (all 321 generations): 0 invariant problems; every `wasReused` file keeps
  identical `contentVersion`/length and same `syntaxId` as the previous generation;
  `wasChecked`/`wasReused` are exclusive and match checked/skipped counts; `Incremental`
  generations observe check entries equal to checked files; `FullRebuild`/fallback
  generations skip 0 files and check all modules. Non-empty-output refusal preserves the
  manifest, and `../escape.ts` is rejected (exit 2) without creating an escape file.
- Evidence: `artifacts/day/int3/bench/{syntax-default,semantic-short,semantic-320}`,
  `artifacts/day/int3/runs/bench2/semantic-skip-audit.json`, and build/guard logs under
  `artifacts/day/int3/runs/bench2/`.

## Combined round against int2 and fixed Go

Combined full gate `artifacts/day/int3/runs/round-int3/` exited 0 (13/13 stages) against
int2: full serial xUnit **4,201/4,201**, AOT `7C8DCFE4…04C8DA` (17,758,720 B, Version
0.4.0), frozen 105 61/28/16 with 105/105 projections identical to int2, official 949
749/70/130 with 949/949 projections identical to int2 and 944 stdout exact Go, r6 check/emit
Vue 54 / Hono 67 / routing 0 / ts-essentials 0 with v3 `noNewRegressions=true` and direct Go
audit **922/922** byte-identical (0 changed/regressed vs int2), typeNeg 45/60 Go-exact and
60/60 int2-exact, LSP/Watch smokes and audit gates passed.

## Boundaries

Observation timings/memory are single-pass diagnostic values only; the 320-step run is a
correctness and genuine-skip check, not a speedup claim. Semantic reuse remains opt-in and
does not retain mutable semantic models across generations; the original syntax driver and
int2 path guards remain in force.
