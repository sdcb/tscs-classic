# Experiment 0118: compJoin — completion2 + protoB combined integration

Date: 2026-12-31 (Asia/Shanghai), night 1231 / compJoin
- Night9 migration: **Accepted and integrated as `6da1d32`.** Source evidence remains read-only under `../n31-compJoin/artifacts/night/compJoin/`; fresh independent night9 probes are under `artifacts/night/night9/compJoin/`; combined acceptance is Experiment 0120.

- Status: **Accepted combined candidate; integrated as `6da1d32`; night9 independent probes PASS.** No commit,
  push, release, version/deployment change, network access, subagent, cross-thread message, goal,
  cleanup/deletion, old-evidence rewrite, full xUnit run, or formal performance claim was made.
- Base: clean mainline `night/n31-compJoin` at
  `4cb98847206a8ec6112f151749fd00f9a6fe9e70` (`4cb9884`). Fixed oracle context: Go
  `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; read-only main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only candidates: `../n31-completion2` (completion2 Experiment 0090) and
  `../n31-protocolA` (protocolA Experiments 0091–0092 / protoB). Both were based on older
  `c771659`, so branch-range diffs were rejected as a merge method; only their working-tree net
  changes were inspected and semantically reapplied to the current mainline.
- Independent evidence: `artifacts/night/compJoin/{inputs,baselines,outputs}/` in this worktree.
  Shared Night5 sequences/projects and the copied long-form probes are read-only inputs; generated
  TRX, JSON and logs remain under `outputs/`, WarmLab cold controls under each
  `outputs/warmlab-*/tscs/cold`, WarmLab Go baselines under `baselines/warmlab-*/go`, and the
  copied pre-change stage baseline under `baselines/`.

## Combined architecture

### completion2: same-generation prepared graph reuse

`Compiler.CaptureProjectGraph` now returns a `CapturedProjectGraph` capture instead of
discarding work after observation. The capture keeps the unbound `ModuleGraph`, original
parse-error module count, referenced-library list, triple-slash reference edges and pending
diagnostics, and deferred parse-grammar diagnostics. This adapts completion2's graph reuse to the
night5 `joinedB` capture path without sacrificing any mainline observation:

- `ProjectSnapshot.UpdateForIncrementalGraph` passes the captured graph through
  `IncrementalGraphCapture.Supported` while retaining pinned-global eligibility, augmentation
  edges, `ReplayMissingQueries`, reference-type edges, command-line option forwarding and
  graph-only snapshot isolation.
- On an ineligible same-generation `parse-errors` result (and no generation mismatch),
  `SemanticIncrementalSession.FullFallbackFromCapturedGraph` compiles the already captured graph
  through `Compiler.CompileProjectFromPreparedGraph`. `CompileProjectCore` skips a second
  `ModuleGraph.Build` and triple-slash re-expansion while still creating a fresh binder, checkers,
  diagnostics, stats, result and detached diagnostic cache for the new generation. No semantic
  object, checker, symbol or diagnostic bag crosses a generation or snapshot boundary.
- Cancellation, query-escape (`NotCapturedQueryCount != 0`), disposal and query-preparation
  failures fail closed to the original fresh full fallback or dispose the captured snapshot.
  `LoadedLibraryAttribution` reconstruction is retained on both the new prepared path and the
  ordinary `FullFallback` path.

### protoB: demand-gated syntax-error query capture

`LspServer.StartQueryRequest` records the real query frontier through
`ProjectSession.RequestQueryAnalysis`; `AcquireAnalysisAsync` also records demand for direct
callers. `ProjectSession` passes a per-sequence predicate through
`SemanticIncrementalSession` and `ProjectSnapshot` into `CompileProjectCore`. The predicate is
evaluated after graph construction and immediately before `BindModules`, so a query that arrives
while the graph is being captured can reuse the same diagnostics compilation. Only real LSP
`--incremental-local` queries enable this path; default LSP, Watch, `IncrementalObserver` and
diagnostics-only callers pass no demand predicate and never request query recovery.

When demand is present on a blocking-syntax-error snapshot, `CompilationQueryCapture` attaches a
compile-scoped `SemanticQueryRecorder` before binding, fills the existing query-recovery path,
and publishes a detached immutable `SemanticQueryIndex`. `ProjectAnalysis.CreatePrepared` takes a
snapshot lease and uses the captured diagnostics/index without a second compile.
`ProjectCompilationOutcome` owns the prepared analysis until publication; cancellation or
supersession disposes unpublished analysis/snapshots through `DisposeUnpublished`; active leases
keep the old generation alive. Queries arriving after binding retain the existing lazy
`ProjectAnalysis.CreateAsync` fallback.

### Checker-entry accounting without masking real work

`CompilationFileSystem.UseQueryIndexRecovery()` marks checker entry used only to build the optional
query index. `SemanticCheckEntryCounter.Observe` ignores checkpoints inside that scope, while raw
`CompilationCheckpoint` observers and cancellation still see them. Thus the combined result can
fold query recovery into the diagnostics capture without inflating the diagnostic checker contract:
raw `SemanticCheckEntry` remains observable, but `SemanticIncrementalStats` reports the same cold
diagnostic entry count.

## Rejected or incompatible approaches

1. **Applying the candidate branch-range diffs directly.** Both candidate branches were based on
   `c771659`; `git diff 4cb9884..candidate` showed hundreds of deletions of night4/night5 Watch,
   recursion and `joinedB` work. Those were rejected; the net working-tree changes were merged
   semantically into `4cb9884` with `apply_patch`.
2. **completion2's intermediate recapture-only shortcut.** Skipping only the second
   `ProjectSnapshot` recapture while still recompiling from scratch left two `ModuleGraph` builds.
   Reusing the same-generation unbound graph is the accepted form.
3. **protoA Experiment 0091 eager query preparation.** Running syntax-error query recovery on every
   diagnostics capture made Watch/observer generations without any query pay query work and
   inflated diagnostic checker-entry telemetry (the review counterexample failed 22/3,544 observer
   assertions, e.g. 13 modules reporting 25 entries instead of 12, and WarmLab `connected`/`components`
   parse-error steps showing 9/7 instead of 4/3). ProtoB's demand gate plus query-recovery accounting
   scope replaces that eager design.
4. **Reusing the graph without carrying its deferred state.** The night5 capture already extracts
   deferred parse-grammar diagnostics and expands triple-slash type references for observation.
   Replaying that graph without preserving those diagnostics/edges would lose grammar-only or
   type-directive outcomes. `CapturedProjectGraph` therefore carries them and the prepared compile
   consumes them once instead of re-parsing them.
5. **Immediate GC judgment in the first memory-probe harness run (`r2`).** The first probe retained
   five weak references because completed async task/state-machine frames still rooted the final
   generation at the GC point. Adding a quiescent `await Task.Delay(10)` before collection (`r3`)
   yielded zero live references and a flat heap; both `r2` failure evidence and `r3` pass evidence
   are retained.

## Verification

All commands used offline restore from the local NuGet cache and single-node MSBuild
(`-m:1 -nr:false`, `BuildInParallel=false`, shared compilation disabled). No performance samples
were recorded.

### Build and targeted xUnit

- Release build of the test project and all referenced Core/Cli/LSP/Watch/Harness assemblies:
  **0 warnings / 0 errors**.
- New combined core cohort
  (`ParseErrorFallback_*`, prepared-analysis/no-query LSP Facts, real-stdio incremental-local
  cancellation): **5/5** TRX `outputs/trx/focused-new-features.trx`, SHA-256
  `62A801F4831EEEA5302C28562C44BB04B16925B61A3E0DBBAA3045242FDC0D3D`.
- Integrated relevant cohort (semantic session/local/joinedB/stress probes, dependency planner,
  Host syntax reuse, LSP incremental diagnostics, ProjectAnalysis lifecycle/cancellation/core
  queries, LSP snapshot consistency, Watch follow-up/CLI/incremental): **180/180** TRX
  `outputs/trx/targeted-integrated-cohort.trx`, SHA-256
  `5E8AAC9B33F6B8BC8ADE3250D98231E5BF0559AF14BBDF0FB078482790FA00D9`.
- Additional Watch safe-emit/internal-inference/component-cast cohort: **20/20** TRX
  `outputs/trx/targeted-watch-extra.trx`, SHA-256
  `8A2F704DDE529D2020AD03695AB3BE79607B849866EB0F23246D07938A841564`.

### Deterministic stage counts

Probe inputs: copied protoB `StageCountProbe` plus two-module fixture under
`inputs/StageCountProbe` and `inputs/fixtures/protocol-probe`. Pre-change baseline: copied
`protoA` prechange JSON `baselines/stage-count-prechange.json`. Candidate output:
`outputs/stage-count/stage-count-candidate.json`, SHA-256
`B083BA9B01CD81BAB78589E2ECAB70AEB7AECD278DBDD99784C18992219A7EF5`.

| Scene | Counter | Pre-change baseline | Combined candidate |
| --- | --- | ---: | ---: |
| No-query broken diagnostics-only | raw `ModuleGraph` / `ModuleBind` / `BundledLibraryLoad` / `SemanticCheckEntry` / `TopLevelStatements` | 16 / 28 / 10 / 1 / 0 | **8 / 28 / 10 / 1 / 0** |
| Demand-merged immediate completion | raw checkpoints | 24 / 56 / 20 / 4 / 2 | **8 / 28 / 10 / 3 / 2** |
| Demand-merged completion | project semantic entries (pre-change raw baseline / candidate diagnostic stats) | 4 | **1** (cold diagnostic contract) |
| Completion after publication / query delta | all five raw checkpoints | 8 / 28 / 10 / 3 / 2 | **0 / 0 / 0 / 0 / 0** |
| Repeated completion on same snapshot | all raw checkpoints | 0 | **0** |
| Clean restore control | `ModuleGraph` / `ModuleBind` / `BundledLibraryLoad` / `SemanticCheckEntry` | 8 / 28 / 10 / 2 | **8 / 28 / 10 / 2** |

The two independent savings compose: completion2 removes the fallback graph recapture (`16→8`
no-query) and protoB folds the demanded query index into that single reuse compile, so immediate
completion needs only **8** graph builds and **28** binds while raw query-recovery checkpoints stay
visible and diagnostic stats stay at 1. Diagnostics (`TS1003`, range 13:8–13:9), labels
`active,id,name`, two pre-response diagnostic notifications, and repeated-query zero checkpoint
behavior all match baseline.

### Observer 320-step suites

- `semantic-suite --long-steps 320 --seed 20261230`: **6 scenarios / 345 generations /
  3,477/3,477 assertions**, skipped **1,015**, checked **2,814**, fallback generations **170**;
  report SHA-256 `A8C68ACD12BC8B2A34A9ECA0AFB5E46A94F3863B3C771B37DB4E917348F736F6`.
- `semantic-local-suite --long-steps 320 --seed 20261230`: **7 scenarios / 351 generations /
  3,544/3,544 assertions**, skipped **2,626**, checked **1,898**, fallback generations **102**;
  report SHA-256 `EADFAFA2E0CE06DD7F9C8CDA43705BB77838FB2014F97416BA501B549D76F703`.
- Both match Night5/protoB counts, including real observed checker entries; no-query
  `SemanticIncrementalSession`/observer callers pass no demand predicate.

### WarmLab and real stdio protocol

- WarmLab self-test: **26/26** checks PASS; report SHA-256
  `49F2C35DCBE15DFF72972A9A823FCD024D502B8E5DF0A286151EEF497CB2A084`.
- `two-module --incremental-local` (1 functional round, `go-first`, no GC probe): **PASS**,
  single process per server, timeout guard reclaimed resources, completion/signature/definition
  and cross-project diagnostics matched; summary SHA-256
  `6EBC031F02CEC4EFD9D7CF67041BF41790C97B86E2069D78C3E3E23F7222B9D3`.
- `connected --incremental-local`: **PASS**, 13/13 telemetry validations, 8/8 cold controls;
  parse-error fallback `FullRebuild/GraphCaptureUnsupported:1`, `checked=5`, diagnostic
  `entries=4` (matching cold), recovery `SessionIneligible:1` `entries=5`; summary SHA-256
  `E63CC54934C17ACF91CCDF8CF1E0CFBCD7F29F3BD8916CA127847B2D88F269C0`.
- `components --incremental-local`: **PASS**, 14/14 telemetry validations, 10/10 cold controls;
  parse-error fallback `checked=4`, `entries=3`, recovery `entries=4`, local reuse resumed and
  both components restored; summary SHA-256
  `4B45CE2A0AAEE72E5FF6D2D6DA59D6767F7039FC18DBDC07BF6AC4B30D990C2F`.
- Real stdio completion script: **23/23** checks PASS (`outputs/lsp/completion.json`, SHA-256
  `8C9504C28C8EEB881E470C53A9F8E388928CFABB945E936EA514B1EE15E476A4`); signatureHelp:
  **20/20** PASS (SHA-256 `2672D89B7F337AC5697D03E56A2E6662B63FA97858F095F05CB2DD7B5D407210`);
  LSP smoke: all **8/8** groups PASS including out-of-order versions, concurrency/cancel,
  duplicate request replacement, lifecycle, abrupt EOF/truncation and overlay diagnostics.

### Hono / Vue real incremental comparison

`inputs/joinedC` contains the copied runnable acceptance probe; it ran against the read-only
main-tree R6 Hono/Vue work projects and Night5 adversarial sequences. Summary:
`outputs/joinedC-hono6-vue2/summary.json`, SHA-256
`A8A6471E36F5CF520E3063F618653731D9E14B862E3354F5AE78907823A8A13C`.

| Scenario / gen | Decision | Cold/warm diagnostics | Library order | Warm checker P/B/T | Checked/skipped | Local reuse |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| Hono 0 | Baseline | 53/53 equal | 47/47 | 157/47/204 | 266/0 | false |
| Hono 1 | Incremental | 53/53 equal | 47/47 | 21/42/63 | 21/245 | true |
| Hono 2 | Incremental | 53/53 equal | 47/47 | 1/31/32 | 1/265 | true |
| Hono 3 | Incremental | 53/53 equal | 47/47 | 1/11/12 | 1/265 | true |
| Hono 4 | Incremental | 54/54 equal | 47/47 | 156/47/203 | 156/110 | false |
| Hono 5 | Incremental | 53/53 equal | 47/47 | 156/47/203 | 156/110 | false |
| Vue 0 | Baseline | 42/42 equal | 36/36 | 127/36/163 | 259/0 | false (conservative eligibility) |
| Vue 1 | FullRebuild / SessionIneligible | 42/42 equal | 36/36 | 127/36/163 | 259/0 | false |

Every per-generation field above matches the Night5 `joinedC/hono6-vue2` baseline summary
(decision, eligibility, diagnostics, library count/order hash, checker callbacks/stats,
checked/skipped, local reuse and fallback), and all real callback totals equal session stats.

### Error-recovery memory boundary probe

Independent probe source is `inputs/MemoryBoundaryProbe`; `r3` output is
`outputs/memory-boundary/report-r3.json`, SHA-256
`AA13F946D7CF47692A56E326CA583E5F31B42F404ED6222C89A5D058357C51FC`.

- 12 warmup + 96 stress alternating syntax-error/recovery generations, **12** periodic exact
  cold-parity checks, **27** prepared-query analyses, **81** no-query generations; all diagnostic
  checker-entry assertions stayed at the cold contract (`1` for the two-module broken snapshot).
- A synthetic `OutOfMemoryException` at `ModuleBind` propagated cleanly, restored the syntax-cache
  ambient scope (`CurrentSyntaxCache == null`), and the next generation recovered with
  `parse-errors` semantics.
- After disposing every generation/session and forcing GC, **0/167** weak references remained
  alive; managed heap moved from 859,280 B to 782,608 B (**−0.07312 MiB**, within the 16 MiB
  bound). `r2` report (`9EFA15043F132423CB132003BFB9B7723E9BE60BEECA1F65A4B4C7633C255021`)
  and its log/work tree are retained as the rejected harness-timing iteration.

## Evidence hashes

The complete selected manifest is `artifacts/night/compJoin/SHA256SUMS.txt`; key hashes are
included above. Logs and generated build outputs remain separate under `outputs/logs` and
`outputs/build`; inputs are under `inputs/`; Oracle/WarmLab Go and pre-change baselines are under
`baselines/`.

## Boundaries and remaining

- This integration preserves the existing conservative bounds: Vue remains ineligible at
  `unresolved-or-dynamic-edge`; parse-error generations still require a full fresh diagnostic
  compile, now without rebuilding the already captured graph; a query arriving after binding
  uses the lazy analysis fallback.
- No project-name special case, full xUnit run, AOT publish, formal timing/GC heap claim,
  push, release, version/deployment change, network access, cleanup/deletion or old-evidence
  modification occurred. Full correctness/AOT gates remain for the integration owner.
