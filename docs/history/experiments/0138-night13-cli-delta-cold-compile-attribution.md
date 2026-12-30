# Experiment 0138: night13 cliDelta — CLI cold-compile attribution and withdrawn AsyncLocal mirror candidate (rejection material)

- **Night13 migration:** docs-only rejection material renumbered from 0129 to 0138; the `ThreadStatic` mirror candidate in this record is withdrawn/rejected by Experiment 0139 and **no source or test change from cliDelta was integrated**; source evidence remains read-only under `../n31-cliDelta/artifacts/night/cliDelta/`; combined gate is Experiment 0141.
Date: 2026-12-31 (Asia/Shanghai)

- Worktree: `C:\Users\sdfly\tscs-workspaces\n31-cliDelta` on `night/n31-cliDelta`,
  clean starting HEAD `d83e061` (source-equivalent to longPair candidate `063e405`; the only
  difference is the combined-gate documentation commit). No commit, push, release, version,
  deployment, cleanup, network, subagent or cross-thread-message action was performed.
- Pinned oracle verified read-only: Go `C:\Users\sdfly\source\repos\typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree
  `C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **localized deterministic shared work; one safe single-file source candidate retained
  with deterministic contract counts, targeted tests and real-project check evidence only; no
  wall-clock or formal performance claim.** Full xUnit was not run.

## Long-pair signal and its limit

Read-only `../n31-longPair/artifacts/night/longPair/report.md` compared fixed dawn3 AOT
`681BD0E1…B36352C6E` (source `f82cd8a`) with fixed night11 r11 AOT `6ED6F9A8…54D8D7DC`
(source `063e405`). The formal verdict is **FAIL** (`structural 0 / noise 3 / divergence 0 /
point 4 / ci 4`): folded `medium` 1.024592, `declarations` 1.032844, `huge-file` 1.026602,
`compile3` 1.028007; reverse NoiseControl p95 relative was 43.4106% for Medium and 35.1066% for
Declarations against the 20% limit (median relative 1.7378% / 2.9554%). All 1,316 A/B pairs were
structurally equivalent with zero non-version diagnostics and no timeout.

This is a real but noisy compile regression signal, not a precise 2.8% attribution. It cannot be
assigned to one commit or one source path without a quiet formal A/B; no sample or threshold was
changed and the run was not retried here.

## Alignment with 0079, 0082, 0121 and cliA

- Experiment 0079 / cliA targeted only `huge-file`'s simple object types and ordinary property
  names: median managed allocation fell from 72,142,032 B to 70,306,952 B (1,835,080 B delta),
  matching 16,384 cached simple types and 32,768 annotation properties. It did not claim timing
  and did not cover `medium` or `declarations`.
- Experiment 0082 is the logical-AND definitely-falsy correctness fix. Its speedDesign namesake
  process-global `_ambientScopeCount == 0` shortcut was rejected in 0121 after inherited
  `ExecutionContext` counterexamples returned `(False, False, False, False, 0, 0)` instead of
  `(True, True, True, True, 2, 2)`. That global-count idea must not be revived.
- Experiment 0121 retained only semantically equivalent per-call consolidation and preserved
  checkpoint counts **2708 / 1330 / 1348** for `huge-file / medium / declarations`. The default
  one-shot CLI still executes the same cancellation checkpoints and observer→token ordering.
- This round confirms the shared timing-side cost is not duplicate file parsing: a compile-time
  wrapper observed exactly one read per distinct source path (`64/64`, `65/65`, `1/1`), with zero
  duplicate read paths in all three inputs. Loading a project and compiling it also showed zero
  duplicate reads (`65`, `66`, `2` distinct paths for `92`, `93`, `29` total file API calls).

## Deterministic localization

Independent copies of the three fixed benchmark candidates are under
`artifacts/night/cliDelta/inputs/{medium,declarations,huge-file}` with tree hashes identical to the
main-tree originals (`evidence/input-manifest.json`). The probe ran with
`DOTNET_PROCESSOR_COUNT=1` so thread-local allocation counts were not split across workers; its
contract counts are independent of that setting.

| Workload | Modules / statements | Checkpoints before and after | Compile read paths | Load+compile file API calls | `State.Value` reads avoided at changed call sites |
| --- | ---: | ---: | ---: | ---: | ---: |
| `medium` | 64 / 3,072 | 1,330 | 64 / 64 | 92 | **1,422** |
| `declarations` | 65 / 3,075 | 1,348 | 65 / 65 | 93 | **1,441** |
| `huge-file` | 1 / 16,384 | 2,708 | 1 / 1 | 29 | **2,737** |

The four internal library/query snapshot collections are empty on all three workloads
(`InitialLoadedLibraryFiles`, `ModuleLibraryQueries`, `LoadedLibraryFileDependencies`,
`QueryLoadedLibraryFiles` are all zero). Empty snapshot copies are therefore deterministic dead
work for one-shot CLI, but the objects are tiny and are not a credible standalone explanation for
the long-pair gate. The dominant shared deterministic work is the unchanged checkpoint entry
count, which currently reads `AsyncLocal<AmbientState?>.Value` at every
`CheckCancellation` / `CheckSemanticCheckEntry` and every file API call.

## Retained low-risk candidate

Only `src/TypeScriptCS.Core/Session/IFileSystem.cs` (+20/−10) plus boundary tests
(`tests/TypeScriptCS.Tests/SessionBoundaryEdgeProbes.cs`, +91) are changed:

- `CompilationFileSystem.State` installs an `AsyncLocal` value-changed handler that maintains a
  `[ThreadStatic]` mirror of the current `AmbientState`. The BCL raises that handler when the
  logical flow's value changes, including when an `ExecutionContext` is installed or restored on
  a thread.
- `CheckCancellation`, `CheckSemanticCheckEntry` and the seven file APIs read the mirror. `Use`,
  `Scope.Dispose`, `Current`, `CancellationToken` and public observer reads continue to use the
  authoritative `AsyncLocal` value, so scope mutation and public contracts are unchanged.
- Checkpoint sites, strides, counts and observer→token order are untouched. No global active-scope
  count is consulted; inherited child contexts remain authoritative because the runtime invokes
  the handler on context switches. Four new Facts cover same-thread `ExecutionContext.Run`,
  explicit new-thread flow, parallel-worker flow, and suppressed-flow non-inheritance; the prior
  inherited-parent and unrelated-scope counterexamples remain in the same class.

Deterministic result: checkpoint counts remain exactly 1,330 / 1,348 / 2,708 and file API call
counts are unchanged, while the changed call sites replace **1,422 / 1,441 / 2,737**
`State.Value` reads with thread-local reads. Managed allocation totals are preserved as raw
diagnostics only; no stable allocation reduction was observed and none is claimed.

## Verification

- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`, local NuGet
  source): 0 warnings / 0 errors.
- Execution-context/cancellation/syntax/snapshot boundary cohort: **48/48 PASS**, TRX
  `artifacts/night/cliDelta/evidence/trx/cliDelta-execution-context-cohort-v3.trx` SHA-256
  `05FE8FC0E1B40503F125F869C1370389B519507D188005E8D1E24E52A9C1F417`
  (`SessionBoundaryEdgeProbes` 19/19, `CompilationCancellationCheckpointTests`,
  `IncrementalSyntaxReuseTests`, `IncrementalSyntaxReuseVerifierTests`,
  `ProjectAnalysisCancellationRegressionTests`).
- Host/snapshot lifecycle cohort: **26/26 PASS**, TRX
  `artifacts/night/cliDelta/evidence/trx/cliDelta-host-boundaries.trx` SHA-256
  `AFB833EA6D050E7EF647C57FAFE2A1C512910B42C60CC4729DADDE3F433D1CCF`
  (`HostSyntaxReuseTests`, `ProjectAnalysisLifecycleRegressionTests`,
  `ProjectSnapshotLifecycleTests`).
- Emit output parity against the pre-candidate r11 source: `medium` 128/128 files, `declarations`
  65/65, `huge-file` 2/2, **0 SHA-256 differences** (`evidence/output-equivalence.json`).
- Real-project check gate using the read-only night11 R6 work inputs in
  `../n31-integrate/artifacts/night/night11/runs/r11/r6-emit-default/work/runs/20261225-r6/emit/cfd554e042d04c9dad4133a1ad47838a/*/work/tsconfig.json` and `--noEmit`: Vue exit 2 / **42**
  diagnostics, Hono exit 2 / **53**, routing-controllers exit 0 / **0**, ts-essentials exit 0 /
  **0**, all identical to the frozen night11 R6 counts. Raw stdout/stderr and summary are under
  `artifacts/night/cliDelta/outputs/real-project-check/` (summary SHA-256
  `862F034E170CFD3AB4FCE7D9034CBBA90985A19EC9D35BADC08B34F6323FA9A2`). Runtime fields in that
  diagnostic summary are not performance samples and are not used for any timing claim.

## Rejected experiment and remaining work

- **Rejected and reverted:** replacing `BundledLibraryLoader.GoLibraryPriorityRanks` with
  `Array.IndexOf(GoLibraryPriorityKeys, key)`. Four of six baseline/candidate cold-allocation
  medians were unchanged, the other deltas were −9,288 B and +2,312 B with a +12,336 B steady
  disturbance in one rebuilt process, so no stable cold-path benefit was demonstrated. Raw
  candidate counts are retained under `artifacts/night/cliDelta/outputs/candidate-static-lib-rank/`;
  the source field was restored with `apply_patch`.
- **Not retained:** reducing checkpoint strides/counts or disabling observer scopes. Both would
  weaken cancellation granularity and the execution-context contract.
- The 2.8% long-pair signal remains unresolved as a precise causal share. This round found no
  duplicate parsing or large useless initialization shared by all three inputs; it retained a
  small, semantics-preserving deterministic read reduction. A quiet, independently pinned 3800X
  AOT A/B after integration, with the full correctness gate, is still required before claiming
  any wall-clock effect or regression clearance. Cross-platform/AOT execution of the new handler
  path also remains to be exercised by that gate; current evidence is Windows CoreCLR plus
  standard `AsyncLocal`/`ThreadStatic` behavior.

## Evidence index

- `artifacts/night/cliDelta/evidence/deterministic-summary.json` SHA-256
  `092B411737BE73ED16553EF1F7F2B2987EAEBECE531A76529BCD8ABB22047CE7`
- `artifacts/night/cliDelta/evidence/output-equivalence.json` SHA-256
  `D7F254B9D6318D125ED5A34A2699FDA01B0F4E3E596CDC81CB31FFE8D613CBA6`
- `artifacts/night/cliDelta/evidence/input-manifest.json` SHA-256
  `1ED3047EAA72444CF70CA84F4052D0D3DC0ADECAF29A588E9DDD74CDB331D3BD`
- `artifacts/night/cliDelta/evidence/provenance.json` SHA-256
  `173E5CA1681D04508CA87CE44C006DF570413C4BDB13BDAA6A28111B2956845E`
- `artifacts/night/cliDelta/scripts/DeterministicCompileProbe/` contains the reproducible
  allocation/checkpoint/file-read probe; inputs, baselines, outputs and evidence are separated.
