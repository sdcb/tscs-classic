# Experiment 0055: bench1 incremental observer tool

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `c487dc2` (Experiment 0053 / dawn11).
- Item commit: `0f52162` (`feat: integrate bench1 incremental observer tool`, 29 files,
  +3,000 insertions: one `Core.csproj` `InternalsVisibleTo` line plus `tools/IncrementalObserver/`).
- Read-only source: `../tscs-day-bench-1230` on `day/bench-1230` at `c487dc2`, dirty with
  `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj` and untracked `tools/IncrementalObserver/`.
  All migrated source/tool/fixture files were verified SHA-256 identical to the sibling.
- Status: **Accepted tooling checkpoint**. No compiler behavior source was changed beyond the
  one `InternalsVisibleTo` metadata line; no regression was found in the combined round.

## Delivered tool

`tools/IncrementalObserver` is an independent console project in its own directory. It uses
`DiagnosticsOnly` snapshots, compares every warm `SyntaxReuseSession` generation against a
fresh cold `ProjectSnapshot` baseline as an exact diagnostic multiset, and records cache/reuse
counts plus single-pass CPU/memory observations (not a formal performance sample). It supports
`scenario-suite`/`validate` (seven built-in scenarios) and `observe` (arbitrary project plus
JSON edit sequence), writing separated `inputs/`, `baselines/`, and `outputs/` trees and
refusing a non-empty `--out-root`. Semantic incremental reuse is explicitly disabled.

## Build, safe-path verification, and small observation

- Offline single-node Release build (`restore --source` local cache, `build --no-restore`,
  `-m:1 -nr:false`, shared compilation/build servers disabled): exit 0, 0 warnings/0 errors,
  39.56 s.
- `validate --long-steps 14 --seed 20261230`: **7/7 scenarios, 37 generations, 295/295
  assertions PASS**; `formalPerformanceClaim=false`.
- `observe` with checked-in `DailyProject/sequences/smoke.json`: exit 0.
- Safe paths verified: rerunning with the same non-empty `--out-root` exits 2 with
  `will not be overwritten` and leaves the original manifest hash unchanged; an edit path
  `../escape.ts` exits 2 with `escapes the fixture root`; the fixture source tree digest is
  unchanged; layout separation observed as 113 input files, 7 baseline files, and 23 output
  files across `inputs/`, `baselines/`, and `outputs/`.
- Evidence: `artifacts/day/int2/runs/bench1/safety-verification.json`,
  `artifacts/day/int2/bench1/validate/`, `artifacts/day/int2/bench1/observe-smoke/`, and
  `artifacts/day/int2/runs/bench1/` (build/safety logs).

## Combined round

The tool and metadata-only `InternalsVisibleTo` change were present in the combined round:
single full serial xUnit **4,167/4,167**, AOT `E87E9065…0167D` (17,758,208 B, Version 0.4.0),
105 61/28/16 with 105/105 per-case projections identical, official 949 749/70/130 with
949/949 projections identical (944 stdout exact Go), r6 check/emit Vue 54 / Hono 67 / routing 0 /
ts-essentials 0 with 922/922 Go artifacts byte-identical and 0 regressions vs dawn11, typeNeg
45/60 Go-exact / 60/60 reference-exact, LSP/Watch smokes and audit gates all passed. Full
evidence is `artifacts/day/int2/runs/round-int2/`.

## Boundaries

Observation timings/memory are single-pass diagnostic values only; no speedup claim is made.
`--out-root` accepts a fresh directory by design, so callers must keep evidence under the
ignored `artifacts/day/int2/` path; the tool rejects non-empty outputs and root-escaping edit
paths. No formal performance run or full-scenario 56-step sample was performed in int2.
