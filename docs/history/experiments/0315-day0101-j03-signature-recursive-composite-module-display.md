# Experiment 0315: j03 signature recursive module-qualified composite display

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0255 on that branch, renumbered to 0315. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`. This round preserves all uncommitted Experiment 0309–0314 source, test, documentation and evidence changes. No subagent, cross-thread work, goal, network access, GPU, configuration change, deletion of prior evidence, commit, push, tag, release, version bump, AOT publish, full test run or performance sample was used. Every build/test command ran at repository root through `. ../j03-another/artifacts/jan/permit/BuildSlot.ps1; Invoke-JanBuild { ... }`; every batch probe used `artifacts/jan/sigFixFinal/Invoke-Bounded.ps1` with a 30-second timeout, Windows Job Object 2 GiB process/job limit, and file-redirected stdout/stderr.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28ff1fef62635e80a4f9fbddffdbe90904f703db3447215f137bcdd9710936e5`; frozen rc6 AOT `tscs.exe` SHA-256 `fe7002d0753e420c0352d0e35fdbf5352fbe8266670b66062d3d74fb0431dc02`.

## Direct reproduction

The review counterexample was isolated at `artifacts/jan/sigFixFinal/cases/composite-array`: `a.ts`/`b.ts` export incompatible `class A`; `main.ts` assigns `A1[]` to `A2[]` through renamed imports.

- Fixed oracle: **TS2322**, `Type 'import("<CASE>/a").A[]' is not assignable to type 'import("<CASE>/b").A[]'.`, with element and property chain.
- Frozen rc6 AOT: **TS2322**, short `A[]` on both sides.
- Candidate before this fix: **TS2719**, short `A[]` both sides, while the inner element chain was already qualified.

The previous module display fix only qualified the outermost named type. `ArrayType`, `TupleType`, generic arguments, anonymous objects and nested callable signatures rendered short member displays, so outer equal strings still selected TS2719 or added a false TS2719 suffix.

## Accepted recursive display changes

- `FormatFullyQualifiedDiagnosticTypeDisplay` now recursively formats array/readonly-array elements, tuple elements/rest elements, generic class/interface/alias type arguments, union/intersection members, anonymous object properties/index signatures/call/construct signatures, function signatures (including optional parameters, type parameters and predicates), and constructor signatures.
- Generic alias result types carry `AliasTypeArguments`; mapped/deferred materialization copies preserve alias type arguments, namespace path and external module specifier. Generic class instances now populate ordered `GenericArguments` like interfaces, fixing `Holder<A>`.
- A type-identity recursion stack guards the qualified formatter and returns the existing `{ ... }` placeholder on cyclic re-entry. This fixed a real stack overflow found by the relation cohort in `NamedFunctionExpressionSelfBindingSupportsShadowingAndAnnotations`; the pre-fix stack trace is retained at `artifacts/jan/sigFixFinal/expression-stack.log`.
- Existing relation truth, TS2719 selection, direct function-specific formatting and prior namespace/module rules are unchanged. Direct functions/call signatures remain the frozen baseline boundary rather than being folded into this composite fix.

## Permanent tests

`tests/TypeScriptCS.Tests/ExternalModuleTypeDisplayTests.cs` keeps its two Experiment 0314 Facts and adds three multi-file Facts:

- `QualifiesCrossModuleCompositeContainersAndGenericAliases`: arrays, readonly arrays, tuples, nested tuples, `Box<A>`, `Box<A[]>`, generic tuple alias `Pair<A>`, and generic class `Holder<A>`; seven exact oracle diagnostics.
- `QualifiesCompositeDisplaysAcrossReverseOrderAliasAndDistinctNames`: reverse arrays, swapped tuple position, reverse Box/Pair arguments, distinct `A[]`/`B[]` control (no source collision), local same-module zero-error control, and imported-array-to-local-array direction.
- `QualifiesAnonymousObjectAndUnionMembersButNotDistinctLocalNames`: anonymous object member, union member and `Promise<A>` generic argument.

## Variant matrix: exact and baseline boundaries

Raw final outputs for 14 inputs are under `artifacts/jan/sigFixFinal/raw-final/`. Eight candidate outputs equal oracle after LF normalization:

- `composite-array` (`4cc9868c…d1e4e4`), `composite-containers` (`fe24ebcc…7865a8`), `composite-variants` (`5cabf206…972f683`), `composite-builtin-generic` (`f5f076dc…c9b867`), `top-level-same-classes` (`e2c23367…e6c54`), `module-positive-negative` (`19720b65…d55804`), frozen 51-line target (`79995fb1…191018`), recomputed-enum target (`b9b410cc…107322d`).

Six inputs retain frozen-existing boundaries while their new composite qualification is fixed:

- `composite-functions`: direct function/optional/constructor/generic-function outer displays remain short TS2322 as in frozen rc6; oracle full qualification remains an existing gap. Inner cross-module chains now qualify.
- `composite-structural`: anonymous object, union and local/imported arrays match oracle; intersection still lacks oracle's existing inner `Type 'A & { q: 1; }' …` explanation line (frozen also lacked it).
- `composite-callable-containers`: array/tuple/Box of function types now match oracle outer text; inner function-signature failure chain remains short as in frozen.
- `composite-object-members`: optional/readonly properties, method declaration and index signature outer text match oracle; direct call-signature object and inner method signature chain remain the frozen function-display boundary.
- `composite-tuple-modifiers`: nested element module qualification works; labeled/optional tuple labels and `?` remain omitted exactly as in frozen (oracle includes them).
- `composite-generic-variants`: `Holder<A>` and `Fn<A>[]` outer text match oracle; direct function alias `Fn<A>` remains short as in frozen.

Earlier recorded boundaries (enum-to-enum matrix omission, union alias, enum-flow short name comparison, alias-scope) remain unchanged and outside this round's confirmed new-TS2719 fix.

## Validation, TRX and bindings

- New module test class **5/5**; core classes (`ExternalModuleTypeDisplayTests` + `TypeParameterRelationFailureChainTests` + `TypeRelationsWave4Tests`) **19/19**; additional self-recursive expression regression **1/1** (combined run **20/20**).
- Relation-keyword cohort **443/443**; extra TS2719 classes **35/35**; enum/flow classes **76/76**; namespace/alias/enum/mapped cohort **90/90**; all zero failed and zero skipped.
- Final TRX `artifacts/jan/sigFixFinal/trx/sigFixFinal-core.trx` (19/19), SHA-256 `7194fb3102bbba9eb6f95b67209d5f0a3b388d571fed087157be9af0d817cf12`.
- SHA-256 manifest `artifacts/jan/sigFixFinal/checksums.sha256` has **278 entries** covering logical tool bindings, nine changed semantic sources, three test files, bounded probe runner, pre-fix stack log, all isolated cases, repro/matrix-initial/matrix-after/raw-final logs and TRX.
- Final candidate CLI DLL SHA-256 is `780c5584c9fcb2ba2f999b5c7f4900b0762a1274b6eeee75e6406d45b119f8bf`; final test DLL is `385b306b08ff173fa39d79f7665c7b192c068b602016b0d72ff4a55a18b9d561`.
- Candidate raw logs are CRLF and oracle logs LF; equivalence is measured after LF normalization, while checksums bind raw bytes unchanged.

## Rejected approaches and limits

- Rejected: special-casing the review array example. Tuple, generic arguments, aliases, anonymous objects and object members shared the same recursive-display gap and were fixed from the same formatter.
- Rejected: fixing direct function-specific formatting without an identity guard or expanding existing function-display semantics; that would turn a frozen baseline difference into a broader behavior change. The recursive formatter is used for composite containers while direct function diagnostics remain baseline-equivalent.
- Rejected: accepting the relation cohort stack overflow as flaky; the exact single-test stack log was captured, a typed recursion guard was added, and the failing test plus core classes passed.
- Per task constraints, no full xUnit gate, AOT publish, blind105, official949, TypeNeg, Vue/Hono or performance sampling was run.
