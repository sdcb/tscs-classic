# Experiment 0211: day1231 scopePatchD TS2774 block-interface and switch-alias references

- Date: 2026-12-31 (Asia/Shanghai), day1231 / scopePatchD.
- Status: **Accepted uncommitted emergency candidate** on base `fb24301` (Experiment 0210). No commit, merge, push, release, tag, version change, deployment change, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe` 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Inputs, fixed-Go baselines, candidate outputs, logs, and summaries are separated under `artifacts/night/scopePatchD/`.

## Product change

- `Checker.ResolveConditionBranchTypeAliases` now resolves both local `TypeAliasSymbol` declarations and local `InterfaceSymbol` member tables while the true-branch condition recorder and lexical scope are active. This covers block-local unused interfaces without matching identifier text.
- `Checker.ResolveConditionBranchSwitchTypeDeclarations` resolves direct switch-clause type aliases and interfaces while the switch value scope and condition recorder are active. Both ordinary switches and `switch (true)` invoke it before their lexical scope is popped, so block-scoped shadowing keeps the Go symbol-identity behavior.
- `VueTs2578HiddenDiagnosticsRegressionTests` gained one semantic test covering the two 0210 false positive shapes, unrelated identifier names, other-symbol references, block interface shadowing, switch alias shadowing, and `switch (true)`. The class now contains 20 tests (19 prior plus 1 new).
- Provenance is recorded at the new helpers: pinned `internal/checker/checker.go` `isSymbolUsedInConditionBody` walks the condition body and compares symbols resolved at identifier locations. No spelling-based special case or test weakening was added.

## Verification

- Targeted offline single-node Release test (`-m:1 -nr:false`, shared compilation disabled): **20/20 passed**, 0 failed, 0 skipped (`logs/targeted-test-final.log`).
- Scope probes against fixed Go and final AOT: **8/8** exit-code and LF-normalized stdout matches. Eight stderr streams match raw; four empty positive stdout outputs match raw, while the four diagnosed outputs retain the known Go LF versus candidate CRLF byte difference. Inputs: the two read-only 0210 cases plus `case3`–`case8` under `artifacts/night/scopePatchD/inputs/`; baselines are under `baseline/go/r1/`, final outputs under `outputs/aot-g1/`.
- `queryEdgeD` 12-case `cases-v2` matrix: **12/12** exit matches, **10/12** normalized stdout matches (only the retained short-circuit `&&` gaps in cases 07 and 12), **12/12** normalized stderr matches, and 0/12 raw stdout because of Go LF versus candidate CRLF (`queryEdgeD-summary.json`, SHA-256 `088B7AC4F9EEAB62C9C4F75A9127AE70DF40A63AAFC9BB3F3F6EB7EACEC517FC`).
- Final Native AOT `runs/g1/publish/win-x64-aot-g1/tscs.exe`: **19,961,856 B**, SHA-256 `8123E6BB7EF85D8813720AA63FDC5E766556A73A41E1CC318DC08B51CEC3EDBB`, reporting `Version 0.5.0`.
- R6 default check completed without timeout in 117,463 ms: Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0** candidate diagnostics. R6 default emit completed without timeout in 108,779 ms with the same counts.
- Strict four-project check/emit comparison against the read-only day11 `fed6f96` baseline: `allFourProjectsCheckAndEmitEquivalent=true`, all disk and emitted-artifact checks true (`runs/g1/comparisons/r6-vs-day11.json`, SHA-256 `8A4A1E14106D5558F12F847B5E9CDF1D6CA0B9B1D5540E5E40E9A0862CADEB64`).
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS + **461** maps), 0 missing, 0 extra, 0 changed from day11, 0 regressions (`runs/g1/comparisons/r6-artifacts-direct-go.json`, SHA-256 `719F31D717B511DE6B0C76C0B53E18BC35CEEAC592189EB70503D4F22A1D38AE`).

## Rejected or superseded stages and remaining boundaries

- No semantic experiment was rejected in this round. Intermediate `runs/g0` evidence produced before adding the `switch (true)` dispatch is retained unchanged and superseded by final `runs/g1`.
- The known `queryEdgeD` short-circuit `&&` TS2774 omissions in cases 07/12 remain unchanged, as do the other TS2774 negatives recorded in Experiments 0209–0210.
- No full xUnit suite was run; only the targeted test class was run as required for this short handoff. No performance claim is made.
