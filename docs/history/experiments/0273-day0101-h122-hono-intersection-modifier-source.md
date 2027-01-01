# Experiment 0273: day0101 h122 Hono intersection modifier-source correction

> Integration provenance (2027-01-01): migrated from the `j03-hono` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0273. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 元旦冲刺 / `j03-hono` h122.
- Status: **Accepted uncommitted follow-up correction to Experiments 0271 and 0272**
  on base `8500b3e`. It fixes the newly confirmed h12 regression on modifier conflicts in
  intersection constituents and preserves all prior direct-`keyof`, generic-instantiation,
  readonly-index and Hono gains. No commit, push, tag, release, version/configuration change,
  AOT build, full xUnit run, full gate, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- New evidence is isolated under `artifacts/jan/h122/`: `probes/` contains all inputs,
  `evidence/` contains pre-fix three-way runs, `evidence-postfix/` contains post-fix runs,
  and `evidence/hono-check/` contains the targeted Hono comparison.

## Confirmed three-way reproduction

- **Review counterexample — only one intersection member readonly:** fixed Go and frozen
  0.6.0 baseline both exit 0 for
  `type A = { readonly x: string }; type B = { x: string }; type M = { [K in keyof (A & B)]: number }; m.x = 1`.
  The h12 candidate exits 2 with `input.ts(6,3) TS2540` because it copied the first
  constituent's readonly flag. This confirms a new false positive.
- **All intersection members readonly:** fixed Go exits 2 with `input.ts(6,3) TS2540` while
  frozen baseline exits 0; the h12 candidate also reports TS2540. This positive boundary must
  remain rejected after the fix.
- **Optional/required conflict:** for `A = { x?: string }; B = { x: string }`, fixed Go and
  frozen baseline both exit 2 with `input.ts(7,7) TS2741` on `const required: M = {}`; the
  h12 candidate exits 0 because it copied optionality from the first member. This confirms
  that the same first-member shortcut also breaks requiredness of the synthetic intersection
  property, even though `m.x = 1` itself is legal.

Exact pre-fix stdout and oracle/baseline/candidate comparison data are under
`artifacts/jan/h122/evidence/`.

## Accepted implementation

- `TypeOperations.FindProjectedProperty` now receives the owning `MappedType` and, for an
  `IntersectionType` modifier source, resolves the synthetic property through the existing
  `UnionOrIntersectionPropertyResolver.GetPropertyOfUnionOrIntersectionType(intersection, key, displayName)`
  instead of returning the first constituent's property. It prefers the checker's configured
  resolver from `MappedType.DiagnosticResolver` and falls back to a default resolver.
- `FindProjectedPropertyName` only supplies the display name for keyed/symbol lookup; property
  identity remains `TsPropertyKey`-based.
- The reused resolver already implements pinned Go's `createUnionOrIntersectionProperty`:
  intersection optionality and readonlyness start true and clear when any constituent
  property disagrees, so readonly is retained only when all constituents are readonly and
  optional is retained only when all are optional. It also combines constituent property types
  for `T[K]` projection rather than returning one member's type.
- `ModifierSource` capture and propagation from 0272 are unchanged, so concrete `keyof`
  aliases still do not inherit modifiers, direct `keyof Box<string>` still inherits them, and
  direct readonly string/number index signatures remain handled by the existing index-info path.
- One permanent Fact was added to
  `tests/TypeScriptCS.Tests/MappedTypeConcreteKeyOfModifierRegressionTests.cs`. It asserts the
  two oracle diagnostics (all-readonly TS2540 and optional/required conflict TS2741) while
  keeping the conflicting-readonly case and both-optional case diagnostic-free.

## Rejected variants

- **Keep first-member lookup and patch only `IsReadonly`/`IsOptional`:** rejected because the
  same lookup supplies `sourcePropertyType` for mapped `T[K]` projections; relying on the
  existing synthetic intersection resolver keeps property type and flags consistent with Go.
- **Always clear readonly on intersection modifier sources:** rejected because the all-readonly
  positive boundary still must report TS2540 in fixed Go.
- **Revert 0272's modifier-source inheritance:** rejected because the frozen baseline still
  misses direct generic-instantiation modifiers and readonly index TS2542 diagnostics, and
  reverting would restore the concrete-`keyof` alias regression from 0271.

## Verification

- Offline single-node build:
  `dotnet build tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false`
  succeeded with 0 warnings and 0 errors.
- Permanent regression class: **3/3** passed.
- Targeted mapped subset (`FullyQualifiedName~Mapped` plus
  `OptionalPropertyReadAndPresenceRegressionTests`): **184/184** passed, 0 skipped.
- Post-fix intersection probes: oracle and candidate normalized diagnostics match for all
  three cases (0/0, 1/1, 1/1); see `artifacts/jan/h122/evidence-postfix/comparison.json`.
  The combined fixed-Go capture is in
  `artifacts/jan/h122/evidence/intersection-combined-oracle.stdout.txt` and matches the new Fact.
- Target frozen Hono check: exit 2, diagnostics **31 -> 30**, exactly one removed diagnostic
  (`secure-headers.ts(95,7) TS2740`), zero added or changed; see
  `artifacts/jan/h122/evidence/hono-check/summary.json`.

## Retained limitations

- Only targeted xUnit and targeted built-CLI checks were run. No full suite, full project gate,
  AOT, or performance claim was made; the changes remain uncommitted.
- Hono retains 30 other frozen diagnostics; the pre-existing generic-alias boundary recorded
  in 0272 remains outside this correction.
