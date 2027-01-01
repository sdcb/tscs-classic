# Experiment 0312: j03 signature namespace-qualified error displays before TS2719

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0312. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`. This round preserves all uncommitted Experiment 0309–0311 source, test and documentation changes. No subagent, cross-thread work, goal, network access, GPU, configuration change, deletion of prior evidence, commit, push, tag, release, version bump, AOT publish, full test run or performance sample was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28ff1fef62635e80a4f9fbddffdbe90904f703db3447215f137bcdd9710936e5`; frozen rc6 AOT `tscs.exe` SHA-256 `fe7002d0753e420c0352d0e35fdbf5352fbe8266670b66062d3d74fb0431dc02`. Frozen rc6 evidence remains read-only at `../p06-anchor/artifacts/night/rc6/runs/rc6-g2/`.

## Direct reproduction and scope split

The review counterexample was isolated at `artifacts/jan/signature222/inputs/namespace-interface-target.ts`: a namespaced interface `N.A` assigned to an unrelated type parameter named `A`.

- Fixed oracle: **TS2322**, `Type 'N.A' is not assignable to type 'A'.`, with the target explanation using `N.A`.
- Frozen rc6 AOT: **TS2322**, but both sides displayed short `A`.
- Current candidate after Experiment 0311 but before this fix: **TS2719**, both sides displayed short `A`.

The second static example with an empty `namespace N { export interface A {} }` was also measured in all three executables; it produces **no diagnostics** because the empty interface accepts the constrained `string` source. It is a static false positive and was not patched.

The confirmed regression came from comparing incomplete displays: `GetTypeNamesForErrorDisplay` invokes full qualification only when short displays collide, while `FormatFullyQualifiedDiagnosticTypeDisplay` only prefixed namespaced classes. Interfaces, enums and preserved aliases retained their short names, so `GetMismatchDescription` selected TS2719 against an unrelated type parameter. Fixed Go `getTypeNamesForErrorDisplay` applies fully qualified type rendering to any colliding type before `reportRelationError` compares the resulting names.

## Accepted metadata and formatting fix

- `InterfaceSymbol`, `TypeAliasSymbol` and `EnumSymbol` now carry optional namespace paths (default empty). Existing namespace binding sites in `Checker` and `ModuleBinder`, including synthetic nested-namespace binders, pass their already-known path.
- `TsType.AliasNamespacePath` and `EnumType.NamespacePath` carry the qualification metadata. Preserved alias kinds (object, union/intersection, function, tuple, mapped and conditional aliases) receive it when their alias display is assigned; mapped materialization, cloning and substitution copy it alongside `AliasDisplayName`.
- `FormatFullyQualifiedDiagnosticTypeDisplay` now qualifies classes, interfaces, enums and preserved aliases from original or materialized types before equality is tested. Relation truth and TS2719 selection remain unchanged; only the inputs to that selection become complete.
- Existing generic-interface `G<string>` versus type parameter `G` and primitive-alias `string` cases already differed in short display and remain unchanged; they are included as controls.

## Permanent positive and negative tests

`tests/TypeScriptCS.Tests/TypeParameterRelationFailureChainTests.cs` keeps its five Experiment 0309–0311 Facts and adds two Facts:

- `QualifiesNamespacedTypesBeforeSelectingTs2719`: 14-line oracle matrix covering namespaced interface, enum, object alias, primitive-alias control, generic-interface control, nested `N.M.Deep`, and constrained reverse assignment to `N.I`. All expected diagnostics are TS2322 with oracle-qualified displays.
- `QualifiesNamespacedPreservedAliasKinds`: function, tuple and mapped namespace aliases paired with same-named target type parameters; all three must remain TS2322 with `N.<Alias>` and no TS2719.

## Validation, raw evidence, TRX and bindings

- Offline single-node Release build/test used `-m:1 -nr:false -p:UseSharedCompilation=false -p:UseRazorBuildServer=false`.
- New test class **7/7**; core relation classes (`TypeParameterRelationFailureChainTests` + `TypeRelationsWave4Tests`) **13/13**; relation-keyword cohort **441/441**; additional TS2719 classes **35/35**; namespace/alias/enum/mapped cohort **90/90**; all zero failed and zero skipped.
- Final raw stdout/stderr/exit logs for oracle, frozen rc6 AOT and final candidate are under `artifacts/jan/signature222/raw-final/`. The pre-format intermediate logs remain under `raw/`; neither set was deleted.
- Primary `namespace-interface-target` normalized-LF stdout SHA-256: oracle and final candidate `bff0ecdec959ae5a8aceef4c40b12c0712455b956b64fd3319a4f0944ad3811b`; frozen differs (`81cccab0…12991a6f`).
- `namespace-display-matrix` normalized stdout: oracle and candidate `3729b4e6327387bb6c875e3dccfadd0ff8fca2a7d49673065d40508dfb7f969f` (14 lines); frozen differs. `namespace-preserved-alias-display`: oracle and candidate `447b966bf6f021626f3667507364e6ee3080b22bc0c9152152213fd058cc57ae` (6 lines); frozen differs.
- Frozen target `callSignatureAssignabilityInInheritance6` remains 51 lines and equal to oracle: normalized SHA-256 `79995fb18cf07248ff96dac25a34fae56cfc5191e0df52536af330858d191018`; the 0309–0311 gains are preserved.
- Final TRX: `artifacts/jan/signature222/trx/signature222-core-final.trx` (13/13), SHA-256 `c580b58d5682cf7142d012159e68d06fbe8d461cfc17915c11fd55be2804ce48`. The earlier `signature222-core.trx` is retained.
- SHA-256 binding manifest: `artifacts/jan/signature222/checksums.sha256` (128 entries covering external logical tool bindings, changed source/tests, inputs/probes, raw and raw-final logs, and TRX files). Final candidate CLI DLL SHA-256 is `d15b53f7126841557d930308b3c1ece5ca54dc19ee2dc7a7fcb6471ab185c6f3`; final test DLL is `90e124808e3f1a518981c4971db08cb5116b252940c08e252cae734525fad29c`.
- Candidate logs use CRLF while oracle logs use LF; equivalence above is computed after LF normalization, and raw files are hashed unchanged in the manifest.

## Rejected approaches and retained limits

- Rejected: special-casing only `N.A` or only interfaces. Oracle probes showed the same newly introduced TS2719 regression for namespaced enums, object/function/tuple/mapped aliases and nested namespaces.
- Rejected: disabling display-name TS2719 selection or changing `Mismatch`. That would undo the confirmed 0309–0311 contract; completing namespace qualification fixes the collision check without changing relation truth.
- Rejected: treating the empty-interface example as a bug; all three executables independently emitted no diagnostic.
- Deferred existing boundary: namespaced union alias `N.UnionAlias` renders as its union structure in frozen rc6 and final candidate, while oracle renders `N.UnionAlias`; both candidate versions emit TS2322, so this is an existing display gap rather than the TS2719 regression fixed here. The probe and raw logs are retained under `probes/namespace-alias-kinds.ts` and `raw-final/namespace-alias-kinds/`.
- Per task constraints, this round did not run the full xUnit gate, AOT publish, blind105, official949, TypeNeg, Vue/Hono or performance sampling. Frozen rc6 totals remain reference context, and the previously recorded alias-scope adjacent probe remains outside this fix.
