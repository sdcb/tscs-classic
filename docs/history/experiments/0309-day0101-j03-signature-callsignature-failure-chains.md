# Experiment 0309: j03 signature call-signature type-parameter failure chains

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0309. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`, starting HEAD `8500b3e` (rc6 v0.6.0 baseline). The accepted source, test and documentation changes remain uncommitted. No subagent, cross-thread work, goal, network access, GPU, configuration change, commit, push, tag, release, version change, AOT build, full test run or performance sample was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed main-tree oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Frozen rc6 evidence is read-only `../p06-anchor/artifacts/night/rc6/runs/rc6-g2/`; the read-only `../j03-sem/artifacts/jan/sem/blind105-sem-lead-round1.md` report located the C# and Go touchpoints.

## Frozen defect and general root cause

The frozen `types/callsignatureassignabilityininheritance6-02d571f7` case had 11 diagnostics on both sides (four TS2564 and seven TS2430 at identical positions). All seven TS2430 chains differed from the fixed oracle:

- same-name unrelated type parameters selected TS2719 but dropped the target type-parameter explanation;
- the anonymous structural layers for `I7<T>` and `I9<T>` omitted the TS2719 “Two different types…” suffix;
- `I9<T>` leaked a source-side `Base -> T` constraint failure into the target type-parameter chain instead of reporting that the target could be instantiated with an arbitrary type.

The pinned Go checker fixes the reporting shape in `internal/checker/relater.go`: `structuredTypeRelatedToWorker` suppresses source-constraint error reporting when both sides are type parameters, while `reportRelationError` supplies the target constraint/arbitrary explanation and then selects TS2719 when the post-qualification error-display names are equal.

## Accepted changes

- `src/TypeScriptCS.Core/Semantic/TsType.cs` now stops returning a failed `ActualConstraint` chain when the target is a distinct `TypeParameterType`; the existing target type-parameter branch produces the oracle explanation.
- The same-name target type-parameter branch keeps preferred code 2719 and attaches `TypeParameterTargetFailure(...).Chain`.
- `Mismatch` compares the names returned by `GetTypeNamesForErrorDisplay`; equal names add the TS2719 suffix and preferred code 2719, while distinct names remain TS2322. Namespace qualification still happens first, so differently qualified classes with the same short name do not gain TS2719.
- `tests/TypeScriptCS.Tests/TypeParameterRelationFailureChainTests.cs` adds two Facts: a forward/reverse and shadowing constraint-chain matrix, and the complete 11-diagnostic frozen case. `tests/TypeScriptCS.Tests/TypeRelationsWave4Tests.cs` corrects its stale same-name assertion to include the oracle's arbitrary-type explanation line.

## Validation

- Offline filesystem-only package-cache restore succeeded; single-node Release build/test used `-m:1 -nr:false -p:UseSharedCompilation=false -p:UseRazorBuildServer=false`.
- The first minimal `TypeRelationsWave4Tests` run was 5/6: the old test expected only the TS2719 first line, while fixed-oracle probes confirmed the following arbitrary-type chain. The assertion was corrected to the exact oracle message; no product rule was weakened.
- New `TypeParameterRelationFailureChainTests` plus `TypeRelationsWave4Tests`: **8/8 passed**, 0 failed, 0 skipped.
- Named relation/diagnostic cohort (12 classes covering call-signature inheritance, aliases, string mapping, mapped types, interface/class heritage and Hono variance): **66/66 passed**.
- Expanded related-class cohort filtered by `Relation|Assignab|Heritage|CallSignature|TypeParameter|GenericAlias|StringMapping`: **436/436 passed**, 0 failed, 0 skipped.
- Isolated input `artifacts/jan/signature/inputs/callSignatureAssignabilityInInheritance6.ts` matches the frozen materialized lines (the apply-patch file adds one terminal LF). Replaying it with the frozen options produced 51 diagnostic lines. The candidate output equals the fixed oracle output and the frozen oracle `standardOutput` byte-for-byte, SHA-256 `79995FB18CF07248FF96DAC25A34FAE56CFC5191E0DF52536AF330858D191018`; the frozen pre-fix candidate SHA-256 was `1CF4B8B5575727AE0A558EDB26A5F77E37B3578D24D6D09A2852EEAACF42EC11`.
- Read-only oracle probes under `artifacts/jan/signature/probes/` confirmed both constraint directions, arbitrary versus different-subtype messages, distinct-name TS2322 and qualified same-short-name behavior.

## Rejected and deferred experiments

- Rejected: propagating a failed source `ActualConstraint` chain whenever the target is another type parameter. It reproduces the `I9` `Base -> T` leak and contradicts the Go worker's report-errors suppression.
- Rejected: testing raw `DisplayName` equality in `Mismatch`. It would falsely mark differently qualified `N1.C`/`N2.C` relations as TS2719; the oracle matrix keeps qualified names and ordinary diagnostics.
- Rejected: omitting the target explanation when preserving TS2719, or changing TS2719 to TS2322. Both contradict fixed-oracle output for unconstrained and constrained same-name parameters.
- Deferred adjacent resolver defect retained in probe `artifacts/jan/signature/probes/reverse.ts`: `type OuterT = T` inside a shadowing generic function resolves as the inner `T` in the current C# candidate and suppresses a real TS2719 assignment error; the oracle reports TS2719 plus the arbitrary-type chain. A separate declared generic-signature assignment probe there also emits C# TS2741 where the oracle emits TS2322. Neither probe is part of the accepted relation-chain change or its test assertions.

## Limits

- Per task constraints, this round did not run the full xUnit gate, AOT publish, 105-case blind suite, 949-case official suite, TypeNeg corpus, Vue/Hono suites or performance sampling. Frozen rc6 totals therefore remain reference context, not recomputed claims for this uncommitted candidate.
- The accepted evidence covers the frozen case and targeted relation classes only; the deferred alias-scope and generic-signature diagnostic probes remain known adjacent differences.

## Corrigendum (Experiment 0311)

- The pre-fix frozen `candidate.stdout.log` hash quoted above is the LF-normalized value stored in frozen JSON/harness results. The raw 4,016-byte log contains 11 CRLF pairs and hashes to `161D446E2496B752D4937A9EAF7B050A2FCEF342F111F15DDAB516E091CBFE00`; after LF normalization it hashes to the recorded `1CF4B8B5575727AE0A558EDB26A5F77E37B3578D24D6D09A2852EEAACF42EC11`. The original evidence text is retained unchanged.
