# Experiment 0313: j03 signature recomputed enum namespace qualification and final variant audit

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0253 on that branch, renumbered to 0313. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`. This round preserves all uncommitted Experiment 0309–0312 source, test, documentation and evidence changes. No subagent, cross-thread work, goal, network access, GPU, configuration change, deletion of prior evidence, commit, push, tag, release, version bump, AOT publish, full test run or performance sample was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28ff1fef62635e80a4f9fbddffdbe90904f703db3447215f137bcdd9710936e5`; frozen rc6 AOT `tscs.exe` SHA-256 `fe7002d0753e420c0352d0e35fdbf5352fbe8266670b66062d3d74fb0431dc02`. Frozen rc6 evidence remains read-only at `../p06-anchor/artifacts/night/rc6/runs/rc6-g2/`.

## Direct reproduction

The review counterexample was isolated at `artifacts/jan/signatureFinal/inputs/enum-recomputed-target.ts` (`export enum E { A = 1, B = E.A }` assigned from `N.E` to an unrelated type parameter `E`).

- Fixed oracle: **TS2322**, `Type 'N.E' is not assignable to type 'E'.`, with `'E'` arbitrary-type explanation against `N.E`.
- Frozen rc6 AOT: **TS2322**, both sides displayed short `E`.
- Candidate before this round's fix: **TS2719**, both sides displayed short `E`.

The initial `EnumType` carried `NamespacePath`, but the checker evaluator replaced it through `ResolveNumericEnumType` without forwarding that path. Stream narrowing, computed enum-member types and generalized enum-literal failures had the same metadata loss, so `GetMismatchDescription` again compared incomplete short names.

## Accepted same-root-cause propagation

- `TypeResolver.ResolveNumericEnumType` passes `declared.NamespacePath` into replacement `EnumType`; computed enum-member types do the same. Enum-member `LiteralType`s carry `EnumNamespacePath` in both direct and nominal construction branches.
- `Checker.Flow` forwards `enumType.NamespacePath` in `CreateFlowEnumMemberType` and both numeric narrowing rebuilds; flow member literals also carry the path.
- `Checker.Helpers.GeneralizeEnumLiteralRelationFailure` now groups enum literals by namespace path plus enum name and passes the literal's path into the synthetic `EnumType`.
- Relation truth, diagnostic text selection, and all prior tests were preserved; only the existing namespace metadata is propagated to rebuilt enum/literal representations.

## Permanent regression test

`tests/TypeScriptCS.Tests/TypeParameterRelationFailureChainTests.cs` keeps its seven Experiment 0309–0312 Facts and adds `QualifiesRecomputedEnumsAcrossForwardReverseAndNarrowingPaths`. The 17-line oracle matrix covers: reviewer recomputed enum, merged numeric enum, nested-namespace recomputed enum, numeric enum literal source, unconstrained and constrained reverse assignments to `N.E`, and three flow-narrowed assignment paths. The class now has **8 Facts**.

## One-time variant matrix and new-versus-baseline split

New TS2719 regressions reproduced against frozen rc6 and fixed in this round:

- recomputed `E`, const numeric enum `CE`, merged enum `M`, nested `N.Deep.D`;
- reverse unconstrained and constrained type-parameter assignments to recomputed `N.E`;
- `Checker.Flow` narrowed literal path (pre-fix TS2719, frozen TS2322, final matches oracle);
- generalized direct enum-member literal (pre-fix emitted TS2719 suffix inside TS2322, frozen emitted plain short `E/E`, final matches oracle `N.E/E`).

Variant probes under `artifacts/jan/signatureFinal/probes/` also covered short-name collisions, distinct display names, namespaces/nested namespaces, declaration order, member order/merging, forward and reverse assignments, object/intersection/conditional/generic/enum aliases, function/tuple/mapped aliases from 0312, and flow-narrowed enum values.

The following differences remain equal to frozen rc6 and are outside this round's new-TS2719 fix:

- const enum self-referential member still emits the pre-existing extra candidate TS2474;
- string enum source still displays `S.A | S.B` where oracle prints `N.S`;
- namespace enum alias renders `E` instead of oracle `N.E`;
- an enum declared after its consumer still renders short `Before` instead of oracle `N.Before`;
- generalized enum/boolean and enum/number unions still render `true | E` / `1 | E` instead of oracle `boolean | N.E` / `number`;
- reverse intersection alias has the oracle-qualified `Inter`/`N.Inter` names after 0312, but still lacks oracle's existing `Inter -> { x: string; }` chain (also absent in frozen rc6);
- namespaced union alias `N.UnionAlias` and the prior alias-scope resolver probe remain the previously recorded existing boundaries.

Static risk audit: all direct `new EnumType` sites plus the target-typed computed-member constructor now carry namespace metadata. Other `AliasDisplayName` rebuild copies in `Checker`, `Checker.Helpers`, `TypeResolver` and `TsType` still do not mirror `AliasNamespacePath`; the alias variant matrix produced no new TS2719 regression, so no broad refactor was made.

## Validation, raw evidence, TRX and bindings

- Offline single-node Release build/test used `-m:1 -nr:false -p:UseSharedCompilation=false -p:UseRazorBuildServer=false`.
- New test class **8/8**; core relation classes (`TypeParameterRelationFailureChainTests` + `TypeRelationsWave4Tests`) **14/14**; relation-keyword cohort **442/442**; extra TS2719 classes **35/35**; enum/flow narrowing classes **76/76**; namespace/alias/enum/mapped cohort **90/90**; all zero failed and zero skipped.
- `artifacts/jan/signatureFinal/raw-final/` contains raw stdout/stderr/exit logs for fixed oracle, frozen rc6 AOT and final candidate across nine inputs: the review enum, final matrix, enum/alias/flow/generalized variants, both 0312 targets, and frozen `callSignatureAssignabilityInInheritance6`.
- Normalized-LF stdout SHA-256 (oracle = final candidate; frozen differs): review enum `b9b410cc1a00da9d51b8f39bfaf568509bcac7f2bd384819f44e026bc107322d`; final matrix `1a61a665cefb13ee18ae1c0256457ce760c4aa5c206e21e2f7af17faf5c1fc60`; flow variants `56f8c441a97d5140307f76df64cd8d92f169315e151c772b71f87b25095d779b`; namespace-interface target `bff0ecdec959ae5a8aceef4c40b12c0712455b956b64fd3319a4f0944ad3811b`; namespace display matrix `3729b4e6327387bb6c875e3dccfadd0ff8fca2a7d49673065d40508dfb7f969f`; frozen target 51-line output `79995fb18cf07248ff96dac25a34fae56cfc5191e0df52536af330858d191018`.
- Final TRX `artifacts/jan/signatureFinal/trx/signatureFinal-core.trx` (14/14), SHA-256 `7e78a18116f6959b67eaaecb7a55b8daacda31f77447caeb4cef5166a4ae8f4e`. Earlier `artifacts/jan/signature222/` evidence remains untouched.
- SHA-256 manifest `artifacts/jan/signatureFinal/checksums.sha256` has **103 entries** covering external logical tool bindings, eight changed semantic source files, permanent test, inputs/probes, raw-final logs and TRX. Final candidate CLI DLL SHA-256 is `1b3eaee474e849770a30c966927de12d2834f28016cc29affa2b12c5795eb20f`; final test DLL is `6d10a898eb2b43dcd668b84478316e8cfb6fdb669f2026c5a523619323496108`.
- Candidate raw logs use CRLF and oracle logs use LF; equivalence is computed after LF normalization while the manifest hashes raw files unchanged.

## Rejected approaches and limits

- Rejected: patching only `ResolveNumericEnumType` for the review example. Flow narrowing, enum-member literals and generalized literal failures shared the defect and were fixed from the same metadata source.
- Rejected: changing TS2719 or relation semantics to hide enum display gaps. Existing frozen-equivalent boundaries remain recorded rather than expanded into unrelated formatting rewrites.
- Rejected: broad propagation refactor across every `AliasDisplayName` copy without a failing oracle variant.
- Per task constraints, this round did not run the full xUnit gate, AOT publish, blind105, official949, TypeNeg, Vue/Hono or performance sampling. Frozen rc6 totals remain reference context.
