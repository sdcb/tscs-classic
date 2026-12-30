# Experiment 0121: night speedB — reject global-scope fast path and preserve ExecutionContext

Date: 2026-12-31 (Asia/Shanghai)
- Night10 migration: **Accepted and integrated as `572efb7`** on top of current mainline `IFileSystem.cs`; compJoin `QueryIndexRecovery`/`UseQueryIndexRecovery`/`SemanticCheckEntryCounter` changes remain intact. Source evidence stays read-only under `../n31-cliA/artifacts/night/{cliA,speedB}/`; independent night10 measurement and Hono/observer evidence is under `artifacts/night/night10/{measurement,compJoin}/`; combined gate is Experiment 0122. Experiment 0079 was already integrated in night1 and is not migrated again; rejected 0082 is retained only as the rejection summary in this record.

- Worktree: `C:\Users\sdfly\tscs-workspaces\n31-cliA` on `night/n31-cliA`, base
  `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; preserves cliA Experiment 0079, the original
  speedDesign artifacts, and does not rewrite old evidence.
- Pinned oracle verified read-only: Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree `artifacts/tools/tsgo.exe`
  29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **Accepted final safe fix; integrated as `572efb7`. speedDesign 0082 is HOLD/rejected after confirmed ExecutionContext regression; only a safe per-logical-flow single-read consolidation is retained.** No full xUnit, commit, network,
  timing/profiling or formal performance claim.

## Confirmed contract regression

The 0082 candidate used process-global `_ambientScopeCount` / `_syntaxCacheScopeCount == 0` to
infer that the current logical flow had no ambient state. Releasing the parent scope restores
AsyncLocal only in the parent `ExecutionContext`; an already-inherited child task keeps its
state. The counters returning to zero caused six paths (`Current`, `CancellationToken`,
`CurrentSyntaxCache`, `CurrentCheckpointObserver`, `CheckCancellation`,
`CheckSemanticCheckEntry`) to ignore that inherited state.

Two new Facts in `tests/TypeScriptCS.Tests/SessionBoundaryEdgeProbes.cs` reproduce this:

- `CompilationFileSystem_InheritedAmbientContextSurvivesParentScopeRelease` expects
  `(True, True, True, True, 2, 2)` for inherited file system/token/observer/syntax cache/checkpoint
  observation/cancellation; the unsafe candidate returned `(False, False, False, False, 0, 0)`.
- `CompilationFileSystem_InheritedScopeIsIndependentOfUnrelatedActiveScopes` failed when an
  unrelated active scope was released before the inherited child resumed.

The failure is preserved at
`artifacts/night/speedB/baselines/trx/counterexamples-before-fix-allpaths.trx` (2 total / 0
passed / 2 failed, SHA-256
`6B592E49DAB84C042546559C7F457944A284416AB5032F02A2FD1702AA3B5D3F`). The previous claim that
0082 removed 2710/1458/1478 AsyncLocal reads is withdrawn because it depended on the invalid
global-count assumption.

## Safe fix

- Remove both process-global counters and every shortcut that inferred absence of current
  state from them. Restore original per-call AsyncLocal reads on all six paths.
- Retain only semantically equivalent single-read consolidation in
  `src/TypeScriptCS.Core/Session/IFileSystem.cs` (+48/−18 relative to original cliA):
  seven file APIs snapshot `State.Value` once before token check and file-system dispatch;
  `CheckSemanticCheckEntry` reads the current `State.Value` first and only queries
  `BundledLibrarySemanticCheckDepth.Value` when that current logical flow has ambient state.
- Observer/token ordering and every Parser/Binder/ModuleGraph/Checker checkpoint call site and
  stride remain unchanged. After the fix, deterministic checkpoint counts remain exactly 2708
  (`huge-file`), 1330 (`medium`), 1348 (`declarations`). File API call counts are 27/90/91, so
  the safe consolidated reads removed are 28/154/156 total AsyncLocal reads respectively.

## Verification

- Counterexamples after fix: **2/2** PASS; TRX SHA-256
  `DD1D428875D6553871F913E59DD2806CB90410F6016EBD4485FDFFBF806E8C8A`.
- Original speedDesign targeted cohort: **44/44** (includes two new Facts) and host boundaries
  **24/24** PASS; TRX SHA-256
  `640C44064EDFC3C7A40290636C142B5D6E192DE61F228238B31608F97A6BBBE1` and
  `61918635CAA5FE26AE02AC50E4DE8F24C8D6DD852383F56AC4B0531FA5C66EBE`.
- Original cliA targeted cohort preserved: **71/71** and **22/22** PASS; TRX SHA-256
  `27FE1F7187747BDD1E065E552E83A2E63CE950789D3EDF4EE6F0422612097E18` and
  `F7A8F8F17CEB2B4A31B779A5466E93B4E29271FE9C0770DC95DF5E7D334625D1`.
- `SemanticBundleAndSmokeTests` **5/5** PASS. Complete LSP/Watch smokes PASS with exact markers
  and logs under `artifacts/night/speedB/outputs/smoke/`.
- Output parity vs original baseline: `huge-file` 2/2, `medium` 128/128, `declarations` 65/65,
  zero SHA-256 differences. Offline single-node Release build: 0 warning / 0 error.

## Integration notes

- hostD `WatchEmitter` / Watch CLI hold `Use` and `UseSyntaxCache` scopes across awaited
  `Task.Run` and compilation work; the safe per-flow reads preserve those combinations.
- joinedB + hostD merge in `n31-integrate` retains `applyCommandLine` forwarding and pinned
  `CaptureIncrementalGraph` / graph-only / `ReplayMissingQueries` / `referenceTypeEdges`; this
  IFileSystem fix is orthogonal and requires no ProjectSnapshot merge change.
- Main already uses `0082-logical-falsy-extraction.md`; do not merge the rejected
  `0082-night-speeddesign-session-fastpath.md` claim. Keep old evidence read-only and retain the
  safe fix under this 0101 record. Full report: `artifacts/night/speedB/report.md` and
  `artifacts/night/speedB/evidence/summary.json`.

## Night10 independent integration verification (2026-12-31)

- Only `src/TypeScriptCS.Core/Session/IFileSystem.cs` and `tests/TypeScriptCS.Tests/SessionBoundaryEdgeProbes.cs` were migrated; no other cliA source file or subsequent mainline change was overwritten.
- ExecutionContext/cancellation/file-reading/observer boundary cohort: **44/44** PASS, TRX `artifacts/night/night10/runs/targeted-speedB/trx/speedB-boundary-cohort.trx`; host boundaries **26/26**, TRX `speedB-host-boundaries.trx`; original cliA allocation/emit/compilation cohort **93/93**, TRX `speedB-original-clia-cohorts.trx`.
- Isolated deterministic measurement under `artifacts/night/night10/measurement/`: checkpoint counts remain exactly **2708 / 1330 / 1348** for `huge-file` / `medium` / `declarations`; file-system API calls are **29 / 91 / 91** in the deeper isolated layout (cliA source layout recorded 27 / 90 / 91, difference from ancestor probing), so safe AsyncLocal-read consolidation is 30 / 155 / 156; no timing or formal performance claim.
- Final-source observer 320-step suites match night9 exactly: default **6 scenarios / 345 generations / 3,477 assertions** and local **7 / 351 / 3,544**.
- Real Hono joinedC under `artifacts/night/night10/compJoin/joinedC/`: **6/6** generations PASS, 53/53 diagnostics (generation 4: 54/54), 47-library order equal, real Checker callbacks 204→63→32→12→203→203 exactly equal to session stats and night7 Hono baseline. No new risk found; no speedB rollback required.

