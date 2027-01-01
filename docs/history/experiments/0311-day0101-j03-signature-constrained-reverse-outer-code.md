# Experiment 0311: j03 signature constrained reverse assignment keeps outer diagnostic code

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0311. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`. This round preserves all uncommitted Experiment 0309/0310 source, test and documentation changes. No subagent, cross-thread work, goal, network access, GPU, configuration change, deletion of prior artifacts, commit, push, tag, release, version bump, AOT publish, full test run or performance sample was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Frozen rc6 evidence remains read-only at `../p06-anchor/artifacts/night/rc6/runs/rc6-g2/`.

## Direct reproduction

The review counterexample was isolated at `artifacts/jan/signature22/inputs/constrained-reverse-same-name.ts`: a constrained source type parameter `T extends string` assigned to a same-named interface-typed target variable.

- Fixed oracle: line 5, column 5, **TS2719** with the same-name suffix and chain `Type 'string' is not assignable to type 'T'.`
- Frozen rc6 AOT candidate: **TS2322**, same chain, no TS2719 suffix.
- Current candidate after Experiment 0310 but before this fix: message already contained the TS2719 suffix, but the diagnostic code remained **TS2322**.

The shared root cause was in the `sourceParameter.ActualConstraint` wrapper: when preserving a failed source-constraint chain, both `new RelationFailure(...)` branches copied `constraintFailure.PreferredCode` instead of the outer `mismatch.PreferredCode`. The outer relationship already selected the correct message and code; the inner constraint failure incorrectly overrode the top-level code. Fixed Go `internal/checker/relater.go::reportRelationError` chooses the top-level diagnostic after the source constraint relation fails, while retaining the constraint explanation chain.

## Accepted fix and permanent matrix

- `src/TypeScriptCS.Core/Semantic/TsType.cs` now preserves the inner chain while using `mismatch.PreferredCode` in both chain-retaining branches. No relation truth, message text, `Mismatch`, or `TypeParameterTargetFailure` behavior was changed.
- `tests/TypeScriptCS.Tests/TypeParameterRelationFailureChainTests.cs` keeps its four Experiment 0309/0310 Facts and adds a fifth Fact covering five positive/negative relationships:
  - same-name constrained string parameter to interface `T`: TS2719 with `string -> T` preserved;
  - different-name constrained string parameter `X` to interface `U`: TS2322;
  - same-name constrained object parameter to interface `T`: TS2719 with the missing-property chain preserved (the pre-fix candidate emitted TS2741);
  - different-name constrained object parameter `X` to interface `U`: TS2322 with the same missing-property chain (the pre-fix candidate also emitted TS2741);
  - a constrained type parameter `C` assigned to qualified `N.C`: TS2322 with `C`/`N.C` display names, proving the outer code is not converted to TS2719 by raw short-name equality.

## Validation

- Offline filesystem-only package-cache restore and single-node Release build/test used `-m:1 -nr:false -p:UseSharedCompilation=false -p:UseRazorBuildServer=false`.
- `TypeParameterRelationFailureChainTests`: **5/5 passed**, 0 failed, 0 skipped.
- Related classes filtered by `Relation|Assignab|Heritage|CallSignature|TypeParameter|GenericAlias|StringMapping`: **439/439 passed**, 0 failed, 0 skipped.
- Five additional classes containing TS2719/arbitrary-type assertions: **35/35 passed**, 0 failed, 0 skipped.
- `artifacts/jan/signature22/probes/constrained-reverse-matrix.ts`: candidate equals fixed oracle byte-for-byte (10 lines across all five scenarios).
- Frozen target `callSignatureAssignabilityInInheritance6` replay remains 51 lines and byte-identical to fixed oracle and frozen rc6 oracle stdout, SHA-256 `79995FB18CF07248FF96DAC25A34FAE56CFC5191E0DF52536AF330858D191018`. The 0309 and 0310 gains are preserved.

## Frozen candidate hash clarification

The frozen `candidate.stdout.log` for the target case contains CRLF line endings: 4,016 bytes with 11 CRLF pairs. Its raw-file SHA-256 is `161D446E2496B752D4937A9EAF7B050A2FCEF342F111F15DDAB516E091CBFE00`; after LF normalization it is `1CF4B8B5575727AE0A558EDB26A5F77E37B3578D24D6D09A2852EEAACF42EC11`, matching the frozen JSON `candidate.standardOutputSha256` and the value quoted in Experiment 0309. The frozen oracle log has no CRLF and hashes to `79995FB18CF07248FF96DAC25A34FAE56CFC5191E0DF52536AF330858D191018` in both forms. Experiment 0309's pre-fix candidate hash therefore used the harness's LF-normalized/JSON value; its raw log hash is `161D446E…FE00`. A corrigendum was appended to 0309 without removing its original text.

## Rejected approaches and limits

- Rejected: special-casing only the same-name string counterexample. The expanded oracle matrix showed inner `PreferredCode` also changed distinct-name object failures from oracle TS2322 to C# TS2741; using the outer `mismatch.PreferredCode` fixes both.
- Rejected: dropping the failed source-constraint chain and falling back to plain `Mismatch`. Both oracle and candidate retain the inner `string -> T` or missing-property chain; only the top-level code was wrong.
- Rejected: treating the frozen hash difference as a product defect or silently changing the old hash. Direct byte inspection separated CRLF raw bytes from the LF-normalized JSON/harness hash.
- Per task constraints, this round did not run the full xUnit gate, AOT publish, blind105, official949, TypeNeg, Vue/Hono or performance sampling. Prior alias-scope adjacent limitations remain outside this fix.
