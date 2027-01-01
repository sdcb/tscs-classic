# Experiment 0274: day0101 h1222 Hono projected index modifier-source narrowing

> Integration provenance (2027-01-01): migrated from the `j03-hono` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0274. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 元旦冲刺 / `j03-hono` h1222.
- Status: **Accepted uncommitted follow-up correction to Experiments 0271–0273**
  on base `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`. It removes the h122 index-signature
  false positive caused by treating a `T[P]` value template as a `keyof` modifier source while
  preserving direct `keyof` readonly index inheritance, explicit modifiers, and all prior
  intersection/property gains. No commit, push, tag, release, version/configuration change,
  AOT build, full xUnit run, full gate, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence is isolated under `artifacts/jan/h1222/`: `probes/` contains all inputs,
  `evidence-prefix/` contains pre-fix oracle/frozen-baseline/h122-candidate runs,
  `evidence-final/` contains final-candidate raw outputs, TRX files, and
  `binding-hashes.json`.

## Confirmed three-way reproduction

- **Review counterexample — non-keyof string index projection:**
  `type Source = { readonly [key: string]: number }; type Mapped = { [P in string]: Source[P] }; m["x"] = 1`.
  Fixed Go and frozen 0.6.0 baseline both exit 0; the pre-fix h122 candidate exits 2 with
  `input.ts(4,1) TS2542 Index signature in type 'Mapped' only permits reading`.
- **Analogous number index projection:** `{ [P in number]: Source[P] }; m[0] = 1` also exits 0
  on fixed Go and frozen baseline, while the pre-fix candidate falsely reports TS2542.
- **Explicit readonly control:** `{ readonly [P in string]: Source[P] }` exits 2 with TS2542 on
  fixed Go, frozen baseline, and candidate.
- **Direct keyof control:** `{ [P in keyof Source]: Source[P] }` exits 2 with TS2542 on fixed Go
  and candidate; frozen baseline exits 0, confirming the 0272/0273 retained benefit.
- **Combined boundary capture:** fixed Go reports only explicit-readonly and direct-keyof TS2542
  (lines 13 and 17); non-keyof string/number projections and `-readonly` direct keyof remain
  writable. Final candidate matches this output exactly.

Pre-fix raw outputs and summary are under `artifacts/jan/h1222/evidence-prefix/`.

## Accepted narrowing

- `TypeOperations.ResolveMappedCore` now keeps two distinct sources:
  `projectedSource` from the `T[P]` value shape and `keyOfModifierSource` from
  `GetKeyOfModifierSource(mapped)`. Property modifier recovery still uses
  `modifierSource = projectedSource ?? keyOfModifierSource`, preserving existing property
  projection behavior.
- `AddMappedIndexSignature` now receives only `keyOfModifierSource`. A non-keyof constraint
  such as `[P in string]` or `[P in number]` therefore generates writable index signatures unless
  the mapped declaration itself says `readonly`. Explicit `readonly` and `-readonly` continue to
  follow the existing modifier rules.
- Direct `keyof Source` and generic type-parameter constraints retain `ModifierSource` from 0272,
  so direct `keyof` readonly string/number index signatures still inherit readonly.
- A source comment cites pinned `getModifiersTypeFromMappedType`: index modifier inheritance is
  tied to the constraint (`keyof`/Index), not a `T[P]` template shape alone.
- A fourth permanent Fact in
  `tests/TypeScriptCS.Tests/MappedTypeConcreteKeyOfModifierRegressionTests.cs` asserts the two
  oracle diagnostics for explicit readonly and direct keyof while requiring both non-keyof
  projections and `-readonly` direct keyof to remain diagnostic-free.

## Rejected variants

- **Continue using `projectedSource` as the index modifier source:** rejected; it is the confirmed
  TS2542 false positive for `Source[P]` with wide string/number constraints.
- **Remove `projectedSource` from property modifier recovery as well:** rejected as broader than
  the confirmed regression; existing `Pick`-style property projection behavior remains unchanged
  while the unsafe index path is narrowed.
- **Ignore explicit mapped `readonly` or direct `keyof` index sources:** rejected by fixed-Go
  controls, which both require TS2542.

## Verification and bindings

- Offline single-node build:
  `dotnet build tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false`
  succeeded with 0 warnings and 0 errors.
- Permanent regression class: **4/4** passed; targeted mapped subset
  (`FullyQualifiedName~Mapped` plus `OptionalPropertyReadAndPresenceRegressionTests`):
  **185/185** passed, 0 skipped.
- TRX and console captures are in `artifacts/jan/h1222/evidence-final/trx/`:
  `regression-class.trx` (SHA-256 `1231a15082e00d828828b488046dff4081f7a910e8f501de0172fec4bb4846ab`)
  and `mapped-subset.trx` (SHA-256 `f14e1583ac748a9febbf77dacb4201e2fb913ce0fb6e8421d065792f54bf6890`).
- Final five-probe comparison in `artifacts/jan/h1222/evidence-final/comparison.json` shows
  oracle equals final candidate for all five cases; raw stdouts are alongside under
  `evidence-final/<probe>/<target>/`.
- Target frozen Hono check: exit 2, diagnostics **31 -> 30**, exactly one removed diagnostic
  (`secure-headers.ts(95,7) TS2740`), zero added; raw stdout/stderr and summary are in
  `artifacts/jan/h1222/evidence-final/hono-check/`.
- Binding manifest `artifacts/jan/h1222/evidence-final/binding-hashes.json` records
  SHA-256 for fixed Go `28ff1fef62635e80a4f9fbddffdbe90904f703db3447215f137bcdd9710936e5`,
  frozen 0.6.0 AOT `fe7002d0753e420c0352d0e35fdbf5352fbe8266670b66062d3d74fb0431dc02`,
  final candidate CLI DLL `405c9c45384bab71bc6f80ab68964fab50ef3dced0432b70e790a5f96ed29bee`,
  Core DLL `66f535c54b487bb32f1b38fdce2c7514e1ac7762ce2ff9e9ea6d1b190384422e`,
  Tests DLL `be1324b9cfe9ac5c3c20550ef30c72d868a5403cc9000c9d13c5797c5ac6b94f`,
  all five modified source/test files, all probe inputs, and every final raw output/TRX file.

## Retained limitations

- Only targeted xUnit and targeted built-CLI checks were run. No full suite, full gate, AOT,
  or performance claim was made; the worktree remains uncommitted.
- Hono retains 30 other frozen diagnostics, and the pre-existing generic-alias boundary recorded
  in 0272 remains unchanged.
