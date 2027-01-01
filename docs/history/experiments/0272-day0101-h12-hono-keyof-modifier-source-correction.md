# Experiment 0272: day0101 h12 Hono keyof modifier-source correction

> Integration provenance (2027-01-01): migrated from the `j03-hono` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0272. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 元旦冲刺 / `j03-hono` h12.
- Status: **Accepted uncommitted correction to Experiment 0271** on base `8500b3e`.
  It removes the concrete-alias modifier regression introduced by 0271, completes direct
  `keyof Box<string>` modifier inheritance and direct `keyof` readonly index-signature copying,
  and retains the original direct `keyof Source` Hono benefit. No commit, push, tag, release,
  version/configuration change, AOT build, full xUnit run, full gate, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence is isolated under `artifacts/jan/h12/`: `probes/` holds inputs, `evidence/` holds
  the pre-fix oracle/frozen-baseline/h1-candidate runs, `evidence-postfix/` holds the post-fix
  runs, and `evidence/hono-check/` holds the targeted Hono comparison.

## Confirmed three-way reproduction of the review findings

Using fixed Go, frozen 0.6.0 AOT baseline, and the pre-fix source-built h1 candidate:

- `keyof-alias`: fixed Go and frozen baseline both exit 2 with only `input.ts(8,7) TS2741`
  (`Property 'maybe' is missing ... required in type 'M'`). The h1 candidate instead reports
  `input.ts(6,3) TS2540` on `m.maybe = 1` and misses the required-property diagnostic.
  This confirms a new regression from 0271's resolved-`KeyOfType` fallback.
- `keyof-generic-instantiation`: fixed Go exits 2 with only `input.ts(7,3) TS2540` and accepts
  the empty object (optional preserved). Frozen baseline and h1 candidate both miss TS2540 and
  falsely report `input.ts(9,7) TS2741` because readonly/optional modifiers were not inherited.
  This confirms a direct-target gap that 0271 did not reach because `keyof Box<string>` folds
  to a key union.
- `keyof-readonly-index`: fixed Go exits 2 with `input.ts(4,1) TS2542` for `MappedString` and
  `input.ts(9,1) TS2542` for `MappedNumber`. Frozen baseline and h1 candidate both exit 0.
  This confirms missing readonly copying for direct `keyof` string/number index signatures.

Pre-fix full stdout captures and summary are in `artifacts/jan/h12/evidence/`.

## Accepted correction

- `MappedType` now carries a dedicated `ModifierSource` field, separate from `IsHomomorphic`,
  propagated through `Substitute`, `BindHomomorphicSource`, and alias cloning.
- `TypeResolver.ResolveMappedType` follows pinned `getModifiersTypeFromMappedType`:
  a syntactically direct `keyof T` constraint resolves and retains operand `T` before key
  folding; non-direct constraints only retain a still-generic type-parameter Index target.
  Concrete `type Keys = keyof Source` therefore supplies no modifier source.
- `GetKeyOfModifierSource` consumes the retained `ModifierSource` rather than a resolved
  `KeyOfType`. Direct `keyof Source` still inherits optional/readonly modifiers even when the
  value template is not `Source[K]`, preserving Hono's original TS2740 removal.
- `AddMappedIndexSignature` now copies source applicable-index readonly state through the
  existing `Checker.GetIndexSignaturesForReadonlyCheck` helper (visibility widened from
  private to internal) and `TypeRelations.FindApplicableIndexSignature`. Explicit `readonly`,
  `-readonly`, and mapped index keys continue to follow the existing modifier rules.
- Provenance comments cite pinned `getModifiersTypeFromMappedType` and
  `resolveMappedTypeMembers / getApplicableIndexInfo`.
- Existing 0271 permanent Fact is retained unchanged. A second Fact in
  `tests/TypeScriptCS.Tests/MappedTypeConcreteKeyOfModifierRegressionTests.cs` asserts the four
  oracle diagnostics for alias rejection, direct generic-instantiation readonly inheritance,
  and readonly string/number index-signature writes.

## Rejected and retained boundaries

- **Resolved `KeyOfType` fallback (0271):** rejected and replaced; it caused the concrete-alias
  TS2540 false positive and optional-property miss.
- **Generic alias `KeysG<T> = keyof T` with concrete `Source`:** extra boundary probe shows
  fixed Go preserves readonly/optional (`input.ts(6,3) TS2540` and empty object accepted), while
  frozen baseline and this candidate both retain the pre-existing miss (`input.ts(7,7) TS2741`).
  This is an old baseline boundary outside the confirmed review findings, so no speculative fix
  was added.
- **Concrete type-parameter constraint `K extends keyof Source`:** fixed Go and candidate both
  leave the mapped property required and non-readonly (`input.ts(13,7) TS2741`); no over-copying.
- **Direct operand alias and intersection `keyof SourceAlias` / `keyof (A & B)`:** fixed Go,
  frozen baseline, and candidate were measured; the direct-syntax capture naturally aligns the
  candidate with Go's TS2540 diagnostics and optional-key acceptance without special cases.

## Verification

- Offline single-node test-project build:
  `dotnet build tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false`
  succeeded with 0 warnings and 0 errors.
- New regression class: **2/2** passed.
- Targeted mapped subset (`FullyQualifiedName~Mapped` plus
  `OptionalPropertyReadAndPresenceRegressionTests`): **183/183** passed, 0 skipped.
- Post-fix three-way probes: oracle and candidate normalized diagnostic sets match for
  `keyof-alias` (1/1), `keyof-generic-instantiation` (1/1), and `keyof-readonly-index` (2/2).
  Summary is in `artifacts/jan/h12/evidence-postfix/comparison.json`.
- Target Hono built-CLI check: exit 2, diagnostics **31 -> 30**, exactly one removed diagnostic
  (`secure-headers.ts(95,7) TS2740`), zero added or changed diagnostics. Summary is in
  `artifacts/jan/h12/evidence/hono-check/summary.json`.

## Retained limitations

- Only targeted xUnit and targeted built-CLI checks were run. No full suite, full gate, AOT,
  or performance claim was made; this remains an uncommitted candidate rather than a new anchor.
- Hono retains 30 other frozen diagnostics, and the pre-existing generic-alias boundary above
  remains unchanged.
