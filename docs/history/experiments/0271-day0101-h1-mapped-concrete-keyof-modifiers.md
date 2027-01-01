# Experiment 0271: day0101 h1 Hono concrete keyof mapped optional modifiers

> Integration provenance (2027-01-01): migrated from the `j03-hono` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0271. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 元旦冲刺 / `j03-hono` h1.
- Status: **Accepted uncommitted local fix** on base `8500b3e`. It fixes concrete
  `keyof Source` mapped-type modifier inheritance for the Hono secure-headers cluster and
  adds one permanent regression Fact. No commit, push, tag, release, version change,
  configuration change, AOT build, full xUnit run, full gate, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  The frozen 0.6.0 baseline and read-only R6 Hono evidence were used only as comparison evidence.
- New ignored evidence lives under `artifacts/jan/h1/`. Inputs are under
  `probes/mapped-modifiers/`; fixed-Go captures are under `evidence/mapped-modifiers/`;
  built-CLI Hono candidate output is under `evidence/hono-check/`.

## Confirmed oracle boundaries

The minimal oracle input is `artifacts/jan/h1/probes/mapped-modifiers/input.ts`. Fixed Go exits 2
with seven diagnostics:

1. `(12,8) TS2540` and `(13,8) TS2540`: concrete `{ [K in keyof Source]: [string, string] }`
   preserves source `readonly` on `requiredRo` and `optionalRo`.
2. `(15,7) TS2741`: omitting optional source properties is legal; only required `requiredRo` is missing.
3. `(18,7) TS2739`: `-?` removes source optionality, so `optional` and `optionalRo` become required.
4. `(25,7) TS2741`: non-homomorphic `K in 'required' | 'optional'` does not copy `optional?`.
5. `(35,10) TS2540`: key remapping with `as` still inherits `readonly` from the original source key.
6. `(40,18) TS2540`: explicit `readonly [K in keyof Source]` still makes a non-readonly source key readonly.

The same input also has no diagnostics for `-readonly` removal, string/number index-signature
mappings, explicit `?`, and remapped omission of optional source keys. Raw fixed-Go output is
`artifacts/jan/h1/evidence/mapped-modifiers/oracle.stdout.txt`.

## Accepted implementation

- `TypeOperations.ResolveMappedCore` now derives a separate `modifierSource`:
  `projectedSource ?? GetKeyOfModifierSource(mapped)`.
- `GetKeyOfModifierSource` accepts only a resolved `KeyOfType` whose materialized target is an
  `ObjectType` or `IntersectionType`. It does not set `HomomorphicSource` and does not change
  `MappedType.IsHomomorphic`, so union distribution, array/tuple remapping, and primitive
  preservation remain limited to generic homomorphic mapped types.
- Source properties from `modifierSource` only supply `IsOptional`/`IsReadonly` inheritance and the
  existing `-?`/`-readonly` removal logic. `sourcePropertyType` is still passed to
  `ResolveMappedProperties` only when `projectedSource` came from a true `T[K]` projection,
  preventing a concrete `keyof` mapping with another value template (such as `[string, string]`)
  from substituting the source property's type.
- Provenance comments in `src/TypeScriptCS.Core/Semantic/DeferredTypes.cs` cite pinned
  `internal/checker/checker.go` `getModifiersTypeFromMappedType / resolveMappedTypeMembers`.
- One permanent Fact was added in
  `tests/TypeScriptCS.Tests/MappedTypeConcreteKeyOfModifierRegressionTests.cs`. It asserts the
  seven oracle diagnostics above while keeping optional/readonly preservation, explicit and
  removing modifiers, non-homomorphic keys, index mappings, and key remapping in one minimal case.

## Rejected variants

- **Reuse `projectedSource` directly and keep `sourcePropertyType`:** rejected because
  `ResolveMappedPropertyValue` returns `sourcePropertyType` verbatim when non-null. For a
  concrete `keyof Source` mapping whose template is `[string, string]` (Hono's `HeadersMap`),
  that would replace the mapped value with the original source property type.
- **Mark concrete `keyof Source` as `IsHomomorphic`:** rejected because `IsHomomorphic` also gates
  generic homomorphic distribution and array/tuple specialization. Modifier inheritance is needed
  without changing those semantics.
- **Stop modifier copying when `as` key remapping is present:** rejected by the fixed-Go oracle
  above (TS2540 at remapped `getRequiredRo` and legal omission of remapped optional keys).
- **Accept arbitrary key unions as modifier sources:** rejected; helper is restricted to
  `KeyOfType` over materialized object/intersection targets, preserving the non-homomorphic
  `Plain` TS2741 boundary and leaving string/number index mappings unchanged.

## Verification

- Offline local-feed restore completed; no network source was used.
- Offline single-node build:
  `dotnet build tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false`
  succeeded with 0 warnings and 0 errors.
- New regression alone: **1/1** passed.
- Targeted mapped subset (`FullyQualifiedName~Mapped` plus
  `OptionalPropertyReadAndPresenceRegressionTests`): **182/182** passed, 0 skipped.
- Built source CLI against the frozen Hono check input: exit 2, diagnostics **31 -> 30**, with
  exactly one normalized diff: the removed `src/middleware/secure-headers/secure-headers.ts(95,7)
  TS2740`. No diagnostics were added or changed. Raw candidate output and summary are under
  `artifacts/jan/h1/evidence/hono-check/`.
- `git diff --check` is clean. No product baseline, gate, or expected result was weakened.

## Retained limitations

- Only mapped-type targeted xUnit and one built-CLI Hono check were run. No full suite, full
  project gate, AOT, or performance claim was made; this uncommitted change is not a new anchor.
- Hono retains 30 other diagnostics from the frozen baseline; this experiment resolves only the
  confirmed concrete-`keyof` optional/readonly modifier cluster.
