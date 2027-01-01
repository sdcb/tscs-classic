# Experiment 0279: LSP-REF same-name value/type re-export fail-closed

> Integration provenance (2027-01-01): migrated from the `j03-ref` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0279. Combined integration is Experiment 0282.

- Date: 2027-01-01
- Branch/base: `holiday/j03-ref` at `8500b3e`, continuing uncommitted Experiment 0278
- Trigger: independent read-only review HOLD for same-name value/type re-export partial rename
- Scope: same-name value/type export/import tokens in the explicit named re-export query graph

## Actual reproduction

Fixture under `artifacts/jan/ref2/inputs/same-name-export/`:

- `model.ts`: `export const Foo = 1; export type Foo = string;`
- `barrel.ts`: `export { Foo } from "./model";`
- `consumer.ts`: `import { Foo } from "./barrel"; let item: Foo;`

All three arms were run through isolated real-stdio probes (`artifacts/jan/ref2/scripts/probe_same_name.py`):

- **Pinned Go oracle** `tsgo.exe` SHA-256 `28FF1FEF…36E5`, checkout `89d5d5b28`: fixture compiles
  exit 0. Go LSP returns 4/5 references and performs alias-preserving renames: the type
  declaration rename emits `NewFoo as Foo` in the barrel and renames both model declarations;
  the type-use rename emits `Foo as NewFoo` in the consumer import. Applying Go's edits compiles
  exit 0.
- **Frozen 0.6.0 baseline** CLI SHA-256 `FE7002D0…DC02` reports `Version 0.6.0` and compiles the
  fixture exit 0. The existing 0.6.0 LSP baseline (SHA-256 `62E9A162…A9C9`) returns empty
  results/edits for type declaration, type use and value declaration queries; it leaks no partial
  edits, but masks failures as success.
- **Pre-fix candidate** SHA-256 `C0A58C25…18BF5E`: type queries return 2 locations and rename emits
  only `model.ts` type declaration plus `consumer.ts` type annotation, omitting the shared
  `barrel.ts` and consumer import tokens. Applying those edits with pinned Go fails compilation:
  exit 2, `src/consumer.ts(2,11): error TS2304: Cannot find name 'NewFoo'.` Value-declaration
  rename is also incomplete because it changes the shared import/re-export token without the
  independent type side.

This confirms the review's finding as a new unsafe regression from Experiment 0278, not merely a
static concern.

## Accepted fix and rejected expansion

- Accepted conservative contract: when a non-type-only export or import token carries both a
  value and a type target whose query identities are not equivalent, both identities and the
  local imported aliases are marked unsupported. References/rename then return
  `UnsupportedConstruct` (`-32803` over LSP) with no locations, edits or partial `WorkspaceEdit`.
- The same conservative rule covers an aliased local import of a dual-meaning public alias
  (`import { Bar as Local }`): the local value/type bindings share one import token and fail
  closed, while renaming public `Bar` itself still edits only the barrel declaration and the
  imported-side `Bar` token. This residual partial-edit case was found by the new core test
  before the local-alias check was added.
- `SemanticQueryRecorder.QueryIdentitiesAreEquivalent` checks the actual compile-scoped query
  identity, so linked class/enum value/type identities remain supported while independent
  `const`/`type` symbols fail closed. Detection is applied in `RecordQueryResolvedBinding`,
  `RecordQueryOccurrence`, `RecordQueryValue` and `TypeResolver`.
- Public alias re-export using a distinct exported spelling (`export { Foo as Bar }`) keeps one
  alias-node identity for both meanings, so `Bar` references/rename remain exact and complete;
  underlying `Foo` rename fails closed because its shared left-hand token cannot be safely
  rewritten without splitting or preserving the exported spelling.
- Rejected implementing Go's alias-splitting rename (`NewFoo as Foo` / `Foo as NewFoo`) in this
  minimal index. That needs a broader rename-edit synthesis path and is outside this focused
  regression fix. Rejected marking only the type side: value rename also changes the shared token
  and breaks the remaining type import.

## Verification

- New core test `SameNameValueAndTypeExplicitReExportFailsClosedWithoutPartialEdits` checks value
  declaration, type declaration, barrel token, consumer import token and consumer type use; all
  references and renames have empty results/edits and `UnsupportedConstruct` gaps.
- New core test `PublicAliasOfSameNamedValueAndTypeRemainsExactAndUnderlyingFailsClosed` checks the
  exact 4-location/4-edit `Bar` graph, applied recompilation with no error diagnostics, and
  fail-closed underlying `Foo` rename.
- New core test `AliasedLocalImportOfDualMeaningPublicAliasFailsClosedButPublicAliasStaysExact`
  checks that local `Local` import/value/type references and renames fail closed while public
  `Bar` rename remains exact at 2 edits.
- New real-stdio test `RealStdioProtocol_SameNameValueAndTypeReExportFailsClosedOrAliasesExactly`
  checks `-32803` without result for the same-name identity re-export and exact 5-edit positive
  alias rename (including the local-aliased consumer's imported-side token) without touching
  `model.ts`; it also checks `-32803` for the local aliased import.
- Targeted serial xUnit: **59/59 passed**, 0 failed, 0 skipped (same controlled filter as
  Experiment 0278 plus the new tests). Offline Release builds completed with 0 warnings/errors.
- Final candidate SHA-256 `6C25C5A3…01AD`: the same-name probe returns `-32803` and no result for
  type declaration, type use and value declaration references/rename. Original 0278 real-stdio
  positive/negative coverage still passes; no files under `artifacts/jan/ref/` were overwritten.
- Evidence is isolated under `artifacts/jan/ref2/`: Go summary `go/summary-run-zxvr853o.json`,
  Go applied compile `go/applied-compile.json` (exit 0), baseline summary
  `baseline/summary-run-ddp6mppp.json` and `baseline/frozen-rc6-cli.json`, pre-fix candidate
  summary `candidate/summary-run-her8iuwi.json` with `candidate/pre-fix-applied-compile.json`
  (exit 2 / TS2304), intermediate post-fix `candidate/summary-run-wln7fhfq.json` with
  `candidate/post-fix-applied-compile.json`, and final summary
  `candidate/summary-run-rsim4jo1.json` with `candidate/final-applied-compile.json` (exit 0,
  no edits).

## Limits

No full correctness gate, blind105, official949, TypeNeg, Vue/Hono, 1104-artifact comparison,
AOT publish, performance sample, version change, baseline edit, sibling-tree edit, commit, push
or tag was performed. Star/namespace/local public alias/default/cycle/conflict and overridden
member boundaries remain as recorded in Experiment 0278.
