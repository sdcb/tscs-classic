# Experiment 0280: LSP-REF local same-name export and NoSymbol response honesty

> Integration provenance (2027-01-01): migrated from the `j03-ref` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0280. Combined integration is Experiment 0282.

- Date: 2027-01-01
- Branch/base: `holiday/j03-ref` at `8500b3e`, continuing Experiments 0278/0279
- Trigger: independent read-only review HOLD for local same-name export and LSP `NoSymbol` mapping
- Scope: local `export { Foo }` shared token and references/rename gaps for empty positions

## Actual reproduction

Two isolated fixtures were probed with pinned Go, the frozen 0.6.0 baseline and the pre-fix candidate; raw JSON-RPC transcripts and summaries are under `artifacts/jan/ref22/`.

### Finding 1: local same-name value/type export

Fixture `artifacts/jan/ref22/inputs/local-same-name-export/`:

- `model.ts`: `const Foo = 1; type Foo = string; export { Foo };`
- `consumer.ts`: `import type { Foo } from "./model"; let item: Foo;`

Observed:

- Pinned Go `tsgo.exe` (`28FF1FEF…36E5`, `89d5d5b28`) compiles exit 0; type-declaration
  references are 4 and rename emits 3 alias-preserving edits: both model declarations plus
  `NewFoo as Foo` at the local export token.
- Frozen 0.6.0 CLI (`FE7002D0…DC02`, Version 0.6.0) compiles exit 0. The 0.6.0 LSP
  (`62E9A162…A9C9`) returns 3 partial rename edits (model type declaration plus consumer type
  import/use), omitting the shared local export token; this is an old direct defect rather than
  a 0278-introduced global-gate case.
- Pre-fix candidate (`6C25C5A3…01AD`) returns the same 3 partial edits. Applying the rename
  leaves `export { Foo }` while the local type becomes `NewFoo`, so the local export and type
  consumer diverge.

### Finding 2: empty-position `NoSymbol` mapping

Fixture `artifacts/jan/ref22/inputs/empty-position/` has `main.ts` with a valid value, a blank
line, `// comment`, and a later value use; `outside.ts` is excluded by `files`.

- Pinned Go returns `[]` for references and `null` for rename on both blank-line and comment
  positions; the valid value returns 2 references and 2 rename edits.
- Frozen 0.6.0 LSP returns the same successful empty results (`[]` / `null`) and valid 2/2.
- Pre-fix candidate returns JSON-RPC `-32803` for both references and rename at both empty
  positions (the unlisted-file case already returned successful `null`).

## Accepted fixes and rejected expansion

- Accepted local-export fix: `RecordImportExportOccurrences` now inspects non-type-only local
  export clauses before calling `RecordQueryOccurrence`. When the local value and type symbols
  exist with distinct query identities, both symbols are marked unsupported and the shared
  export token records an explicit unsupported occurrence. References/rename return
  `UnsupportedConstruct` with zero edits. `export type { Foo }` and linked class/enum
  declarations keep their existing supported behavior because their effective identities are
  type-only or query-equivalent.
- Accepted protocol fix: `LspServer.ThrowIfQueryGaps` ignores `NoSymbol` gaps, so blank lines,
  comments and other legal positions keep the pre-0278 successful empty `[]` / `null` result.
  `UnsupportedConstruct` remains `-32803`, invalid new name/position remains `-32602`, and all
  other gap handling is unchanged.
- Rejected broadening the fix to synthesize Go's alias-preserving rename
  (`NewFoo as Foo` / `Foo as NewFoo`); that belongs to a larger rename-edit synthesis path.
- Rejected treating every gap as a successful empty result or mapping `NoSymbol` to `-32602`;
  the targeted exception is only the legitimate `NoSymbol` empty-position case.
- Rejected marking only the type side of the local export conflict: the shared token couples
  both spaces, so renaming either value or type must fail closed unless the export spelling is
  preserved by a broader implementation.

## Verification

- New core tests: `LocalSameNameValueAndTypeExportFailsClosedWithoutPartialEdits` checks value
  declaration, type declaration, local export token, consumer type import and consumer type use;
  `LocalTypeOnlyAndLinkedClassExportsRemainSupported` preserves type-only and class export
  references/rename.
- New real-stdio test `RealStdioProtocol_LocalSameNameExportAndEmptyPositionsAreHonest` checks
  blank/comment references (`result: []`) and rename (`result: null`), valid value 2/2, and
  local same-name export `-32803` without result.
- Targeted serial xUnit: **62/62 passed**, 0 failed, 0 skipped. TRX:
  `artifacts/jan/ref22/candidate/tests/ref22-targeted.trx`
  (SHA-256 `41DA8934…53ECC`).
- Final candidate LSP SHA-256 `D581D3ED…BB961`: local same-name probes return `-32803` and no
  result for type declaration, type use and export-token references/rename; empty-position
  probes return successful `[]` / `null`; valid value remains 2/2.
- Pinned Go and frozen 0.6.0 CLI both compile both fixtures exit 0; their raw compile outputs
  are under `go/compile/` and `frozen-rc6/compile/`.
- Raw transcripts and summaries are retained per arm/fixture, including pre-fix and final
  candidate runs. `artifacts/jan/ref22/bindings.json` binds binary, fixture, transcript,
  summary, compile-output, TRX and product-source SHA-256 values.

## Limits

No full correctness gate, blind105, official949, TypeNeg, Vue/Hono, 1104-artifact comparison,
AOT publish, performance sample, version change, baseline edit, sibling-tree edit, commit, push
or tag was performed. Existing evidence under `artifacts/jan/ref/` and `artifacts/jan/ref2/` was
not overwritten.
