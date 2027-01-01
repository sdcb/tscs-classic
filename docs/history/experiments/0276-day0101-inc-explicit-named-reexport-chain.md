# Experiment 0276: day0101 inc bounded explicit named re-export chain

> Integration provenance (2027-01-01): migrated from the `j03-inc` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0276. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), branch holiday/j03-inc, HEAD 8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8.
- Status: **Accepted uncommitted candidate** for INC-REEXPORT, scoped to acyclic
  explicit named re-export aliases. No commit, push, tag, version change, configuration
  change, AOT build, full xUnit, network access, corpus rerun, or performance claim.
- Provenance: read-only j03-host REPORT.md INC-REEXPORT; historical rejection 0217
  (restricting its broader re-export/inferred propagation after five failed assertions);
  0244 host evidence where reexport-fallback conservatively rebuilt. Frozen 0.6.0
  rc6-g2 evidence and pinned Go/oracle inputs were not modified or rerun.

## Historical rejection read first

- Experiment 0217 first propagated changed names through inferred and re-export chains.
  It failed five assertions including the existing local-reexport conservative expectation
  and long-sequence counters, so that wider propagation was rejected and tightened.
- Experiments 0179 and 0213 rejected sharing mutable captured state or snapshot fallback
  state across generations. This change adds no cross-generation state.
- Experiment 0244 recorded reexport-fallback as FullRebuild / no local reuse. Existing
  mixed inferred plus explicit re-export expectations in
  ExperimentalLocalReuse_ApiChangeInferredAndReexportPropagationFallsBackConservatively
  remain unchanged and passing.

## Product change

Only src/TypeScriptCS.Core/Session/IncrementalApiChangeScope.cs changed; planner/session
stat wiring needed no edit.

1. DependentAnalysis now carries ExplicitReexportAlias(SourceName, ExportedName) entries
   collected only from an export declaration with a module specifier whose named export
   specifier is identifier-to-identifier and whose imported name belongs to the direct
   dependency taint set. Such a specifier marks the module affected and records the mapped
   public export name.
2. A nonterminal module with explicit aliases still runs the existing local taint scan.
   Any additional outward taint from local declarations, inferred/default exports, or
   tainted local export clauses returns UnsupportedResult. Terminal consumers are rechecked
   as before without needing to propagate.
3. TryValidateExplicitReexportBarrel keeps propagation fail-closed: every observation edge
   must resolve and no edge may be dynamic-import or module-augmentation; import
   declarations with parse errors or import attributes are rejected; re-export declarations
   must be named identifier exports with resolved reexport-value/reexport-type-only edges;
   wildcard and namespace re-exports, export equals, namespace export declarations,
   exported module declarations, unsupported syntax, and duplicate public export names
   (including collisions with exported declarations) are rejected.
4. FindAffectedDependents, for an affected module whose only changed outward surface is
   explicit aliases, adds the barrel to affected, replaces taintByModule[path] with the
   mapped exported names, and schedules its dependents. Consumers importing unrelated
   stable names see no matching taint and remain skipped. Existing reverse-reachability,
   CycleResidualNodeCount, safe-external-source, and link-only checks are unchanged.
5. Existing conservative fallback remains: a nonterminal local/inferred outward change
   returns null; wildcard, namespace, duplicate, mixed, attribute, unresolved/dynamic,
   cyclic, pinned/ambient/global/declaration/JSON/generated-library, and unsafe link-only
   cases do not take local reuse.

## Verification

- Offline restore used only the local NuGet package cache. Offline single-node Release
  build with -m:1 -nr:false and shared compilation disabled: 0 warnings, 0 errors.
- Targeted LocalReuse class: **47/47 passed**, 0 failed, 0 skipped (includes seven new
  cases: one four-generation Fact, five counterexample Theory variants, one cycle Fact).
- Targeted four-class cohort (LocalReuse, SemanticIncrementalSession,
  IncrementalDependencyPlan, SemanticIncrementalJoinedBRegressionTests): **103/103 passed**,
  0 failed, 0 skipped. TRX SHA-256
  50C2685A375A5B06ACA292555627EA1BE29E200876F58E8BFC6CC3213B5CF904.
- Accepted chain fixture: api -> barrel (coerce as forwarded and relayed; stable as
  stableAlias) -> mid (forwarded as finalForwarded plus hashed local import relayed_7f3a
  used only in an explicitly number-typed export) -> terminal leaf; terminal direct
  consumer uses hashed local import relayed_9c1e; unrelated imports stableAlias; isolated
  has no dependencies. Every generation asserts observer callback count, exact checked and
  skipped files, cold/warm diagnostic parity, and no fallback reasons:
  - coerce break: Incremental, localReuseApplied=true, checked api/barrel/mid/leaf/consumer
    (5), skipped unrelated/isolated (2), TS2322 on leaf and direct consumer.
  - coerce restore: same 5 checked / 2 skipped, Incremental, localReuseApplied=true,
    TS2322 cleared.
  - stable break: checked api/barrel/unrelated (3), skipped mid/leaf/consumer/isolated (4),
    Incremental, localReuseApplied=true, TS2322 only on unrelated.
  - stable restore: same 3 checked / 4 skipped, Incremental, localReuseApplied=true,
    diagnostics cleared.
- Counterexamples remain fail-closed with cold parity across break and restore:
  wildcard in the mixed barrel, namespace re-export, and duplicate public names all
  produced FullRebuild with localReuseApplied=false and all four project files checked.
  The same-barrel mixed inferred export and local forwarding without a from clause
  produced localReuseApplied=false with conservative weak-component checking (3 files
  checked, isolated module reused; Decision Incremental because a separate component was
  skipped, not a precise alias-chain application). Existing mixed inferred plus explicit
  re-export test still passes unchanged. An explicit re-export cycle produced FullRebuild,
  PlanFallback CycleDetected, localReuseApplied=false, and recovered on restore.
- Existing LocalReuse class tests covering pinned/ambient/global behaviour, residual
  cycles, unstable inferred exports, unsafe unselected dependencies, multi-generation
  sequences, cancellation, and shadow guards all passed unchanged.

## Rejected and retained boundaries

- Rejected restoring 0217 wider propagation through inferred or local forwarding. The new
  implementation admits only explicit named aliases from a module specifier.
- Rejected wildcard/namespace/duplicate/ambiguous barrels, mixed local outward taint,
  import attributes or unresolved/dynamic edges, parse errors, cycles, declaration/
  ambient/global/JSON/generated participants, and unsafe link-only imports; these remain
  on conservative fallback and are not claimed as narrow reuse.
- An initial test expectation that the two disconnected mixed/local counterexamples must
  report FullRebuild was rejected as an incorrect characterization of existing weak-
  component fallback. The tests now assert localReuseApplied=false, exact conservative
  component scope, isolated reuse, and cold parity; product expectations were not weakened.
- Host watch/LSP acceptance from the host report was not rerun in this xUnit-only round.
  No performance statement, frozen count change, or full-gate claim is made.

## Evidence

- Isolated fixture descriptions: artifacts/jan/inc/inputs/reexport-fixtures.md.
- Baseline separation note: artifacts/jan/inc/baselines/README.md.
- Candidate manifest and hashes: artifacts/jan/inc/candidate/manifest.md.
- Targeted cohort TRX: artifacts/jan/inc/candidate/tests/local-cohort.trx.
