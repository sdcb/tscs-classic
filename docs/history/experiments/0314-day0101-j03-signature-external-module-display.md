# Experiment 0314: j03 signature external-module type display for TS2719 separation

> Integration provenance (2027-01-01): migrated from `j03-signature` uncommitted final series; originally Experiment 0254 on that branch, renumbered to 0314. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Worktree: `holiday/j03-signature`. This round preserves all uncommitted Experiment 0309–0313 source, test, documentation and evidence changes. No subagent, cross-thread work, goal, network access, GPU, configuration change, deletion of prior evidence, commit, push, tag, release, version bump, AOT publish, full test run or performance sample was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28ff1fef62635e80a4f9fbddffdbe90904f703db3447215f137bcdd9710936e5`; frozen rc6 AOT `tscs.exe` SHA-256 `fe7002d0753e420c0352d0e35fdbf5352fbe8266670b66062d3d74fb0431dc02`.

## Direct reproduction from riskB

The `../j03-emit/artifacts/jan/riskB` blocker `top-level-same-classes` was isolated at `artifacts/jan/sigFix/cases/top-level-same-classes`: `a.ts` and `b.ts` each export `class A` with incompatible `p` types, assigned through renamed imports in `main.ts`.

- Fixed oracle: **TS2322**, `Type 'import("<CASE>/a").A' is not assignable to type 'import("<CASE>/b").A'.`, followed by the `p` chain.
- Frozen rc6 AOT: **TS2322**, short `A` on both sides.
- Candidate after Experiment 0313: **TS2719** with short `A` on both sides.

The regression came from Experiment 0312/0313 comparing displays after namespace qualification, while symbols declared in external modules still rendered as their short top-level names. Two distinct external-module classes therefore compared equal and selected TS2719.

## Accepted module-display propagation

- `TypeResolver.GetExternalModuleSpecifier` normalizes a checker source path to forward slashes and strips pinned TypeScript extensions. `ClassSymbol`, `InterfaceSymbol`, `TypeAliasSymbol` and `EnumSymbol` carry the external-module specifier when registered from external-module `Checker` or `ModuleBinder` roots; synthetic nested-namespace binders inherit their root module while retaining the namespace path.
- `TsType.AliasExternalModuleSpecifier`, `MappedType` propagation, enum-member literals and rebuilt `EnumType` instances carry the same metadata through alias instantiation/materialization, enum recomputation, flow narrowing and enum-literal generalization.
- `FormatFullyQualifiedDiagnosticTypeDisplay` now emits `import("<module>").Name`, or module prefix plus namespace prefix (`import("<module>").N.C`). It applies only after the existing collision check requires fully qualified rendering.
- `SemanticDiagnosticContext` carries the active checker file's external-module specifier. Foreign-module symbols receive `import(...)`; a local class/interface declared in the same checking module keeps its short name. Unrenamed accessible imports remain module-qualified, matching independent oracle measurement.
- Relation truth, TS2719 selection and all prior namespace behavior were left unchanged.

## Permanent positive and negative tests

`tests/TypeScriptCS.Tests/ExternalModuleTypeDisplayTests.cs` adds two multi-file Facts:

- `ReportsCrossModuleSameNamedClassesWithModuleQualifiedDisplays`: bidirectional `a.ts`/`b.ts` class assignments produce TS2322 with qualified import displays and property chains; re-importing the same class from `a.ts` under another alias produces no diagnostic.
- `QualifiesCrossModuleTypesWhileKeepingSameModuleNamesShort`: covers cross-module interface, object type alias, nested namespace class and imported enum to target type parameter, plus local class/interface in `main.ts` versus imported types. Local types remain short `C`/`I`, while foreign types use `import("<module>").Name`.

All eight Experiment 0309–0313 Facts in `TypeParameterRelationFailureChainTests` remain unchanged.

## Validation, raw evidence, TRX and bindings

- Offline single-node Release build/test used `-m:1 -nr:false -p:UseSharedCompilation=false -p:UseRazorBuildServer=false`.
- New module-display class **2/2**; combined core classes (`ExternalModuleTypeDisplayTests` + `TypeParameterRelationFailureChainTests` + `TypeRelationsWave4Tests`) **16/16**; relation-keyword cohort **442/442**; extra TS2719 classes **35/35**; enum/flow classes **76/76**; namespace/alias/enum/mapped cohort **90/90**; all zero failed and zero skipped.
- `artifacts/jan/sigFix/raw-final/` retains oracle, frozen rc6 AOT and final-candidate stdout/stderr/exit for eight inputs: riskB class case, bidirectional class case, module display matrix, module enum/local case, module positive/negative case, accessible-import case, frozen `callSignatureAssignabilityInInheritance6`, and recomputed-enum target.
- Seven of eight candidate outputs equal oracle after LF normalization: riskB class case (`e2c23367…e6c6e54`), bidirectional (`3e0774a3…d17985`), enum/local (`4a3fc5c1…19b096`), positive/negative (`19720b65…d55804`), accessible import (`50723440…c0acea`), frozen target 51 lines (`79995fb1…191018`), recomputed enum (`b9b410cc…107322d`).
- `module-display-matrix` candidate retains the frozen rc6 existing omission of enum-to-enum E assignment (12 lines versus oracle 13), while the four emitted class/interface/alias/nested-namespace diagnostics now exactly match oracle module-qualified text. Frozen also emitted only 12 lines; this is an existing relation gap, not a new TS2719 regression.
- Final TRX `artifacts/jan/sigFix/trx/sigFix-core.trx` (16/16), SHA-256 `8c1ce264c3cc1d9396913267a41fb4c1eabc324f9fa135c76231c033e809d36d`.
- SHA-256 manifest `artifacts/jan/sigFix/checksums.sha256` has **128 entries** covering external logical tool bindings, nine changed semantic source files, three relation/module test files, isolated cases/inputs/probes, raw-final logs and TRX. Final candidate CLI DLL SHA-256 is `beaa6c991e56edf8f2c22e542219fb57798d776444c3f41a7914c085515b4316`; final test DLL is `b9716de630efa54abcee3c6963b7ee326a65055dd3e0098b6ff5fb345e1f0293`.
- Candidate raw logs use CRLF and oracle logs LF; equivalence is measured after LF normalization while checksums bind raw files unchanged.

## Rejected approaches and retained limits

- Rejected: qualifying every external-module symbol unconditionally. Local `main.ts` classes/interfaces would wrongly become `import("<main>...")`; the active diagnostic-module context keeps same-module symbols short.
- Rejected: suppressing TS2719 by identity or weakening the TS2719 check. Cross-module symbols are distinct, but oracle requires TS2322 with module-qualified displays; completing the display is the general fix.
- Rejected: special-casing class `A` or a file basename. The same metadata path is exercised for classes, interfaces, aliases, enums and nested namespaces.
- Retained existing boundaries: the module matrix's enum-to-enum relation omission, earlier union-alias/enum-flow/alias-scope boundaries, and frozen rc6 formatting totals. Per task constraints, no full xUnit gate, AOT publish, blind105, official949, TypeNeg, Vue/Hono or performance sampling was run.
