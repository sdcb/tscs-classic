# Experiment 0310: j03 signature identically-named target type-parameter TS2719

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0310. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`. This round preserves the uncommitted Experiment 0309 candidate and appends the reviewer-directed fix, regression coverage and this record. No subagent, cross-thread work, goal, network access, GPU, configuration change, deletion of prior artifacts, commit, push, tag, release, version bump, AOT publish, full test run or performance sample was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Frozen rc6 evidence remains read-only at `../p06-anchor/artifacts/night/rc6/runs/rc6-g2/`.

## Direct reproduction

The review counterexample was isolated at `artifacts/jan/signature2/inputs/identically-named-assignment.ts`: an `interface T` value assigned to an unrelated type parameter `T` of `class Foo<T>`.

- Fixed oracle: line 5, column 11, **TS2719** with `Two different types with this name exist, but they are unrelated.` and the arbitrary-type chain.
- Frozen rc6 AOT candidate `publish/win-x64-aot-rc6-g2/tscs.exe`: **TS2322** with the same arbitrary-type chain.
- Current candidate before this round's fix: **TS2322**, confirming the reviewer's static finding rather than a stale-boundary false positive.

The root cause was in `TypeParameterTargetFailure`: it formatted raw `DisplayName` values and left `PreferredCode` unset, bypassing the post-qualification `GetTypeNamesForErrorDisplay` TS2719 decision used by `Mismatch`. Fixed Go `internal/checker/relater.go::reportRelationError` computes the error-display names first, emits the target type-parameter explanation, and then selects TS2719 when the resulting display names are equal. The reverse assignment already reached `Mismatch` and selected TS2719, explaining the asymmetry.

## Accepted fix and permanent tests

- `src/TypeScriptCS.Core/Semantic/TsType.cs` now shares `GetMismatchDescription` between `Mismatch` and `TypeParameterTargetFailure`. The helper returns the post-qualification source/target display names, the complete message (including TS2719 suffix when equal) and `PreferredCode=2719` only for equal displays.
- `TypeParameterTargetFailure` uses those display names for its arbitrary-type or different-subtype explanation and propagates the preferred code through direct, string-mapping and union-member failure returns. Non-equal targets keep the prior null preferred-code behavior so existing TS2322 context handling is unchanged.
- `tests/TypeScriptCS.Tests/TypeParameterRelationFailureChainTests.cs` keeps both Experiment 0309 Facts and adds two Facts. The first covers a named interface assigned to an unconstrained and a constrained unrelated target type parameter (both TS2719 with distinct explanations), a differently named target (TS2322), the reverse assignment (TS2719), a same-identity control (no diagnostic) and `N.C` to type parameter `C` (qualified TS2322 without TS2719). The second locks the union constraint chain whose nested `T -> T` explanation carries TS2719 while the outer `T | U -> T` diagnostic remains TS2322.

## Validation

- Offline filesystem-only package-cache restore and single-node Release build/test used `-m:1 -nr:false -p:UseSharedCompilation=false -p:UseRazorBuildServer=false`.
- New `TypeParameterRelationFailureChainTests`: **4/4 passed**, 0 failed, 0 skipped.
- Related classes filtered by `Relation|Assignab|Heritage|CallSignature|TypeParameter|GenericAlias|StringMapping`: **438/438 passed**, 0 failed, 0 skipped.
- Five additional classes containing TS2719/arbitrary-type assertions: **35/35 passed**, 0 failed, 0 skipped.
- `artifacts/jan/signature2/probes/identically-named-matrix.ts`: candidate equals fixed oracle byte-for-byte (9 lines), covering TS2719 positive cases, reverse direction and the qualified TS2322 negative case.
- `artifacts/jan/signature2/probes/union-target.ts`: candidate equals fixed oracle byte-for-byte (4 lines), including the nested TS2719 explanation.
- Frozen target `callSignatureAssignabilityInInheritance6` replay remains 51 lines and byte-identical to both fixed oracle and frozen rc6 oracle stdout, SHA-256 `79995FB18CF07248FF96DAC25A34FAE56CFC5191E0DF52536AF330858D191018`. Experiment 0309's TS2430 chains and raw-parity gain are preserved.

## Rejected approaches and limits

- Rejected: patching only the bare `TypeParameterTargetFailure` call site for the single review example. Oracle probes proved constrained targets, qualified-name negatives and recursive union explanations all share the same decision and would remain wrong.
- Rejected: comparing raw `DisplayName` strings. The fixed oracle reports `N.C` to `C` as TS2322 with both display sites qualified; raw equality would falsely emit TS2719 and lose qualification.
- Rejected: treating the old TS2322 output as an accepted boundary. Three independent executions (oracle, frozen AOT and pre-fix current candidate) separated expected oracle behavior from the reproducible candidate defect.
- Per task constraints, this round did not run the full xUnit gate, AOT, blind105, official949, TypeNeg, Vue/Hono or performance sampling. Frozen rc6 totals remain reference context, and the previously recorded alias-scope adjacent probe remains outside this fix.
