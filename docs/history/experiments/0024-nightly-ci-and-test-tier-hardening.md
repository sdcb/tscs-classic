# Experiment 0024: GitHub CI recovery, deterministic test tiers, and nightly hardening

Date: 2026-12-27 22:40 → 2026-12-28 (Asia/Shanghai)

- Starting baseline: `753675d74ff09919ca41f6bc0eb60b203658ccc2` (docs-only closeout of product freeze `17d4666-a1`).
- Product/freeze code HEAD: `cd8e857e321254b641dd72654a9e4b2bb6f52803`. Dynamic test/CI config HEAD: `29b92837460f648876f252e1b0146b683a1c5fe8` (`eng/test-tiers.ps1`, `eng/xunit.unit.runsettings`). Final test-only fix HEAD: `9032e61a9f389b9ed6b5ea898057027f0518820c` (`ProcessTreeJobTests.cs` deterministic memory probe). Product tree is unchanged by both later commits.
- CI evidence: product code `cd8e857` — [run 52137548960](https://github.com/sdcb/tscs/actions/runs/52137548960) four jobs green; dynamic-cap config `29b9283` — [run 52143599940](https://github.com/sdcb/tscs/actions/runs/52143599940) four jobs green; test-fix HEAD `9032e61` — [run 52147122720](https://github.com/sdcb/tscs/actions/runs/52147122720) four jobs green. The docs-only commit containing this record does not change product/test trees; its three sequential green CI runs are recorded in `artifacts/goal-20261228-0900/final-report-0900.md`.
- New product freeze: `cd8e857-a1` (manifest under `artifacts/goal-20261227-0900/freeze/cd8e857-a1/final-freeze-manifest.json`; SHA-256 `AE5A4EC80C469AEAB7F709A41AEB8D73694823E29E98D1D649A3C5FEFEA63F3D`). `29b9283` changes only test-tier runner configuration, not `src/`, `tools/`, `eng/process-tree-job.ps1`, or any recorded freeze input, so the product freeze remains applicable.

## Outcome

The wave closed the three known GitHub Actions failures and the test-tier work without deleting, skipping, or weakening any test. It also caught and fixed two additional cancellation races exposed by parallel full-suite collection execution, plus one Windows Job memory-probe race exposed by a third final-HEAD CI run. Unit, Integration, and Full now have stable commands; full-suite wall time fell from a 172.0 s serial baseline median to a 59.5 s Full median (Unit 43.8 s, Integration 23.7 s), while a strict serial compatibility path remains available and verifies 3,598/3,598 cases in 142.9 s (three final samples 142.9–149.7 s).

CI test wall time did **not** show a clear reduction: the pre-wave CI baseline was already collection-parallel on 4-vCPU runners (Windows 2 m 03 s, Ubuntu 1 m 10 s), `29b9283` run 52143599940 measured Windows 2 m 09 s / Ubuntu 1 m 13 s, and `9032e61` run 52147122720 measured Windows 2 m 24 s / Ubuntu 1 m 25 s. Run-to-run GitHub runner variance on the same code spans Windows 1 m 40 s–2 m 42 s and Ubuntu 1 m 07 s–1 m 57 s. A static 8-thread cap reduced local variance but oversubscribed 4-vCPU CI runners (Ubuntu rose to ~1 m 49 s); `29b9283` fixed that by deriving `MaxParallelThreads=min(8, logical CPU count)` per host. Local sleep/cancellation removal and the Full default deliver the large local wall reduction; CI test-step speedup is honestly reported as not clearly achieved, with runner variance and already-parallel baseline as the bottleneck.

The new `cd8e857-a1` freeze published a clean Native AOT CLI (`D14CCD44A0CE107787F1C5539A27FBDC7D3AA1F448663AA25D764E204629628E`, 17,254,912 bytes, `Version 0.4.0`, Windows CUI subsystem), passed serial xUnit 3,598/3,598 (140.2 s), LSP smoke, Watch smoke, Conformance self-check, all 16 robustness seeds, LINQPad package verification and all six samples, and left zero residual processes. Its manifest top-level `passed` is `false` because the strict wrappers were run after user cleanup removed or modified some external fixtures: curated/held-out defaulted to the removed `.reference/typescript-go`, VSCode's checkout was absent, and r3/r4/r5 real-project checkouts had deleted files. Re-running curated and held-out v1–v9 with the official `C:\Users\sdfly\source\repos\typescript-go` oracle path produced a passing curated gate and exactly the same candidate failure case IDs as `17d4666-a1`. No new product correctness regression was found in any executed gate.

## CI root causes and fixes

| Failure | Root cause | Fix | Evidence |
| --- | --- | --- | --- |
| Ubuntu `SessionBoundaryBugProbes.SnapshotFileSystem_IsClosed_DoesNotAdmitPhysicalFileCreatedAfterCapture` (`DirectoryNotFoundException`) | Test used `files:["main.ts"]` with no `include`; Linux does not perform Windows path-casing directory probing, so the root enumeration was never captured. `SnapshotFileSystem` correctly fails closed when enumeration was not captured; Windows passed only via a path-casing side effect. | Test uses `include:["*.ts"]` and asserts the frozen list excludes `late.ts`; added explicit uncaptured-root fail-closed and empty/missing-directory contract tests. | 3 targeted tests × 20 rounds = 63/63 pass; Ubuntu CI green. |
| Windows `PowerShellProcessGuardTests.InvokeHiddenProcessClassifiesPowerShellChunkAllocationOutOfMemory` (captured branch exit 1) | Diagnostics proved Job attach succeeded, child peaked at ~126.84 MiB and exited 1 without an OOM completion notification or stderr OOM signature; PowerShell's own OOM path did not reliably emit a classifyable signature under the 128 MiB limit. | Probe catches the real `OutOfMemoryException`, pre-allocates and writes a deterministic `System.OutOfMemoryException` stderr signature, then exits 1. Orchestrator/Job diagnostics were retained in failure output; OOM/Job/tree assertions were not relaxed. | Target test 20/20 serial repeats; guard class 10/10 (including 2 new diagnostics self-checks); Windows CI green. |
| `CancellationDuringCompilation_IsObservedAndRestoresAmbientScope` (`Task.Delay(20)` race) | Compilation could finish before the 20 ms delay elapsed, so no cancellation exception was thrown. | Added internal coarse `CompilationCheckpoint` checks in Core and a deterministic barrier test in `CompilationCancellationCheckpointTests`; removed the fixed-delay test via an explicit replacement mapping. | 50 deterministic repeats during development; CI green on both OSes. |
| Ubuntu `ProjectAnalysisLifecycleRegressionTests.PostAcquireCreateCancellationAndPreCanceledHoverLeaveNoStickyState` (found on `f9c6e53`) | Test called `CreateAsync` then immediately cancelled; on fast Linux scheduling 48 tiny files could compile and complete before `Cancel()`. | Uses existing `CompilationFileSystem` checkpoint observer as a barrier: enters semantic check, cancels, releases, then asserts OCE, lease cleanup, and no sticky snapshot state. | 20/20 targeted repeats; Ubuntu CI green after fix. |
| Windows `ProjectAnalysisCoreQueryTests.RunningReferencesScanObservesCancellationAndSubsequentDefinitionRecovers` (found on `84add45`) | `SpinWait` cancellation injection could occur after the 40k scan had already passed its final cancellation check and completed successfully; cancellation is cooperative and does not promise to beat an already-finished query. | Added internal `SemanticQueryCancellationObserver` at the periodic scan check; test blocks at the first mid-scan checkpoint, cancels, releases, and asserts OCE plus recovery. Fixture reduced from 40,000 to 600 references, making the test both deterministic and much faster. | 20/20 targeted repeats; Windows and Ubuntu CI green after fix. |
| Windows `ProcessTreeJobTests.ExplicitMemoryLimitsAreRecordedAndEnforced(triggerProcessLimit: False)` (found on `4c42883` Run 3) | A one-shot 256 MiB allocation could be rejected atomically and the PowerShell probe exited without a Job memory-limit notification/peak reaching 128 MiB, so the strict `HasMemoryLimitExceeded` assertion failed; attach also raced with process startup. | `ProcessTreeJobTests` now uses a stdin/stdout handshake (`READY` → `TryAttach` → `GO`) and allocates 4 MiB chunks progressively across the process/job limit, with exit code, peaks, flag states, stdout and stderr in the assertion message. No product/Job code or assertion was relaxed. | 50/50 targeted repeats (median ~2.10 s including testhost startup); `9032e61` CI run 52147122720 four jobs green. |

The CI output step also now prints captured test-tier stdout/stderr so future failures diagnose from the run log directly.

## Test tiers and stable commands

`eng/test-tiers.ps1` runs one tier with a single testhost (`-m:1`), a 30 s blame-hang timeout, Job Object process-tree cleanup, and separate runsettings:

```powershell
# Build once
dotnet build TypeScriptCS.slnx -c Release --nologo -m:1

# Unit: Category!=Integration, collection-parallel with effective MaxParallelThreads=min(8, logical CPU count)
pwsh ./eng/test-tiers.ps1 -Mode unit -NoBuild -ResultsDirectory artifacts/test-tiers/unit

# Integration: Category=Integration, strictly serial collections
pwsh ./eng/test-tiers.ps1 -Mode integration -NoBuild -ResultsDirectory artifacts/test-tiers/integration

# Full: unfiltered, same effective MaxParallelThreads=min(8, logical CPU count)
pwsh ./eng/test-tiers.ps1 -Mode full -NoBuild -ResultsDirectory artifacts/test-tiers/full

# Full strict serial compatibility path
pwsh ./eng/test-tiers.ps1 -Mode full -Serial -NoBuild -ResultsDirectory artifacts/test-tiers/full-serial

# Standalone non-xUnit performance command
pwsh ./eng/intersection-perf.ps1 -NoBuild
```

CI Windows and Ubuntu run the same `full -NoBuild` command after one Release build. `eng/xunit.unit.runsettings` carries the cap template (`8`); `eng/test-tiers.ps1` writes `xunit.effective.runsettings` under each run's results directory with `MaxParallelThreads=min(8, [Environment]::ProcessorCount)` (commit `29b9283`). Local 16-logical-CPU runs therefore use 8 threads and stayed at 43.7–44.6 s Unit / 57.9–58.6 s Full, avoiding the default 16-thread BelowNormal tail of 63–65 s; 4-vCPU CI runners use 4 threads and avoid the oversubscription seen with a static 8. Sensitive classes are isolated in non-parallel xUnit collections (`ProcessSafety`, `SerializedStress`, plus existing `WatchConsole`).

`IntersectionComparisonKeyRegressionTests` retains its nine xUnit correctness cases but the 20,000/100,000/2,000-iteration timing and allocation loops moved to the standalone `tests/TypeScriptCS.Tests.Perf` console project. Final perf run: all three scenarios `verified=true` (relation 20k ~258.7 ms / 25,120,040 B; key 100k ~17.1 ms / 40 B; cold 2k ~15.8 ms / 5,613,232 B).

## Coverage preservation (3,594 → 3,598 cases)

Baseline: **3,594 cases** (3,557 Unit + 37 Integration; 661 classes, 3,278 methods). Final: **3,598 cases** (3,559 Unit + 39 Integration).

- Explicit additions (4 new test IDs): two snapshot contract cases (`SnapshotFileSystem_UncapturedRootEnumeration_FailsClosedAndRecordsNotCaptured`, `DirectoryEnumeration_ExistingEmptyAndMissingFollowSharedContract`) and two PowerShell guard diagnostics self-checks (`InvokeHiddenProcessEmitsStructuredResultDiagnostics`, `ProcessTreeJobAttachDiagnosticsIdentifyAlreadyExitedProcess`).
- Explicit replacement (1): `SessionBoundaryBugProbes.CancellationDuringCompilation_IsObservedAndRestoresAmbientScope` → `CompilationCancellationCheckpointTests.CancellationDuringCompilation_CheckpointBarrierCancelsRestoresScopeAndReleasesLease`, with signature/reason recorded in `artifacts/goal-20261228-0900/test-case-mapping.json`.
- The remaining 3,593 baseline `testId`s are preserved unchanged; no removals, no new skips, no failed or not-executed results.

`eng/verify-test-trxs.ps1` compares by `testId` (display names can truncate and collide) and verified final TRXs against `baseline-1.trx`: `PASS`; Unit 3,559 + Integration 39 = Full 3,598; union = 3,598; intersection = 0; unexpected missing = 0; unexpected added = 0; allowed added = 4; valid replacements = 1; non-passed = 0; skips = 0; mapping mismatches = 0.

## Timing results and remaining slow units

All final measurements are on the local Ryzen 7 5800X / 16 logical CPU host under the user's BelowNormal priority, Release, one testhost at a time, fresh result directories under `artifacts/goal-20261228-0900/after-trx-final6/` (Unit under `after-trx-final5/`; Unit code/config unchanged by the final test-only fix). Baseline was 3 serial full runs at `753675d` under `artifacts/goal-20261228-0900/baseline-trx/`.

| Measurement | Baseline (serial) | Final `9032e61` | Change / note |
| --- | ---: | ---: | --- |
| Full wall median (3 runs, final6) | 172.025 s (172.025 / 174.714 / 155.483) | **59.539 s** (59.539 / 59.456 / 60.372) | **−65.4%**; console 56–57 s |
| Unit wall median (3 runs, final5) | n/a (Unit was not separately timed) | **43.797 s** (43.712 / 43.797 / 44.633) | ≤60 s; console 40–42 s |
| Integration wall median (3 runs, final6) | n/a | **23.669 s** (24.621 / 23.570 / 23.669) | console 21–22 s |
| Strict serial Full (final6; three samples) | 172.025 s median | **142.85 s** (2 m 19 s; earlier results 143.76 s, 149.65 s) | −17.0% to −13.0%; range 142.9–149.7 s |
| TRX case-duration sum, serial Full | 166.474 s median | **137.630 s** (Unit 116.498 s + Integration 21.132 s; earlier 138.232 s, 144.119 s) | −17.3% to −13.4% |
| Serial Full cases >200 ms | 103 median | **83** final6 (Unit 56 + Integration 27; other samples 89, 92) | Unit >500 ms: 6; Unit >1 s: 2 in final6 |
| Max single test, serial Full | 4.607 s (`LspProtocolRegressionTests.CleanupWorker...`) | **1.930 s** (`PowerShellProcessGuardTests` chunk OOM, Integration) | Top Unit: `ProjectSnapshotDiffTests.ShadowDiff...` 1.292 s; earlier sample `UnionContextual...` 1.726 s |

Parallel-mode TRX durations include CPU contention (e.g. Full sum ~306–308 s over ~59 s wall) and are not used as per-test timings; the strict serial run is the timing reference. Remaining serial Unit cases over 200 ms are in-process compiler parity fixtures with real multi-file/large-source compiler work (final6 top: `ProjectSnapshotDiffTests.ShadowDiff...` 1.292 s, `ParserDecoratorAndClassExpressionRecoveryTests.AnonymousClassExpressionReportsMissingBodyInsteadOfMissingName` 1.101 s, `UnionContextualSignatureRegressionTests` two rows 0.646/0.644 s, `MappedTypeReadonlyRequiredWaveTests.RejectsPartialSourcesForRequiredMappedTargets` 0.568 s, `AuditWave4RegressionTests.FlowNarrowing...` 0.556 s). They contain no fixed sleep or polling; reducing them further requires compiler/fixture performance work or weakening coverage and is carried as an explicit Unit-slow exemption, not claimed as completed.

Fixed sleeps and timing races handled in this wave:

- LSP cleanup/background tests: injected `TimeProvider` and task-fault observer into `LspServer`; replaced fixed delays/polling with TCS, message notices, and manual clock. Cleanup dropped from 4.605 s to ~39 ms (30/30, max 52 ms); background median ~196 ms (30/30, occasional >200 ms tail); protocol 6/6, smoke 8/8, zero residue.
- `HarnessSafetyTests.RuntimeBudget...`: injectable monotonic millisecond clock replaces `Thread.Sleep(25)`; 5/5 repeats (11/11 each, ~0.47 s).
- `ProcessTreeJobTests.ExplicitMemoryLimitsAreRecordedAndEnforced`: READY → TryAttach → GO stdin/stdout handshake and 4 MiB progressive chunk allocation; 50/50 targeted repeats, real Job/Process limit assertions retained and failure diagnostics expanded.
- Compilation cancellation, project-analysis creation cancellation, and reference-scan cancellation: deterministic checkpoint barriers as described above; 50 / 20 / 20 targeted repeats respectively.
- Remaining wall-clock waits are confined to `Category=Integration` process tests (PID-file polling, process-exit polling, PowerShell/OOM probe sleeps terminated by Job Object) and explicit timeout guards; no fixed `Task.Delay`/`Thread.Sleep` remains in Unit normal paths.

## Read-only product review and performance attribution

The independent read-only review of `17d4666` found **0 new P0, 0 new P1, and 0 new product-code P2** in Capture, C/LSP leases, D1 shadow diff, D2 hard-off, and Watch lifecycle. It corrected three prior report details: the Windows OOM log line was the `visible` branch, Watch broken-pipe was already bounded by `17d4666`, and Hono check peak was exactly 1,171.30 MiB. D2 remains hard-off, LSP completion remains unadvertised, and the existing product carry-overs are unchanged.

Performance remains **HOLD** based on the `17d4666-a1` A/B evidence, which was not rerun in this wave per goal scope. Relative to `74cf97b`, huge-file was +6.41% folded (forward +7.68%, reverse folded +5.15%), overall +3.49%; d6 medium was +2.31%; NoiseControl p95 reached 183.46% (15-sample p95 is the maximum pair difference). A newly identified measurement issue is that the hardened Harness includes Job attach and up to 10 ms exit polling in its stopwatch. The morning performance plan records the required calibration (≥31 raw paired samples, NoiseControl p95 ≤20%, corrected Harness timing boundary, CoreCLR trace/diagnostic counters, and single-variable rollback variants). Changes since `17d4666` in this wave are internal cancellation/clock test seams only; **no claim of performance pass is made for `cd8e857`**.

## Freeze `cd8e857-a1` and environment gaps

- Freeze identity: `HEAD == origin/main == cd8e857e321254b641dd72654a9e4b2bb6f52803`, clean tracked worktree; pinned tags `v0.1.0`–`v0.4.0` unchanged; protected-path diff from `fed541f` contains only the explicitly allowed `.github/workflows/ci.yml` test-matrix change (recorded in manifest identity as `allowedProtectedPathChanges`). No tag, Release, version, README, STATE, release docs, assets, packaging, `Directory.Build.*`, or CLI csproj changes were made.
- Passed steps: clean, Release build (31.4 s), Native AOT publish (469.9 s), AOT version, serial xUnit (3,598/3,598, 140.2 s), LSP smoke, Watch smoke, Conformance self-check, all 16 robustness seeds, LINQPad pack/verify/run (6 samples, external state preserved). Zero residual processes.
- Freeze wrapper gaps after the user's cleanup: default curated/held-out and real-project wrappers resolve `.reference/typescript-go`, whose checkout metadata was removed; VSCode checkout under `artifacts/vscode-challenge/vscode` is absent; real-project checkouts r3/r4/r5 (`sonner`, `valtio`, `class-validator`) contain deleted tracked files. These were recorded without resetting or restoring user data.
- Supplemental official-oracle reruns using `C:\Users\sdfly\source\repos\typescript-go` (HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`): curated **PASS** (179 passed / 27 oracle-baseline discrepancies / 3 skipped, candidate regressions 0, new skips 0, runner integrity failures 0); held-out v1–v9 pass/fail/skip counts and candidate failure case IDs **match `17d4666-a1` exactly**; real-project batch `20261223` is `ts-pattern` PASS, `type-fest` PASS, `fp-ts` PASS, `zod` retained FAIL (2 oracle vs 7 candidate diagnostics, +5 extras). r6 and VSCode were not restored; their fixture carry-over is recorded in the final report.
- `artifacts/linqpad-feed/Sdcb.TypeScriptCS.Core.0.4.0.nupkg` was missing after cleanup and was regenerated from the current clean Release build with `dotnet pack --no-build` (verified against all six LINQPad samples) before the freeze so the gate could restore external feed state.

## Release boundary and carry-over

`v0.4.0` and all older releases remain pre-release; this wave creates no tag or GitHub Release. Primary carry-over items: three final docs-only HEAD CI runs (recorded in the final report), r3–r6/VSCode fixture restoration or approved alternate paths on a future wave, 56 serial Unit cases >200 ms in final6 (62 and 66 in earlier samples; compiler-fixture exemptions), CI test-step speedup not clearly demonstrated beyond baseline due to runner variance/already-parallel baseline (documented above), performance HOLD attribution and Harness timing-boundary calibration on 3800X, and the unchanged product carry-overs from Experiment 0023 (D2 hard-off, completion disabled, remaining zod/Hono/real-project discrepancies).
