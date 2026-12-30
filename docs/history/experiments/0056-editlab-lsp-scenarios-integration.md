# Experiment 0056: editLab LSP real editing-journey differential tool

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `c487dc2` (Experiment 0053 / dawn11).
- Item commit: `62646fa` (`feat: integrate editLab LSP scenarios tool`, 11 files).
- Read-only source: `../tscs-day-editlab-1230` on `day/editlab-1230` at `c487dc2`, dirty with
  `tools/LspScenarios/` and its local 0054 record/index edit. Its conflicting 0054 number was
  not copied; this tree records the tool as Experiment 0056. Ten of eleven files are
  byte-identical to the sibling; `tools/LspScenarios/Program.cs` has one intentional integration
  adaptation: the allowed evidence root is `artifacts/day` instead of only
  `artifacts/day/editLab` (default `--artifact-root` remains `artifacts/day/editLab`), so the
  int2 small run can remain under `artifacts/day/int2/editLab`.
- Status: **Accepted tooling checkpoint**. No `tools/Lsp` or `src/TypeScriptCS.Core` source
  change; no regression was found in the combined round.

## Entry, build, and guard verification

- Standalone `tools/LspScenarios/TypeScriptCS.LspScenarios.csproj` Release build (offline local
  restore + `--no-restore`, `-m:1 -nr:false`, shared compilation/build servers disabled): exit 0,
  0 warnings/0 errors, 1.71 s. `tools/Lsp` Release rebuilt at current HEAD: exit 0, 0/0,
  33.25 s.
- `--help` exits 0 and advertises `--artifact-root` under `artifacts/day` (default
  `artifacts/day/editLab`).
- `--artifact-root src\editlab-evil` is rejected (exit 2, `Artifact root must stay under ...`)
  and creates no directory.

## Small-scale differential

Run `verify-int2-small` under `artifacts/day/int2/editLab` with 1 warmup + 2 measured serial
iterations (alternating server order, `--quiet`):

- timeout-guard hang self-check: PASS (timed out, forced tree cleanup, 0 active processes);
- measured iterations: **2/2** tscs pass, **2/2** Go pass, **2/2** differential pass;
  warmup **1/1**;
- timeouts / server errors / critical differences: **0 / 0 / 0** (14 informational differences:
  sync kind, diagnostic push vs pull, hover presentation, diagnostic source);
- separated evidence counts: 28 input files, 17 output files, 9 Go baseline files;
- evidence: `artifacts/day/int2/runs/editLab/entry-and-small-verification.json` and
  `artifacts/day/int2/editLab/{inputs,outputs,baselines}/verify-int2-small/`.

## Combined round

The standalone tool does not alter compiler binaries. The combined round after all three items
passed: single full serial xUnit **4,167/4,167**, AOT `E87E9065…0167D` (17,758,208 B, Version
0.4.0), frozen 105 61/28/16 with 105/105 projections identical, official 949 749/70/130 with
949/949 projections identical and 944/949 stdout exact Go, r6 check/emit Vue 54 / Hono 67 /
routing 0 / ts-essentials 0 with full-stdout v3 `noNewRegressions=true`, direct Go audit
**922/922** byte-identical and 0 regressions vs dawn11, typeNeg 45/60 Go-exact / 60/60
reference-exact, LSP/Watch smokes and audit gates passed. Evidence:
`artifacts/day/int2/runs/round-int2/`.

## Boundaries

The 1+2 run is a small functional differential only; no formal 100-iteration tail timing or
performance claim is made. The Windows Job Object path was exercised locally; the Linux
`/proc` fallback remains unexercised.
