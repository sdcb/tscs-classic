# Experiment 0057: inc2 semantic incremental session integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `853e427` (Experiment 0056 / int2).
- Item commit: `4f9e37e` (`feat: integrate inc2 semantic incremental session`, 11 files,
  +4,643/-12). Only Core and the three independent tests were migrated from read-only
  `../tscs-day-inc-1230`; its conflicting docs/artifacts were not copied. `Core.csproj`
  already carried the identical `InternalsVisibleTo="tscs-incremental-observer"` line from
  bench1, so it remained unchanged; all 11 migrated files are SHA-256 identical to sibling.
- Status: **Accepted**. No new regression was found against int2 or fixed Go; no fix or
  revert was required.

## Migrated Core and tests

Modified Core: `Compilation/Compilation.cs`, `Compilation/SourceSyntaxCache.cs`,
`Session/ProjectSnapshot.cs`, `Session/SnapshotObservation.cs`, `Session/SnapshotProjectCloner.cs`.
New Core: `Session/IncrementalDependencyPlan.cs`, `Session/IncrementalReuseAcceptance.cs`,
`Session/IncrementalSemanticSession.cs`. New tests: `IncrementalColdDifferentialTests.cs`,
`IncrementalDependencyPlanTests.cs`, `SemanticIncrementalSessionTests.cs`.

The session provides opt-in `SemanticIncrementalSession` baseline/update over diagnostics-only
`ProjectSnapshot` generations, a reverse import/reference invalidation plan with fail-closed
fallback reasons, closed acyclic weak-component skipping, and immutable-diagnostic reuse with
cold-vs-candidate acceptance checks. Default compiler CLI and syntax-reuse paths are not
changed; semantic reuse is explicitly internal/opt-in and retains no mutable checker/symbol
objects across generations.

## Targeted verification

- Offline single-node Release test-project build (`--source` local packages then
  `--no-restore`, `-m:1 -nr:false`, shared compilation/build servers disabled): exit 0,
  0 warnings / 0 errors, 47.68 s.
- `SemanticIncrementalSessionTests`: **11/11** passed.
- Extended targeted cohort (new dependency plan/cold differential/semantic session plus
  existing incremental syntax reuse, project snapshot, session boundary, and host syntax
  reuse classes): **188/188** passed, 0 failed/skipped.
- Evidence: `artifacts/day/int3/runs/inc2-targeted/` (build/test logs, TRX, metadata).

## Combined round against int2

Adjacent baseline is int2: commit `853e427`, AOT SHA-256
`E87E9065729F13C941E576EE35CCE7F09F686DF251CFEE78576490C37540167D`, evidence
`artifacts/day/int2/runs/round-int2`. Full round is `artifacts/day/int3/runs/round-int3/`
(`logs/run-round-gates.exit.txt` = 0; 13/13 stages).

- Single full serial xUnit: **4,201/4,201** passed, 0 failed/skipped; TRX SHA-256
  `29CAD4EB793401D8B2A6543B62D68906E2AAB86FB92FECBFC73ACCB27A1AD683`.
- Native AOT (offline local restore + `--no-restore`, serial): exit 0, 17,758,720 B,
  SHA-256 `7C8DCFE4319357D7AD7823323DFAA3FAB6E9D4245E2C9FE59BB872A35304C8DA`,
  `Version 0.4.0`.
- Frozen 105: **61/28/16**; independent audit 105/105 per-case projections identical to int2,
  0 changed (84/105 stdout exact Go).
- Official 949: **749/70/130**; 949/949 candidate/stdout/diagnostics/status/oracle
  projections identical to int2; 944/949 stdout exact Go; `infraOk=true`.
- r6 check/emit: Vue **54**, Hono **67**, routing-controllers 0, ts-essentials 0;
  full-stdout v3 `noNewRegressions=true` and `allArtifactsIdentical=true`; direct Go audit
  **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/changed/regressed vs int2.
- typeNeg 60: **45/60 Go-exact**, 60/60 exact to int2 reference, 0 added/removed.
- Probes: matrix 9/9, emit 3/3 identical to int2; alias 6/6 equivalent with inputs unchanged.
- LSP/Watch smokes exit 0 with markers; `audits/round-audit-summary.json` all gate booleans
  true.

## Boundaries

The semantic incremental session is deliberately narrow and fail-closed; eligibility,
fallbacks and diagnostics-only reuse are recorded by bench2 below. No performance claim is
made, and no Lsp/Watch/version/deployment file was modified.
