# Experiment 0023: Session C/D, LSP query leases, snapshot diff, and resource hardening

Date: 2026-12-27 (Asia/Shanghai)

- Starting baseline: `1c3fd915436395e9d45f658f9141dd80568da7a6`.
- Frozen product source under formal freeze `c9a0d26-a1`: `c9a0d26119345ac8467a0dc9f6914ba8a45462ee`
  (`HEAD == origin/main`; tracked worktree clean; tree `8637247684f7a650f2957c15b20605c9c1fd98c8`).
- Candidate identity at 15:20–15:25 +08: `HEAD == origin/main`, tracked worktree clean, tree `04ad1f0a65bc90a38033f5f7671cb14ff7293d7f`.

## Outcome and release boundary

The accepted candidate through `975493c` delivers capture preflight de-duplication and a diagnostics-only
snapshot path for LSP/Watch, snapshot-bound query leases for five advertised LSP query families with
completion disabled, shadow-only D1 snapshot diff, Watch lifecycle/external-dependency hardening, and
bounded process/Harness safety. D2 incremental reuse is design only and remains blocked. Formal freeze
`c9a0d26-a1` published the final clean Native AOT executable and pinned all four fresh Harness files (see
"Final frozen Native AOT and Harness pins" below). Two same-commit clean preflight publishes at `975493c`
were not byte-identical (linker timestamp, CodeView GUID, embedded PDB path), so the freeze does not claim
byte reproducibility: it takes the actual SHA-256 of its own fresh clean publish as the `AUTO` pin, passes
that pin to both gate wrappers, and rechecks it at closeout. Formal freeze `c9a0d26-a1` also completed the
full serial xUnit, curated, held-out, robustness, VSCode, real-project, LINQPad, and clean AOT gates. The
final manifest's top-level `passed` is `false` solely because both strict wrappers retain known exit-1
zod/real-project failures; the exact retained-only disposition is recorded below. The detached quiet 3800X
A/B later completed with integrity gates passed but produced unexplained >2% regressions and excessive noise,
so the final performance disposition is **HOLD**, recorded in "Final 3800X detached bidirectional A/B" below.

After the first `975493c-a1` A/B attempt exposed a fast-process Job-attach race in the hardened Harness,
commit `c9a0d26` changed only `tools/Harness/Program.cs` and `tests/TypeScriptCS.Tests/HarnessSafetyTests.cs`:
on Windows, a process that already exited before attachment is a completed run rather than an unavailable
Job Object; still-running Windows roots and non-Windows nonzero-limit runs remain fail-closed. The formal
freeze was therefore rerun from scratch at `c9a0d26` as `c9a0d26-a1`.
This is a narrow fix for the direct short-lived compiler workload, not a complete general process-tree
boundary: an already-exited Windows launcher could leave descendants it created before exit outside the Job,
and `ProcessTreeJob.TryAttach` collapses all failure causes to `null`, so post-hoc `HasExited` cannot prove
that exit was why attachment failed. The added test verifies the predicate truth table, not a real
exit-before-attach integration path or descendant-escape scenario.

- `v0.4.0` remains a pre-release at annotated tag object `502446c616b03e94a52c3bd679b1ee6bfbf93be4` -> commit
  `1f9f060984bf4e0558ef02517c6b03677aef3390`; Experiment 0023 creates no tag or Release.
- No version or protected release metadata changed: `git diff --no-renames --name-only fed541f..c9a0d26` has no
  match for `^(README|STATE|docs/releases|assets|packaging|\.github|Directory\.Build|src/TypeScriptCS\.Cli/TypeScriptCS\.Cli\.csproj)`.
  The independent release-boundary audit queried remote GitHub at 15:33 +08: all five releases `v0.1.0`-`v0.4.0`
  remain pre-releases, `v0.4.0` keeps tag object `502446c616b03e94a52c3bd679b1ee6bfbf93be4` and peeled commit
  `1f9f060984bf4e0558ef02517c6b03677aef3390`, and no wave-created tag or Release exists. Final manifest identity
  blocks at 16:18:29 and 16:32:07 +08 both confirm `HEAD == origin/main == c9a0d26119345ac8467a0dc9f6914ba8a45462ee`,
  a clean tracked worktree, the same five-tag snapshot `v0.1.0`-`v0.4.0`, the unchanged annotated `v0.4.0` tag
  object/commit above, and `protectedPathChanges=[]` from `fed541f1b04f2c312da5acc1f50531ed792fe082`. The final
  freeze script records `releaseAndRemote.githubReleaseState = UNKNOWN-not-queried-by-this-script`; it did not
  re-query GitHub, so the 15:33 audit remains the latest remote release check and night review rechecks it.
- The public API/static recheck at `975493c` is PASS: no existing public Core signature was removed or changed.
  Additions are capture-mode/diagnostics entry points, ProjectAnalysis/leases and query DTOs, and
  SnapshotDiffResult APIs; supporting observation types remain internal.
- `InternalsVisibleTo(tscs-watch)` is explicitly accepted for this wave. It gives the first-party,
  non-packable Watch tool compile-time access to Core internals solely for read-only snapshot observation
  projection; it adds no public API or second package. Narrowing/replacing it with a documented read-only
  projection remains pre-1.0 API cleanup. LSP stays internal to its non-packable tool with a test-only friend.
- API cleanup still owed: XML documentation for new public query/snapshot/lease members, a decision on
  converging `HoverRange` and `QueryRange`, and marking or removing the public experimental/partial
  `Completion*` surface before 1.0.

## Accepted changes

| Commit | Change | Accepted scope |
| --- | --- | --- |
| `736b074f390e` | Reuse final snapshot graph during capture preflight | Capture-dedupe: graph/validate 2→1, final-graph ModulePaths, A-1 parity retained |
| `963ed2458afe` | Coalesce watch notifications into bounded state | O(1) WatchEventQueue coalescing/overflow latch; later 568c830 consumes RequiresFullRebuild and both current branches full-refresh |
| `d395785cae9c` | Add snapshot-bound project analysis and query leases | C0 ProjectAnalysis, generation-local lease/query lifecycle, cancellation |
| `0ff6166d6807` | Serve snapshot-bound hover queries over LSP | C1 hover uses published snapshot frontier and serialized query lease |
| `3ef8528c9124` | Capture diagnostics-only snapshots in one pass | LSP/Watch one-capture/one-check path; default FullEmitInputs A-1 unchanged |
| `a7dcf1f4f960` | Add snapshot-bound definition references and rename queries | C v2 query families, `_compilation` removal, honest completion closure |
| `8b1823bc1fd8` | Release thread-static checker state after checks | Flow/strict/type-key thread-static cleanup and weak-reference recovery |
| `e511bcfe1635` | Add hover text for parameters and member access | Parameter/member hover ranges, UTF-16/CRLF/overlay handling |
| `acd82e9a6eb2` | Add shadow snapshot observation and diff | D1 read-only observation/diff, path-casing bypass, immutable metadata caches |
| `f3b6e163bffa` | Harden job and harness resource limits | Process/Job memory and time, OOM classification, descendant cleanup, explicit node.exe |
| `c6f896b70269` | Reuse cleared instantiation cache shells | Bounded TypeSymbol cache-shell reuse with references cleared |
| `76167b4c351a` | Wait for OOM probe PID handshake | Test-only deterministic OOM-probe handshake replaces fixed sleep |
| `516f4db3d229` | Fail closed on unsafe alias and override queries | C extended B1–B4: alias/override safety, JSDoc suppression, module-alias hover |
| `259a734ee66b` | Handle LSP query faults and duplicate request ids | Protocol validation, duplicate-ID single response, fault observation, precise gaps |
| `568c83021f68` | Keep external dependencies watched and bound watch output | Watch B1–B3/S1–S4 scope, races, root retry, closed-world formatting, broken pipe |
| `975493ca615c` | Add watch follow-up regression coverage | Seven permanent WatchFollowupRegressionTests and Ctrl+C/broken-stdout smoke coverage |
| `c9a0d2611934` | Handle Harness processes that exit before memory attach | Windows fast-exit predicate allows completed short runs; running roots and non-Windows nonzero limits remain fail-closed; adds one Harness safety test |

The aggregate `nextwave-clean-stack.patch` was not merged wholesale. Each accepted slice was rebased,
independently checked, and kept within its owning path/domain.

## Verification evidence

Evidence root: `artifacts/goal-20261227-0900/next-wave/verification/`.

**Integrated candidate check.** `tscs-head-975493c-integrated-verify.md` independently cloned `975493c` and ran
one Release build (**0 warnings / 0 errors**), focused serial xUnit **245/245 passed / 0 failed / 0 skipped**
across 24 classes, LSP smoke **8/8 groups**, Watch smoke `WATCH_SMOKE_PASS` (`snapshots2500=3`, `snapshots100k=2`,
peak growth 27.1 MiB), and Conformance selfcheck **36/36**. The 245 cases are ProjectAnalysis 27, ProjectSnapshot 58,
SessionBoundary 67, lifetime 13, LSP protocol 2, Watch regressions 16, safety 55, preflight 6, and parallel emit 1.
Residual process count and held testhost mutex were zero; this is focused integration, not the final full gate.

**Capture.** `tscs-capture-dedupe-verify-metrics.md` records **109/109** targeted tests,
`ModuleGraph.Build/Validate` 2/2→1/1 on Create/Update/Refresh, equal Files/ContentVersion/diagnostic digests,
`NotCapturedQueryCount == 0`, stable old snapshots, and zod 88-module parity. The synthetic final-graph fix
intentionally adds `node_modules/@types/late/index.d.ts` to ModulePaths (17→18) to match `CompileAsync`.
`tscs-capture-next-verify.md` records **123/123** targeted, **108/108** independent checks, LSP/Watch smoke
PASS, DiagnosticsOnly emit rejection without writes, overlay/old-snapshot isolation, and equivalent
Files/ModulePaths/diagnostic signatures against full checks. Default FullEmitInputs/A-1 preserves byte-identical
emit and handles emit-only positive inputs.

**C core and LSP queries.** `tscs-c-core-full-v2-verify.md` records **22/22** ProjectAnalysis tests, **70** raw
protocol checks, **80** concurrent/duplicate/shutdown requests, and **20,003**-reference cancellation recovery.
`tscs-hover-gaps-verify.md` records **23/23** tests and a **106-check** black-box probe. The 54-case frozen
oracle yields definition **9/9**, typeDefinition **4/4**, references **9/9**, rename **7/7** after unpacking the
comparator's `{ locations }` wrapper, hover **16/16 non-empty ranges** with **16 text-shape differences** and
no-result exact, and completion **8/8 `-32601`** with no `completionProvider`; protocol errors are 0. `8b1823b`
passed **11/11** lifetime and **388/388** wider target tests (13 lifetime cases after cache reuse); normal paths
leave zero Syntax/SemanticModel/Checker objects, while compiler R1 remains below.

**C extended and protocol.** `tscs-c-extended-integrated-verify.md` records **16/16** Core query tests,
**152/152** target tests, **7/7** LSP smoke groups, and **184** matrix cases (54 base, 94 extended, 10
import-equals, 8 namespace-import, 12 re-export, 6 index) with **0 protocol errors**, unchanged disk, no
absolute-path leaks, plus focused JSDoc/JS/TSX probes. `tscs-c-matrix-reverify-975493c-1520.md` independently
reproduced all **184** matrix actuals byte-for-byte with **0 drift** and added 18 JSX probes (**202** queries total,
**0** unexpected protocol errors, unchanged overlay/input hashes): definitions **34/42** exact, typeDefinition
**8/11** exact, references **24/36** exact, renames **22** exact / **13** fail-closed empty / **1** partial,
completion **8/8 `-32601`**, and editTexts consistent **36/36**. Public alias and override chains fail closed;
local `export-original` emits four safe edits versus oracle six edits/nine references; tight typed JSDoc
parameters no longer return wrong `any` while untyped neighbors, TS, and TSX stay intact; module-alias hover no
longer leaks paths. `tscs-lsp-protocol-followup-verify-v2.md` records **29/29** target tests (27 ProjectAnalysis + 2 LSP),
**8/8** smoke groups, **279/279** raw checks, **10/10** duplicate-ID single-frame runs, `-32602` validation, zero
unobserved task faults, and precise `UnsupportedConstruct` gaps.

**D1 shadow diff and D2 block.** `tscs-capture-d1-combined-verify-v2.md` records **148/148** targeted tests
and **9/9** independent probes: Create→Update/Refresh `IsNoOp`, project/root casing, `@types`, symlink target,
overlay, and project-internal file/directory invalidation all work without mutating old snapshots. D1 is
shadow-only and always recompiles; a structural probe still rebuilt all 48/48 syntax trees and semantic models
on both no-op and leaf edits. `tscs-d2-incremental.md` proves three process-wide weak tables carry
cross-program semantic state (`DeclarationTypeResolvers`, `DeclaringClassByMember`, `ClassesBySource`): a
second program changed resolver output (`string`→`number`), returned its class as declaring class, and flipped
inheritance. `tscs-d2-remediation-design.md` is design only (per-program `SemanticProgramContext`, T1–T13,
estimated 1–1.5 engineer-days); D2 and cold/warm equivalence do not exist.

**Safety and resource limits.** `tscs-safety-followup-verify-v3.md` records **55/55** safety tests,
**18/18** independent probes, Conformance **36/36**, LSP/Watch smoke PASS, and five PowerShell scripts with
zero AST errors. `tscs-post-safety-integral-verify.md` records **214/214** combined safety/Session tests.
Coverage includes below-peak .NET 11/PS7 OOM classification, bounded Job memory, lingering descendants
holding stdout/stderr after an exiting root, preserved normal output/exit codes, raw-byte/backpressure
signature latching, and explicit `node.exe` for `.mjs`. `76167b4` is a test-only PID-handshake cleanup; the
literal-HEAD 245-test check includes all 55 safety cases.

**Final-gate wrappers and A/B pipeline.** The `tscs-updated-gate-wrappers-audit-1532.md` snapshot predates the
15:37:32–15:37:51 script edits, so its open R1–R4 list is superseded and must not be repeated as current.
`tscs-wrapper-r1-r4-closure-1544.md` is the independent closure report: **PASS — R1, R2, R3, and R4 are closed
with 0 remaining acceptance or fail-closed blockers**, with 0 AST errors across 8 wrapper/template scripts and
4 runbook PowerShell blocks, a `-PlanOnly` run exiting `0` with `ExpectedAotSha256: AUTO`, steps 08/09 present,
all checked `review-only` output roots absent, clean `git status --porcelain`, and **58/58 isolated checks**
passed (R1: **21/21** hardcoded eight-step r3–r6 final-matrix checks with every tamper rejected; R2: **19/19**
candidate/real and **17/17** final-helper/candidate-budget boolean `timeoutWasExplicit` checks; R3: runbook
`assets` + `git diff --no-renames` parity with the script regex; R4: **1/1** LINQPad missing-`NuGetSources.xml`
fail-closed probe with no `linqpad-summary.json`, no LPRun marker, and unchanged feed, candidate, and real
settings hashes). The audited snapshot hashes were `run-final-freeze.ps1` 55,187 B
`6E144F6C857BA668EBFF59CF6320D630825E833D09D703AAA08669E419CD5B5F`, `run-candidate-gates.ps1` 22,446 B
`99F0488B23AEA9A3D27A47C382D691A30175A7E60F2F98E3E423C51C63408919`, `run-real-gates.ps1` 15,502 B
`A952961151AB4CF9109D01D29E7B8C5511F1B005973DC26B9B3B4BD66F963D55`, `run-linqpad-candidate.ps1` 12,525 B
`A367E7B0DA8BB179893E3A197EC1D2DE452B4D0109F955DE581B7DA0EF048D96`, and `final-gate-runbook.md` 17,068 B
`9425268D2FD91FF22FC25E7071741DDE092518C5FF239934124FA1609C38CB4C`. After that report, two of its
non-blocking observations were addressed: `run-final-freeze.ps1` was edited at 15:45:01 (now 55,199 B,
`4FAFD72E0D81C87C17E1A0A28E45C43F3BB17E9E4F33937C1C285C2A7A6EB184`), with the six rejection-string
interpolations at lines 817–833 now `"${expectedName}:…"` — the +12-byte delta matches those six two-character
changes — and `run-linqpad-candidate.ps1` was edited at 15:45:03 (now
`92F76C5EF6889694DB0D5BD4B2081AC965841DB33900F76500E7A469869A6A60`, same 12,525 B), moving the
missing-`NuGetSources.xml` guard to lines 32–35 ahead of directory creation at 37–39 and the `try` at 60. Both
edited scripts were re-parsed with 0 AST errors and then executed successfully in the final freeze; token-count
parity is not claimed. The other three audited files still match their closure hashes above. The closure verdict covers the 15:44 audited snapshot;
the two post-closure edits are non-blocking message-interpolation and guard-ordering fixes, and the closure's
remaining observation 2 (the manifest step projection copies summary-supplied `expectedProjectIds` and omits
`batch`/`variant`; acceptance uses the hardcoded matrix and actual `projectResources`) is provenance polish,
not an acceptance bypass. `$realProjectBudget` still omits descriptive `timeoutWasExplicit` metadata, while
the manifest's `gateSummaries.real.steps` records each step's timeout and explicit boolean and enforcement is
independent. Final script and runbook hashes are recorded identically before and after in
`freeze/c9a0d26-a1/final-freeze-manifest.json` (all 15 manifest script entries match) and are listed in the
final full-gates section below. Separately,
`tscs-ab-pipeline-reverify-975493c-1542.md` independently verified the four A/B PowerShell scripts and runbook
PASS: 10 placeholders each once, 9 pins, 8 runs for `1c3fd91`, `d6`, `74cf97b`, and `v040`, strict
`-RequireComplete` (`Schema errors: 0`), negative fixtures, and `AB_OUTER_VERIFY_PASS reports=8 baselines=4`.
Never analyze the final result without `-RequireComplete`; default analyzer mode intentionally accepts legacy
six-report data. That pipeline verification ran no real detached A/B; the final detached run and its outer
checks are recorded in "Final 3800X detached bidirectional A/B" below.

**Watch and session soak.** `tscs-watch-integrated-verify-v3.md` records **125/125** targeted tests and
extended smoke/probes for external delete/recreate and missing candidates, out-of-scope paths,
capture-to-Reconcile races, bounded retry/root invalidation, closed-world diagnostics, Ctrl+C plus broken
stdout, 50 edits/51 snapshots with 0 mismatches, 100k bursts, cancellation, and zero orphans.
`tscs-watch-permanent-tests.md` records **7/7** new permanent tests, **132/132** combined target tests, and
two smoke runs at 26.9/27.0 MiB peak growth; the literal-HEAD check includes all seven in 16 Watch cases.
`tscs-session-soak-verify.md` records: the 200-round lifecycle soak collected all 3,200 WeakReferences (16/round)
with zero invariant failures and stable static/CWT counts; the independent 400-round extension also ended with
zero survivors and zero static changes. Separately, 150 Watch refresh/queue cycles used 1,051 WeakReferences with
zero survivors and no disk mutation. These soaks preceded `568c830` and did not drive the final real
`FileSystemWatcher` layer. `tscs-project-session-retention.md` cleared the earlier 1/5-snapshot observation as a
probe stack-frame false positive: ProjectSession 30/30, multi-version 45/45, held-lease 20/20, Stop/Acquire
races 20/20, and in-process LSP shutdown 3/3 recovered.

Permanent inventory at `975493c`: CaptureDedupe 4, CaptureNext 10, SnapshotDiff 13, ProjectAnalysis 27,
LspProtocol 2, WatchFollowup 7, Checker lifetime 13, and 55 expanded safety cases. Historical candidate
evidence at `c6f896b` was **3,564/3,564** serial xUnit before later additions of 4 Core-query, 2 protocol, and
7 Watch tests through `975493c-a1`, plus the 1 Harness fast-exit test in `c9a0d26` (14 added total). The final
frozen-HEAD serial suite passed **3,578/3,578** cases (0 failed, 0 skipped; exit `0`;
2 m 28 s) in `gates/c9a0d26-a1/xunit.log`.

## Capture and session performance evidence

- On a clean emit-capable 40-file/38-module NodeNext JSON fixture, Validate/Graph/Bind/Check plus one dry-run
  emit became `1/1/1/1+0`. Capture-next's lightweight serial diagnostic moved from 870.491 ms /
  229,548,408 B to 736.102 ms / 203,091,760 B (about −15.4% wall, −11.5% allocation); a shared-host repeat
  moved from 779.863 ms / 219,804,928 B to 762.790 ms / 204,237,328 B (−2.19% / −7.08%). These are
  directional diagnostics, not benchmark evidence.
- Capture-dedupe measured stable allocation reductions near 0.3% on frozen 90-file zod and 0.3–1.7% on the
  synthetic project; zod top-level graph time fell from 64–78 ms to 15–29 ms, while isolated wall time was
  too noisy for a claim.
- The C v2 audit found a **+2.02%** steady-edit allocation boundary on the real 9-file ProjectSession path
  (C+flow versus baseline; C-only→C+flow +1.98%) and noisy +5.9% wall direction. This diagnostic guardrail
  exception carries to final A/B. A 40k-reference query costs about 7.48 MB and 15.19 ms (40,001 locations),
  with avoidable List→ToArray/grouping/line-mapping copies; first-query analysis also adds about 10% allocation.
- Cache-shell reuse (`c6f896b`) passed **13/13** lifetime, **23/23** ProjectAnalysis, **41/41** representative
  generic/flow/parallel, and **126/126** independent checks, collecting **115** weak references. Thread
  allocation changed by −0.880% for 200 checks and −0.373% for a 48-file compile; empty shells retain about
  20.5 KiB per participating thread.
- Fixed D1 diagnostic overhead on the 25-file `%TEMP%` harness returned from the rejected roughly +94%
  allocation regression to **+0.12%** Create/Update and −0.42% Refresh. D1 observation/hashing and C-extended
  heritage traversal are **not exercised by the standard CLI four-workload A/B** (CLI calls
  `Compiler.CompileProject` without `ProjectSnapshot` or a query recorder); they remain unmeasured by that
  benchmark and require dedicated snapshot/query benchmarks or explicit acceptance as carry-over.
- Quiet A/B noise, pins, eight directional reports (four baseline pairs: `1c3fd91`, `d6`, `74cf97b`, `v040`),
  integrity, ratios/geomeans, and `>2%` hold analysis are recorded in the final A/B section below; the
  lightweight samples above are not substituted for the final run.

## Rejected, blocked, and superseded experiments

- D2 AST/SourceText reuse remains **blocked and off** until per-program isolation replaces the three static
  weak tables and P0 T1–T13 adversarial tests plus cold/warm differential pass.
- Earlier C v1 failures (running-query cancellation, export-alias corruption, advertised completion, silent
  namespace gaps), D1 failures (ancestor `%TEMP%` enumeration false invalidation, +94% allocation), safety
  v1/v2 failures, protocol v1 duplicate-ID double response, and Watch scope/race failures were fixed by later
  commits. They remain provenance only, not current open findings.
- Completion opt-in v2 is not accepted as an LSP feature: `completionProvider` stays absent and all eight
  matrix requests return `-32601`. The Core experimental path is incomplete and test-only.
- H2's mapped-constituent/parser patch is parked: despite passing correctness gates, huge-file was 1.021565×
  versus v0.4.0 and folded 74cf97b geomean 1.047056×, so performance hold remained. It is not in this candidate.
- The zod runner pidfix2 reaches smoke/self-test PASS (34 self-tests, three-way SHA pins), but formal 7/15 A/B
  has not run and r2's eighth-diagnostic TS2322 question remains open. There is no zod performance claim; the
  standard four workloads exclude zod.
- Old `1c3fd91-a1` gates/AOT/A/B and the `f3b6e16` AOT preflight are historical only and invalidated by later
  source changes. The `975493c` preflight superseded `f3b6e16` for publish mechanics but was itself non-final;
  formal freeze `c9a0d26-a1` then performed its own fresh clean publish and pinned the actual SHA-256
  `7E948C8EEDADC89B38B1A5943ECAB581A274B4084B8E3BF22AB6F2BEE05830E4` (never a preflight or historical hash).
- The first detached A/B attempt at `975493c-a1` (root `wave1227-ab-975493c-a1`) is a **rejected operational
  attempt with no performance verdict**: `1c3fd91-forward` completed, then `1c3fd91-reverse` failed in
  `version/oracle` because the short-lived process exited between `Process.Start` and Job attach and the
  hardened Harness treated that as an unavailable Job Object. Status/log/partial summaries are archived under
  `perf/ab-failed-975493c-a1/`; `c9a0d26` fixes the Windows fast-exit predicate, and the formal freeze and A/B
  were rerun from scratch under a new ID/root.
- Stale claims were superseded: external delete/recreate is watched, the `RequiresFullRebuild` latch is consumed,
  protocol and cache reuse are merged, the 1/5-snapshot finding was a probe artifact, and first
  Create→Update(null) is now `IsNoOp`.

## Retained failures and carry-over

- **Hono and real gates.** Hono's memory-growth root cause is not fixed. The bounded audit identifies eager
  `@types/node` global registration with retried `globalThis` conditional materialization (H1), recursive
  generic/interface relation amplification (H2), and an unmeasured allocation-churn versus live-retention split
  (H3). A Job memory kill or timeout remains containment, not a fix. In the final frozen-HEAD run, r6 Hono
  check/emit failed under Hono's 180 s / 1536 MiB process / 3072 MiB Job / 2048 MiB working-set envelope with
  candidate exit `-1073740791`, `timedOut=false`, and `memoryLimitExceeded=true` on both variants (oracle exit
  `0`); zod's `20261223` check retained five extra diagnostics (oracle `2` / candidate `7`, missing `0`, extra `5`,
  both exit `2`, no timeout/memory flag). The r3-r5 project failures are the same historical retained set listed
  below. Hono's pass/fail status and diagnostics (`0/0`) match the retained historical classification, but the
  final hardened gate records a **new crash/exit/stderr failure component**: candidate exit `-1073740791` and an
  unhandled `System.OutOfMemoryException` on both r6 variants, whereas `1c3fd91-a1` exited `0` with empty stderr
  under the earlier working-set monitor; this reflects both source evolution and the stricter committed-memory
  limits and is not a clean or unchanged execution. These failures keep the strict wrappers at exit 1 and are
  not waived.
  Current gate policy is: `20261223` implicit regular 90 s; r3-r5 explicit 90 s; r6 implicit regular 90 s / Hono
  180 s; regular 2048/4096 MiB, Hono 1536/3072 MiB, with a 2048 MiB working-set cap. `run-final-freeze.ps1`
  independently pins the eight r3-r6 steps, exact project-ID sets, timeout/explicit policy, and
  summary/per-project resources, and both wrappers require the boolean `timeoutWasExplicit` property rather
  than letting a missing false value pass.
- **zod and H2.** No final zod 7/15 A/B, no resolution of runner r2 TS2322, and no final H2 acceptance. Keep
  both out of standard four-workload performance claims.
- **C/LSP correctness.** On the original 54-case set, hover had 16/16 non-empty ranges with 16 text-shape
  differences. Independent re-verification at `975493c` (184 matrix + 18 JSX = 202 queries, zero drift) found
  0 hover range differences overall, but 50 range-equal text differences, 15 missing hovers, and only 4 exact
  hovers; completion remains unadvertised with 8/8 `-32601` and zero protocol errors. Non-standard JSDoc
  separated by a blank line or intervening `//` comment still falls back to `any`. JS/JSDoc members, typedefs,
  object and `.d.ts` members, deep members, namespace/static/import-equals forms, re-exports, destructuring
  variants, and JSDoc parameter mapping remain incomplete. Public alias and override chains are fail-closed;
  local export-original remains four safe edits versus oracle six/nine. Completion stays disabled and
  unadvertised. Compiler R1 remains: after `Checker.Check()`, external lazy access to an unmaterialized generic
  interface's `ObjectType.Properties` on the same resident thread can refill the instantiation cache and pin
  the graph.
- **D1/D2/E boundary.** D1 only observes/diffs and always compiles. No cold-vs-warm equivalence,
  `.tsbuildinfo` persistence, cross-process state, project-reference/build reuse, content-mapper reuse, or API
  transport exists in this wave. The D1 `OptionProperties` reflection path passed the Native AOT Core probe
  (97/97 properties, `tscs-final-aot-options-harness-smoke-975493c-a1.md`); because `c9a0d26` changes only
  Harness/tests and leaves Core identical, that probe remains applicable to the final frozen source. D2 stays hard-off until the three
  cross-program weak tables are isolated.
- **Watch residuals.** Phase 0 still fully refreshes for every event; both `RequiresFullRebuild` branches are
  full refresh. Root watching stays recursive and may rebuild on excluded `node_modules` churn. Watch R1:
  a captured external file directly under `%TEMP%` uses AnyChild (20 unrelated siblings caused extra refreshes).
  R2: missing bare packages install bounded filtered watchers on drive/user/TEMP ancestors, depending on OS
  permissions/churn. Watch code-review R3: each watcher may hold 64 KiB without a hard watcher-count cap. R4 coverage rechecks can
  read/hash an external file twice. Retry wording/count is off by one, `--idle-exit-ms` does not bound a lock
  retry, ACL failure is not end-to-end injected, and a post-`568c830` real-watcher long soak is missing.
- **Platform and safety residuals.** Non-Windows FSW, rename/casing/symlink/UNC, and broken pipe are unverified;
  Windows-only safety tests return as passed rather than skipped on Linux. Parent `ReadToEndAsync` capture is
  unbounded, robustness lacks a memory hard cap, LSP has no in-flight request cap, the 2048 MiB working-set
  check polls only the root, a pre-attach Job window and ignored cleanup-failure return remain, and sustained
  stderr backpressure can classify a latched OOM as timeout. VSCode cold setup and Job attach still carry risk.
  Window/cleanup audit P1–P3 remain open: the detached A/B launcher has no outer Job/CreateNoWindow or Harness
  root watchdog, tracked Watch smoke uses `Start-Process -WindowStyle Hidden` without the explicit process flags,
  and several test/Conformance/Watch helpers drain stdout/stderr after root exit without a bound.
  The c9a0d26 Windows fast-exit exemption applies only to the direct short-lived compiler workload: an
  exited launcher could leave pre-exit descendants outside the Job, `TryAttach` cannot distinguish every
  failure cause after `HasExited`, and the regression test covers the predicate rather than a real
  descendant-escape integration flow.
- **In-process LSP host retention.** Normal CLI exit recycles all sessions/snapshots, but a long-lived host that
  retains `LspServer` after `RunAsync` returns can still hold stopped session shells, completed worker tasks,
  and document text because the session/document dictionaries are not explicitly cleared; the two-second
  shutdown wait also cannot stop an already-running uncancelable large query compile.

## Final gate and performance disposition

| Surface | Candidate evidence at `975493c` | Final treatment |
| --- | --- | --- |
| Identity / release boundary | Candidate evidence at `975493c`; final frozen commit `c9a0d26` changes only Harness/tests, tracked clean, no protected-path match with `--no-renames`; release-boundary audit PASS (five releases remain pre-releases, `v0.4.0` tag unchanged) | Final manifest initial/final identity confirm frozen commit `c9a0d26119345ac8467a0dc9f6914ba8a45462ee`, clean worktree, tree `8637247684f7a650f2957c15b20605c9c1fd98c8`, unchanged five-tag snapshot and `v0.4.0` tag, and `protectedPathChanges=[]`; final script did not re-query GitHub (`UNKNOWN-not-queried-by-this-script`), so the 15:33 remote audit remains the latest remote check |
| Focused integration | Release 0/0; 245/245; LSP 8/8; Watch smoke; Conformance 36/36 | Supporting candidate evidence only |
| Full serial xUnit | Historical `c6f896b` 3,564/3,564 only; later commits added 13 cases plus 1 Harness test in `c9a0d26` | **3,578 total / 3,578 passed / 0 failed / 0 skipped**, exit `0`, 2 m 28 s in `gates/c9a0d26-a1/xunit.log` |
| Curated / held-out / robustness / VSCode / real / LINQPad | At candidate time no frozen-HEAD run; old `1c3fd91-a1` results invalid; Hono retained-failure risk | Curated exit `0`: 209 configurations, 179 pass / 27 retained fail / 3 skip, 0 regressions; held-out v1–v9 exit `0`: 740 configurations, 613 executed (569 pass / 44 retained fail / 127 skip), 0 regressions; robustness 16 seeds: 432/432; VSCode 5/5 exact; real-project pass/fail sets and diagnostic counts match the historical retained set (strict wrappers exit `1`), with Hono now recording a new OOM/exit failure component under the stricter caps; LINQPad 6/6 PASS with state restored |
| Clean Native AOT / Harness pins | `975493c` clean preflight PASS for publish/build/PE/version/smoke; two clean publishes not byte-identical | **Frozen `c9a0d26-a1`:** clean Release `0 warnings / 0 errors`; fresh clean AOT `tscs.exe` `17,352,192` bytes, SHA-256 `7E948C8EEDADC89B38B1A5943ECAB581A274B4084B8E3BF22AB6F2BEE05830E4`, `Version 0.4.0`, PE32+ (`0x020B`), AMD64 machine (`0x8664`), CUI subsystem `3`; all four fresh Harness hashes pinned and unchanged below; final logs emitted no trim/AOT warnings; independent final AOT smoke PASS; byte reproducibility not claimed |
| Quiet 3800X bidirectional A/B | At candidate time no run at `975493c`; 8-direction pipeline independently reverified PASS; only diagnostics and invalid historical `1c3fd91-a1` hold | **Completed** at `c9a0d26-a1`: start load 0%, 8/8 reports, runner exited, residual 0, outer verify PASS, analyzer exit 0 / Schema errors 0; geomeans 0.9993 / 1.0198 / 1.0241 / 1.0086 vs `1c3fd91` / d6 / `74cf97b` / v0.4.0; **HOLD** for >2% regressions and noise up to 178.44% p95 |

## Final full gates and freeze closeout

Authoritative manifest: `artifacts/goal-20261227-0900/freeze/c9a0d26-a1/final-freeze-manifest.json`
(44,540 B; SHA-256 `820021DEFF9AFACB2C789F7FFCFC68BF2D0F7BBE770FD7AFE3BCF4833247CC90`, matching
`final-freeze-manifest.sha256`; the copy under `gates/c9a0d26-a1/` has the same SHA-256), generated
`2026-12-27T08:32:07.7707576+00:00` (16:32:07 +08). Its `passed` is `false`, `fatalError` is `null`, and its
only top-level failures are:
`candidate-gates(exit=1;timedOut=False;memoryLimitExceeded=False)` and
`real-gates(exit=1;timedOut=False;memoryLimitExceeded=False)`. The other seven top-level steps (`clean`,
`release-build`, `aot-publish`, `aot-version`, `linqpad-pack`, `linqpad-verify`, `linqpad-run`) exited `0`;
`residualProcesses` is `[]` (**0 residual processes**).

| Final correctness surface | Exact result at `c9a0d26-a1` |
| --- | --- |
| Full serial xUnit | **3,578 total / 3,578 passed / 0 failed / 0 skipped**, exit `0`; `gates/c9a0d26-a1/xunit.log` reports 2 m 28 s on the single test project with serial settings; candidate summary records 150.70 s. |
| Curated | exit `0`; 159 source cases expanded to 209 configurations, 206 executed: **179 passed / 27 retained failures / 3 skipped** (86.9% of executed). `summary.json` gate is PASS against `wave6-85`: 111 fixed, 0 candidate regressions, 0 new skips, 0 missing cases, 0 runner-integrity failures, and 27/27 oracle discrepancies match baseline. |
| Held-out v1–v9 | All nine steps exit `0`; **740 configurations** across the nine manifests, **613 executed: 569 passed / 44 retained failures / 127 skipped**. Every comparison reports **0 status/check regressions and 0 newly skipped**. The 44 failed cases are 6 candidate-vs-oracle cases plus 38 oracle-vs-official-baseline cases; the 54 failed checks are 16 candidate failed checks (6 diagnostics, 5 exit-code mismatch, 5 exit-code consistency) plus 38 `oracle-diagnostics-match-baseline` checks. Per stratum (configurations: pass/fail/skip): v1 `64: 49/3/12`, v2 `81: 49/5/27`, v3 `76: 53/3/20`, v4 `84: 57/6/21`, v5 `60: 47/8/5`, v6 `60: 54/3/3`, v7 `115: 91/8/16`, v8 `95: 81/5/9`, v9 `105: 88/3/14`. |
| Robustness | 16 seeds (`1, 3, 7, 42, 99, 123, 777, 987654321, 1024, 2024, 31337, 65535, 123456, 20261225, 3735928559, 4294967295`) all exit `0`; **432/432 cases PASS**, **864/864 normal exits**, 0 timeouts, 0 abnormal exits. |
| VSCode subset | exit `0`; 5/5 targets raw-exact and 5/5 diagnostic-multiset exact (`search-result`, `references-view`, `debug-server-ready`, `configuration-editing`, `merge-conflict`); 0 oracle/candidate diagnostics, 0 missing/extra/mismatched, candidate/AOT unchanged during the run. |
| LINQPad | pack/verify/run all exit `0`; **6/6 samples PASS**, 0 failed, all six exit `0` with `timedOut=false` and `memoryLimit=false` under 120 s / 2048 MiB process / 4096 MiB Job; package 2,154,455 B SHA-256 `E9F60956E5BB08EB97D98872965836A7B569EB0E2122E77297F4C3B2C5E7833A`; during-run candidate/installed Core DLL SHA-256 `0013F0E270763F25B6B633BBE9B7643DF32046CB747B2F942556C32393698F07` match; local feed configured; all four external feed/settings/global-package/LINQPad-cache snapshots are identical before and after (`externalStatePreserved=true`), restoring the pre-existing global package after the during-run candidate check. |

**Exit-1 retained-only explanation.** `candidate-gates` returned `1` only because the final step
`real-20261223-check` returned `1`; the other 28 of 29 steps exited `0`. Its summary records
`real-20261223-check(exit=1)` and `real-20261223-summary(failed-projects=1)`: `ts-pattern` (`0/0` diagnostics),
`type-fest` (`3/3`), and `fp-ts` (`5/5`) passed, while `zod` failed retained with oracle/candidate exits `2/2`,
diagnostics `2/7`, missing `0`, extra `5`, and no timeout or memory-limit flag. This is the historical five-extra-
diagnostic zod failure, not a new regression.

`real-gates` returned `1` on all eight r3-r6 steps; the 32 project-variant rows contain 7 passes and 25 retained
failures, matching the previously recorded project set and diagnostic counts (with Hono's final containment
classification recorded below). At `1c3fd91-a1` these same failures kept the wrapper at exit `1`; the final
manifest preserves that nonzero status rather than relabeling it as PASS.

| Real step | Passed projects | Retained failures and exact check counts |
| --- | --- | --- |
| `r3-check` | `tsyringe`, `class-transformer`, `tsdoc` | `sonner`: oracle/candidate exit `0/2`, diagnostics `0/13` (13 extra) |
| `r3-emit` | `tsyringe`, `class-transformer` | `sonner`: `0/2` exits, diagnostics `0/13` (artifacts 5/5 match); `tsdoc`: `0/0` exits and `0/0` diagnostics, artifacts 59/59 but changed `beta/DeclarationReference.js`, `details/StandardTags.js`, `parser/TextRange.js` |
| `r4-check` | none | `valtio` `0/2` exits and +2 diagnostics; `is` +1; `cmdk` +10; `floating-ui` +53 |
| `r4-emit` | none | same four retained diagnostic failures (+2, +1, +10, +53) with all 14/14, 3/3, 2/2, 97/97 artifact sets matching |
| `r5-check` | none | `ky` `0/2` exits and +6 diagnostics; `lit` +26; `react-hook-form` +23; `class-validator` `2/2` exits and diagnostics `1/3` (+2) |
| `r5-emit` | none | same four retained failures (+6, +26, +23, +2) with all 62/62, 218/218, 120/120, 322/322 artifact sets matching |
| `r6-check` | `ts-essentials` | `vue`: `0/2` exits and +148 diagnostics; `routing-controllers`: `0/2` exits and +14 diagnostics; `hono`: oracle exit `0` / candidate exit `-1073740791`, diagnostics `0/0`, `timedOut=false` both, candidate `memoryLimitExceeded=true`, peak working set 1,229,373,440 B |
| `r6-emit` | `ts-essentials` | `vue`: `0/2` exits, +148 diagnostics, 248/248 artifacts with 66 changed; `routing-controllers`: `0/2` exits, +14 diagnostics, 214/214 artifacts match; `hono`: oracle `0` / candidate `-1073740791`, artifacts 314/0, candidate `memoryLimitExceeded=true`, `timedOut=false`, peak working set 1,228,460,032 B |

All nine real-project summaries record `binaryUnchangedDuringRun=true`; both Hono variants used 180 s / 1536 MiB
process / 3072 MiB Job / 2048 MiB working set, while r6's other projects used 90 s / 2048 / 4096 / 2048. The
r3-r5 steps are explicit 90 s; r6 is implicit (`timeoutWasExplicit=false`), exercising regular 90 s and Hono
180 s selection. Only Hono records `memoryLimitExceeded=true`; every other project arm records
`timedOut=false` and `memoryLimitExceeded=false`. Hono's root cause remains unfixed; its exit
`-1073740791`, unhandled `System.OutOfMemoryException` stderr (6,215 B check / 6,623 B emit), and
`memoryLimitExceeded=true` are retained failure evidence, not a pass. The ~1.17 GiB figures are sampled peak
working sets, not committed-memory peaks; the artifact does not record Job peak committed counters. Wrapper-level
`memoryLimitExceeded=false` does not contradict the Hono project-level flag.

**Clean Release, frozen Native AOT, smoke, pins, and scripts.** Final top-level steps `clean`,
`release-build`, `aot-publish`, and `aot-version` all exited `0` with no timeout or memory-limit flag. The release
build reported **0 warnings / 0 errors**; `TreatWarningsAsErrors=true`, `Deterministic=true`,
`OutputType=Exe`, and `IsAotCompatible=true` are the active project settings. The captured final publish log
emitted no warning, error, trimmer, or AOT (`IL*`) diagnostic. The final executable is
`artifacts/publish/wave1227-candidate-c9a0d26-a1/tscs.exe`: **17,352,192 bytes**, SHA-256
`7E948C8EEDADC89B38B1A5943ECAB581A274B4084B8E3BF22AB6F2BEE05830E4`, matching `expectedSha256`
(`pinPolicy=post-clean-publish-auto-pin`); console checks pass `OutputType=Exe`, PE32+ AMD64 (`0x020B`/`0x8664`),
Windows CUI subsystem `3`, and `--version` exit `0` with `Version 0.4.0`. The independent final AOT/Harness
smoke (`tscs-final-aot-smoke-c9a0d26-a1.md`) is **PASS**: SHA/bytes unchanged before/after, `--version`,
compiler `--help`, tiny emit compile, Harness `--help`, and a one-case robustness smoke `1/1` all succeeded,
with no residual process. The Core D1 97-option Native AOT probe
(`tscs-final-aot-options-harness-smoke-975493c-a1.md`) also passed; `c9a0d26` changes only Harness/tests, so
the Core probe remains applicable to the final frozen source. Final-source Release-artifact tool smokes on
`c9a0d26` independently record LSP smoke **8/8 groups**, Watch **`WATCH_SMOKE_PASS`**, and Conformance
**36/36**, with zero matching residual processes (`tscs-final-tool-smokes-c9a0d26-a1.md`); the formal freeze
manifest itself did not rerun standalone LSP/Watch smokes.

The manifest's `harnessFiles` and `harnessFilesAfter` are byte-identical for all four pinned files in the table
below, all four exist, and their on-disk hashes match. All 15 `scripts` and `scriptsAfter` entries are also
identical. The five core final hashes are: `run-final-freeze.ps1` 55,199 B
`4FAFD72E0D81C87C17E1A0A28E45C43F3BB17E9E4F33937C1C285C2A7A6EB184`; `run-candidate-gates.ps1` 22,446 B
`99F0488B23AEA9A3D27A47C382D691A30175A7E60F2F98E3E423C51C63408919`; `run-real-gates.ps1` 15,502 B
`A952961151AB4CF9109D01D29E7B8C5511F1B005973DC26B9B3B4BD66F963D55`; `run-linqpad-candidate.ps1` 12,525 B
`92F76C5EF6889694DB0D5BD4B2081AC965841DB33900F76500E7A469869A6A60`; `final-gate-runbook.md` 17,068 B
`9425268D2FD91FF22FC25E7071741DDE092518C5FF239934124FA1609C38CB4C`. The two post-15:44 closure edits
are present in the final `run-final-freeze.ps1` and `run-linqpad-candidate.ps1` hashes above; both scripts
executed successfully in the final freeze, and all 15 manifest script entries remain unchanged through closeout.

## Final frozen Native AOT and Harness pins

Formal freeze `c9a0d26-a1` performed its own clean Release build and fresh clean Native AOT publish at
`c9a0d26119345ac8467a0dc9f6914ba8a45462ee`. Byte-for-byte reproducibility is not claimed: two same-commit
clean preflight publishes differed in linker timestamp, CodeView GUID, and embedded PDB path. The final pin is
therefore the actual SHA-256 of the published executable, never a preflight or historical hash.

| Frozen AOT item | Value |
| --- | --- |
| Published executable | `artifacts/publish/wave1227-candidate-c9a0d26-a1/tscs.exe` |
| SHA-256 | `7E948C8EEDADC89B38B1A5943ECAB581A274B4084B8E3BF22AB6F2BEE05830E4` |
| Bytes | `17,352,192` |
| Clean Release build | `0 warnings / 0 errors` |
| Version | `Version 0.4.0` (`tscs.exe --version`, exit `0`) |
| PE identity | MZ executable, PE32+ (`0x020B`), AMD64 (`0x8664`), subsystem `3` — Windows CUI ("PE3") |
| AOT publish | `dotnet publish src\TypeScriptCS.Cli\TypeScriptCS.Cli.csproj -c Release -r win-x64 -p=PublishAot=true --self-contained true -o artifacts\publish\wave1227-candidate-c9a0d26-a1 --nologo`, exit `0` (20.65 s) |

All four fresh Harness files are pinned from `freeze/c9a0d26-a1/harness-files.json` (all exist under
`tools\Harness\bin\Release\net11.0\`, and the on-disk hashes match):

| Harness file | Bytes | SHA-256 |
| --- | ---: | --- |
| `tscs-harness.exe` | 74,240 | `D301E512FCBD6A79EAE19C281BE287DAFA474524E837FF129F409E11D929D9B1` |
| `tscs-harness.dll` | 463,360 | `A6E03AC61A98321A8F803E0A1CAC8D9A5FE1CDB97019920F6E62F44AC02BC3C7` |
| `tscs-harness.deps.json` | 430 | `4595BCFFDE282B958DF2033DC155FCFACA83B17546B869DDDC8B283BE4F1543A` |
| `tscs-harness.runtimeconfig.json` | 342 | `7BAAA10DC21F2A7CF009E76DE09F1A2F706CDFB2139AF15629791D7D2CB7FD4F` |

The final manifest's `harnessFiles` and `harnessFilesAfter` match all four rows above, and an independent
on-disk recheck confirmed the four files exist under `tools\Harness\bin\Release\net11.0\` with matching hashes.
The final AOT smoke verified the same four-file manifest parity; trim/AOT/build settings and smoke evidence are
recorded in the final full-gates section above.

## Final 3800X detached bidirectional A/B

- Remote fresh root: `C:\Users\Administrator\tscs-perf\wave1227-ab-c9a0d26-a1`; local archive:
  `artifacts/goal-20261227-0900/perf/ab-final-c9a0d26-a1/`. Runner PID `13476` started `16:32:39` and reached
  `state=complete` at `16:35:34 +08`; start load **0%**, runner exited, root-referencing residual processes **0**.
- All **8 reports** (`1c3fd91`, `d6`, `74cf97b`, `v040` x forward/reverse) used 7 warmups, 15 samples, the
  four workloads, and `120000/1800000/2048/4096` timeout/runtime/process-memory/job-memory budgets. Candidate
  and four baseline/9-pin hashes matched; `residual-check.txt` records count 0 and runner PID gone.
- `verify-ab-local.ps1` returned `AB_OUTER_VERIFY_PASS reports=8 baselines=4`; `analyze-ab.ps1 -RequireComplete`
  exited `0` with `Schema errors: 0`. Payload flags/digests, WorkMetrics (`7/7` on medium/declarations/huge,
  expected-absent on version), output fingerprints, and all 16 pair checks matched.
- Folded bidirectional ratios (candidate/baseline; `<1` faster):

| Baseline | version | medium | declarations | huge-file | Overall geomean |
| --- | ---: | ---: | ---: | ---: | ---: |
| `1c3fd91` | 1.0078 | 0.9750 | 1.0318 | 0.9838 | **0.9993** (−0.07%) |
| `d6e723b` | 1.0294 | 0.9904 | 1.0387 | 1.0214 | **1.0198** (+1.98%) |
| `74cf97b` | 0.9933 | 0.9890 | 1.0249 | 1.0926 | **1.0241** (+2.41%) |
| `v0.4.0` | 0.9901 | 1.0128 | 1.0126 | 1.0189 | **1.0086** (+0.86%) |

- NoiseControl p95 maximum per baseline: `1c3fd91` **127.71%**, `d6` **178.44%**, `74` **156.51%**,
  `v0.4.0` **173.93%**; medium p95 spans 21.85–30.96%, all above the analyzer's 20% watch threshold. The
  `1c3fd91` −0.07% geomean is within noise and is not claimed as an improvement.
- **Performance disposition: HOLD.** There is no waived unexplained >2% regression: versus `74cf97b`, overall
  +2.41%, declarations +2.49%, and huge-file **+9.26%** (forward +5.50%, reverse folded +13.16%, consistent
  slower both directions); versus `d6`, version +2.94% (small high-noise workload), declarations +3.87%
  (direction-conflicted: forward +9.89%, reverse folded −1.81%), and huge-file +2.14%; versus `1c3fd91`, declarations
  +3.18% with opposing forward/reverse direction and high noise. The run passes integrity/identity gates, but
  its measurements are too noisy for a performance pass and contain a consistent huge-file regression against
  `74cf97b`; the candidate remains a correctness/hardening checkpoint with performance hold, not a clean
  performance acceptance for E. The standard CLI four-workload run does not exercise D1 observation or
  query-recorder heritage traversal.

## Night review and entry criteria for E

Night correctness/review priorities (21:00–08:40):

1. Reconfirm frozen HEAD, clean sync, empty protected diff, tag set, version, remote Release state, and zero
   residual `testhost`/`tscs*`/LSP/Watch/Conformance/Harness/LPRun processes. Regenerate/archive canonical C
   oracle actuals; do not trust the older C1 `comparison.json`.
2. Reconcile against `final-freeze-manifest.json` and the final full-gates section above: clean Release and
   serial full xUnit 3,578/3,578, curated 179/27/3 with 0 regressions, held-out v1–v9 740 configurations (613
   executed: 569 passed / 44 retained failures / 127 skipped) with
   0 regressions, 16-seed robustness 432/432, VSCode 5/5, `20261223`/r3–r6 real projects including retained Hono,
   and LINQPad 6/6 with feed/cache restoration. Re-inspect every retained failure and both nonzero wrapper exits
   rather than converting them to pass.
3. Recheck C protocol/lifecycle on the frozen binary (29/29, 8-group smoke, raw 279 checks,
   duplicate-ID/fault/cancel/shutdown/EOF, overlay purity), and settle JSDoc trivia, alias/override coverage,
   hover text shape, namespace/static/re-export gaps, XML docs, and coordinate DTOs.
4. Verify the frozen `c9a0d26-a1` clean Native AOT publish recorded above
   (`7E948C8EEDADC89B38B1A5943ECAB581A274B4084B8E3BF22AB6F2BEE05830E4`, 17,352,192 bytes; do not expect
   byte-identical reproduction), the four Harness pins above, trim/AOT and option metadata, LSP/Watch/Harness
   smokes, and the script hashes recorded in the freeze manifest. R1–R4 are independently closed on the 15:44
   audited snapshot by `tscs-wrapper-r1-r4-closure-1544.md` (**58/58** isolated checks, 0 remaining blockers,
   0 AST errors); the two post-closure edits to `run-final-freeze.ps1` and `run-linqpad-candidate.ps1` are
   non-blocking interpolation/guard-ordering fixes, both executed successfully in the final freeze, and the
   manifest's final hashes remain the authoritative record. The post-15:37 pipeline already includes the PS7
   guard, expanded residual scan, independent r3-r6 resource/timeout/project validation, ten-placeholder/eight-run
   template with `1c3fd91`, hardened launcher, strict `-RequireComplete` analyzer, and `verify-ab-local.ps1`;
   the final detached run and its outer checks are recorded in the final A/B section above.
5. Confirm the detached quiet 3800X A/B recorded in the final A/B section above: fresh root; 7 warmups / 15 samples
   per direction for all four baselines (eight reports); pinned payloads, candidate/baselines, and four Harness
   files; `state=complete`; `verify-ab-local.ps1` PASS; `analyze-ab.ps1 -RequireComplete` exit 0 with
   `Schema errors: 0`; output/WorkMetrics/fingerprint checks; noise; residual 0; and explicit disposition for
   every unexplained `>2%` result.
6. Close or explicitly accept C+flow +2.02% allocation, 40k-reference copies, cache-shell retention, D1/Watch
   overhead, real-watcher soak, Hono root cause, bounded output, robustness memory/time budgets, LSP in-flight
   cap, Job-attach/cleanup reporting, stderr backpressure classification, and non-Windows coverage.

Entry gates for E (build/project references/content mappers/API transport):

- Final history record/index are written from frozen artifacts; HEAD is clean and synced, release metadata is unchanged, and candidate/final values are not mixed.
- Final full gates, AOT identity/pins, and 3800X A/B are recorded with every retained failure and performance hold explicit; no unexplained >2% hotspot is waived.
- C capabilities match what LSP advertises, completion stays disabled unless fully verified, and D1 overhead is inside the accepted guardrail.
- D2 is either still hard-off with the three weak tables/design carry-over intact, or its per-program context, T1–T13/P0 shared-AST concurrency/GC tests, and cold/warm diagnostic, exit-code, module-path, and emit-byte equivalence are green before enabling any incremental switch.
- Resource/platform boundaries are documented and exercised where claimed; Hono, robustness, output capture, LSP request bounds, Job attach, and non-Windows scope have owners and gates.
- The `tscs-watch` friend disposition is recorded, public API docs/DTO cleanup is tracked, and standard four-workload performance stays separate from zod's dedicated A/B design.

## Post-c9 hardening addendum — final freeze `17d4666-a1` (2026-12-27 evening)

After the historical `c9a0d26-a1` freeze, the evening continuation landed nine small product/tooling commits and
re-ran the complete local gates and a fresh detached 3800X A/B against the new source. The old `c9a0d26-a1` AOT,
gate counts and A/B table remain historical evidence only and are not reused as evidence for `17d4666`.

### Accepted changes

- `f994cd9` — clear retained LSP host state after shutdown/EOF, publish copy-on-write document URI maps, and bind
  in-flight queries to the immutable session rather than mutable `OpenDocument`; concurrent cleanup/retention
  tests passed.
- `20421f2` — Watch smoke starts children with explicit `UseShellExecute=false`, `CreateNoWindow=true`, redirected
  dual-stream file pumps, and ProcessTreeJob.
- `bb529d2` — preserve public `ScannerState`/`CaptureState`/`RestoreState` while moving parser speculative
  snapshots to an internal lean scanner state plus a separate comment snapshot. Independent verification:
  325 exported types unchanged, 342/342 targeted tests, and identical medium/declarations/huge-file/parser-corpus
  outputs versus baseline.
- `2f45b6a` — restore filtered platform path-casing enumeration through source-compatible default interface
  methods `IFileSystem.FindFile/FindDirectory`; physical storage uses the two-argument filtered enumeration overload
  followed by `FirstOrDefault` instead of materializing all siblings. Independent: 270/270 target tests, 8/8 probes,
  and combined post-c9 integration at 617/617 plus LSP 8/8, Watch smoke and zero residual.
- `0110b49`/`c4136e1` — replace per-initializer `List<bool>` provisional-dependency frames with
  `depth`/`markedDepth` counters and skip the empty finalizer loop. Independent 195/195 extended tests plus
  output/WorkMetrics parity; three permanent regression tests and independent red/green controls (5/5).
- `fe774da` — restore eight process environment variables modified by `eng/vscode-check.ps1` on all exits.
- `4d41d1c`/`17d4666` — harden LSP cleanup and smoke/Watch process edges: observe `Task.WhenAll` wrapper faults,
  use one absolute per-message deadline and strict bounded `Content-Length`, drain post-exit stdout and reject
  trailing/invalid/post-exit id frames, replace blocking broken-pipe `Peek/ReadLine` with a bounded asynchronous
  reader, use a single `IsCompleted` observation for Watch pumps, observe pump faults, and surface false returns
  from `Stop-ProcessTreeBounded`. Independent verification reproduced each issue on `4d41d1c` (baseline red) and
  passed `17d4666`: LSP protocol 6/6, Watch target tests 16/16, normal LSP smoke 5 rounds of 8/8, Watch smoke PASS,
  fake-server matrix 12/12, hang/partial 10s rejection with zero residual, and stop-false injection 2/2.

The final read-only audits on `4d41d1c` reported no P0/P1 and closed the tool P2s in `17d4666`. Two Core contract
P2 notes remain carry-over: `Find*` uses platform matching in `PhysicalFileSystem` and `MatchesSimpleExpression`
in the default/overlay/snapshot implementations for non-literal wildcard patterns/non-Windows casing; and missing
directories can throw in physical/snapshot versus returning null via overlay. Current loader call sites pass literal
segments behind existence guards, so these do not affect the normal compilation path.

### Rejected candidates and carried-over gaps

- JSDoc trivia v1/v2 and Core completion member v1/v2/v3 were not merged. Independent v2 JSDoc scored 59/71 versus
  baseline 50/71 (eight new regressions and four remaining sibling-tail misassociations). Completion v3 fixed its
  two original examples and passed 110/110 acceptance probes, but still hid top-level completion in 30 of 48 valid
  ordinary TS/TSX syntax cases and scanned the full prefix without cancellation. These remain carry-over.
- C oracle on `fe774da`: 184 matrix + 18 JSX queries re-ran in a fresh clone; 202/202 actual/summary outputs and
  JSX stdout matched the durable archive byte-for-byte with 0 unexpected protocol errors, 0 disk changes, 0 path
  leaks and 0 residual. LSP completion stays unadvertised and returns `-32601`.
- D2 same-process reuse remains hard-off; `LargeStackExecution` stays; H2/zod candidates stay parked; Hono memory
  root cause remains unresolved; older unbounded post-root drains (M-02) and the pre-attach Job window (M-04)
  remain documented carry-over.

### Final freeze `17d4666-a1` and local gates

Product freeze commit `17d466611561b300e39408b0b1fbc5068ec9eb08`; manifest
`artifacts/goal-20261227-0900/freeze/17d4666-a1/final-freeze-manifest.json`, SHA-256
`6D60C23B65239AF16BF98C318404FFC0F597479978D92C2000E5C76E4B49BCD4`. The manifest records `passed=false`
only for the expected strict retained failures in `candidate-gates` and `real-gates`; there was no fatal,
timeout or infrastructure failure.

- Identity: `HEAD == origin/main == ExpectedHead`, initial/final worktree clean, all five tag object/peeled OIDs
  stable, protected-path diff from `fed541f1` empty.
- Clean Release: 9 projects, 0 warnings / 0 errors. Fresh Native AOT `tscs.exe`: **17,254,912 bytes**, SHA-256
  `21047CEE6FA1F306558A54634437338DAA963988D31266445FF6025A43BEED99`, PE32+ AMD64 subsystem **3** (Windows CUI),
  `OutputType=Exe`, `--version` = `Version 0.4.0`.
- Four fresh Harness pins: exe `921729B04C3B14C0D4940FF46E3817BCBB077C65BA9D32EF29A46B287842C293`, dll
  `C4D4629014BC92472949C9326374B27EDB6337A7BC212125FF20EB48A6E9F673`, deps
  `4595BCFFDE282B958DF2033DC155FCFACA83B17546B869DDDC8B283BE4F1543A`, runtimeconfig
  `7BAAA10DC21F2A7CF009E76DE09F1A2F706CDFB2139AF15629791D7D2CB7FD4F`.
- Serial full xUnit: **3,594/3,594 passed, 0 failed, 0 skipped** (3m10s, one testhost, 30s blame-hang timeout).
  All 17 provenance scripts matched before/after; initial/final residual scans had 0 matches and manifest
  `residualProcesses=[]`.
- Curated: 206 executed: **179 pass / 27 retained fail / 3 skip**; gate PASS with 111 fixed, 0 regressions,
  0 new skips, 0 missing cases and 0 runner-integrity failures. Held-out v1–v9: 613 executed:
  **569 pass / 44 retained fail / 127 skip**, 0 regressions/new skips/new executions. Robustness 16 seeds:
  **432/432**, 864 normal exits, 0 abnormal. VSCode **5/5** raw and diagnostic-multiset exact. LINQPad **6/6**
  under 120s/2048/4096 MiB with external state restored. Real projects retain **10 pass / 26 fail** across 36
  rows: `20261223` 3/1 (zod), r3–r6 7/25; Hono exits `-1073740791` with `memoryLimitExceeded=true` and
  `timedOut=false`. Final-source LSP smoke 8/8, Watch `WATCH_SMOKE_PASS`, Conformance selfcheck 36/36.

### Fresh 3800X detached A/B

Fresh root `C:\Users\Administrator\tscs-perf\wave1227-ab-17d4666-a1`; runner PID 14708 started `20:18:13`
and reached `state=complete` at `20:21:07 +08`, start load 1%. All 8 reports used 7 warmups, 15 samples, four
workloads and the 120000/1800000/2048/4096 budget tuple; all candidate/baseline/4 Harness pins matched, the
runner PID exited, schema-v2 residual checks had 10 phases all zero, and the external residual scan was zero.
Strong local verification returned `AB_OUTER_VERIFY_PASS reports=8 baselines=4` and
`AB_OUTER_FREEZE_PASS harnesses=4 root=1 machine=1 residual=0`; `analyze-ab.ps1 -RequireComplete` exited 0
with `Schema errors: 0`.

| Baseline | version | medium | declarations | huge-file | Overall geomean |
| --- | ---: | ---: | ---: | ---: | ---: |
| `1c3fd91` | 1.0118 | 0.9356 (mixed) | 0.9994 (mixed) | 0.9938 | **0.9847 (−1.53%)** |
| `d6e723b` | 1.0035 (mixed) | 1.0231 (slower both) | 1.0109 (mixed) | 0.9887 (mixed) | **1.0065 (+0.65%)** |
| `74cf97b` | 0.9979 (mixed) | 1.0663 (mixed) | 1.0129 (mixed) | **1.0641 (slower both)** | **1.0349 (+3.49%)** |
| `v0.4.0` | 0.9989 (mixed) | 1.0011 (mixed) | 1.0093 (mixed) | 1.0052 (mixed) | **1.0036 (+0.36%)** |

NoiseControl p95 maxima per baseline are 159.06% (1c3fd91), 183.46% (d6), 132.94% (74) and 135.68% (v0.4.0);
medium p95 spans 22.67–35.04%. **Performance disposition remains HOLD:** the consistent `74cf97b` huge-file
regression is +6.41% (forward +7.68%, reverse folded +5.15%), overall vs `74cf97b` is +3.49%, `d6` medium is
+2.31% consistent-slower, and noise is high. The −1.53% vs `1c3fd91` is mixed and not a performance pass.

### GitHub Actions and night-review entry priorities

GitHub Actions is a formal gate. Run
[`52098100089`](https://github.com/sdcb/tscs/actions/runs/52098100089) for `17d4666` is **red**:
`native-aot` success, `test (windows-latest)` success (3,594/3,594, 2m03s), `packages` success,
`test (ubuntu-latest)` failure at **3,593/3,594** on
`SessionBoundaryBugProbes.SnapshotFileSystem_IsClosed_DoesNotAdmitPhysicalFileCreatedAfterCapture`
(`DirectoryNotFoundException`, introduced by `eb3e7d3`). This is an open formal-gate failure and is the first
priority of the 21:00–08:40 review. Determine whether the probe encoded Windows enumeration as a cross-platform
contract or whether snapshot capture has a real Linux gap; fix the real contract without skipping by OS, relaxing
assertions or changing exception text. Also make the Windows cancellation test deterministic instead of
`Task.Delay(20)`, and diagnose
`InvokeHiddenProcessClassifiesPowerShellChunkAllocationOutOfMemory`'s captured-branch exit 1 using orchestrator
stdout/stderr rather than labelling it flaky. CI is not green merely because the local full suite is green.

Test and CI changes that do not touch product code still require the full suite, an all-green CI run for the
resulting HEAD, and proof that the product tree equals frozen `17d4666`; any product-code change invalidates the
freeze and requires a fresh freeze plus affected gates/A-B. Unit-test review should use TRX per-item timing to remove
timing sleeps, duplicate project/fixture builds and unnecessary process launches; do not delete, skip or weaken
tests. Any parallelization/sharding requires isolation proof, identical before/after passing sets and repeated
stability runs. Fast smoke remains a development inner loop only.
