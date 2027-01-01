# Experiment 0281: LSP-REF qualified namespace type matrix

> Integration provenance (2027-01-01): migrated from the `j03-ref` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0281. Combined integration is Experiment 0282.

- Date: 2027-01-01
- Branch/base: `holiday/j03-ref` at `8500b3e`, continuing Experiments 0278-0280
- Trigger: independent review HOLD for `import * as ns` + `let value: ns.Thing`
- Scope: qualified module-namespace type names, declaration order, named aliases, type-only namespace imports and class/enum alias boundaries

## Actual reproduction and variant matrix

Isolated fixtures and raw JSON-RPC transcripts are under `artifacts/jan/refFinal/`:

- `namespace-core` covers `ns.Thing`, `typeNs.Thing`, `ns` root, `ns.Other`, a reordered
  `First` declared after `Second`, an unrelated direct `Direct` positive path, public class/enum
  declarations and local `Widget as LocalWidget` / `Color as LocalColor` aliases.
- `namespace-alias` covers `aliasNs.PublicThing` through `export { InternalThing as PublicThing }`.
- `alias-only` isolates class/enum local aliases without namespace syntax so the 0.6.0 baseline
  is not globally gated.

All three fixtures compile exit 0 under pinned Go (`28FF1FEF…36E5`, `89d5d5b28`) and frozen
0.6.0 CLI (`FE7002D0…DC02`, Version 0.6.0).

Observed behavior:

- **Pinned Go**: qualified type references are fully indexed: `Thing` declaration has 3
  references/3 edits (declaration plus `ns.Thing` and `typeNs.Thing`), `ns` root has 3/3,
  `Other` and reordered `First` have 2/2, qualified `PublicThing` has 2/2, and direct class/enum
  local aliases return 3/3. Unrelated `Direct` has 3 references/3 edits.
- **Frozen 0.6.0 baseline**: 0.6.0 LSP (`62E9A162…A9C9`) returns empty/null for the namespace
  fixtures because the old global alias syntax gate treats namespace imports as unsupported.
  In `alias-only` the baseline is old-partial rather than precise: local class/enum type queries
  return only 1 reference and rename null, while local `new`/value queries return 2 references/
  2 edits that omit the type annotation. Public class/enum declaration rename is 2/2.
- **Pre-fix candidate (`D581D3ED…BB961`)**: on the initial `namespace-core` matrix (before the
  unrelated `Direct` positive case was added) `Thing` rename emitted only declaration/direct
  occurrences while `ns.Thing` and `typeNs.Thing` were missing; queries at `ns.Thing` and
  `typeNs.Thing` returned successful empty `[]` / `null`. In `namespace-alias`, public alias
  declaration returned only 1 edit and omitted `aliasNs.PublicThing`; internal declaration
  emitted 2 edits.
- **Final candidate (`5957C62C…B3CD`)**: all qualified type/member queries across
  `namespace-core`, `namespace-alias` and reordered declarations return `-32803` with no result;
  unrelated direct `Direct` remains 3/3; public `PublicThing` fails closed while underlying
  `InternalThing` rename stays exact at 2 edits. Class/enum local aliases remain conservatively
  fail-closed (`-32803`) because the baseline evidence shows their old result was already
  incomplete, not an exact capability removed by this work.

This confirms a new fail-open regression introduced when the global alias gate was removed:
the pre-fix candidate could return partial successful edits that leave `ns.Thing` and
`typeNs.Thing` stale. The final candidate restores safety via explicit `UnsupportedConstruct`.

## Accepted fix and rejected expansion

- Accepted: in `TypeResolver.ResolveQualifiedTypeReference`, module-namespace qualified type
  references record all qualified segments as unsupported member spans and mark the relevant
  exported type query identity unsupported (with canonical binding fallback only for unindexed
  star resolution). This covers direct namespace imports, type-only namespace imports, named
  public aliases, nested qualified segments and any declaration order without adding a new
  qualified-name occurrence graph.
- Accepted: explicit named public aliases keep their own identity. `aliasNs.PublicThing` fails
  closed, while renaming underlying `InternalThing` still updates only the declaration and
  barrel's left-hand imported spelling, preserving the public alias spelling.
- Rejected: implementing full Go-style qualified namespace type indexing/rename synthesis in this
  focused patch. The minimal index fails closed instead of leaking partial edits.
- Rejected: reverting Experiment 0279's local class/enum alias fail-closed rule based on the
  review's hypothesis that it disabled precise baseline behavior. The independent `alias-only`
  run shows baseline type rename was already null/incomplete and baseline value/new rename
  already omitted the type annotation. Restoring that behavior would reintroduce partial edits;
  it is recorded as an old baseline boundary rather than changed.

## Verification and evidence

- New core test `QualifiedNamespaceTypeReferencesFailClosedAndDirectSymbolsStayExact` checks
  model declarations, `ns.Thing`, `ns` root, `typeNs.Thing`, reordered `First`, `aliasNs.Public`,
  barrel public declaration, internal `Internal` safe rename and unrelated direct `Direct`.
- New real-stdio test `RealStdioProtocol_QualifiedNamespaceTypeQueriesFailClosed` checks
  `-32803` without result for model/ns-qualified/root/alias queries and 3/3 positive Direct.
- Targeted serial xUnit: **64/64 passed**, 0 failed, 0 skipped. TRX:
  `artifacts/jan/refFinal/candidate/tests/refFinal-targeted.trx`
  (SHA-256 `B149A611…D0B6E`).
- Final raw summaries/transcripts include: `go/namespace-core-matrix/run-zev78rky`,
  `go/namespace-alias-matrix/run-ruqu1fb5`, `go/alias-only-matrix/run-agicikt_`,
  `baseline/namespace-core-matrix/run-cjd0xgqa`,
  `baseline/namespace-alias-matrix/run-6or2x37h`,
  `baseline/alias-only-matrix/run-zcqwfe2m`,
  `candidate/namespace-core-matrix/run-gk3e7cnq`,
  `candidate/namespace-alias-matrix/run-q1tnkf52`,
  `candidate/alias-only-matrix/run-89r_luky`.
- `artifacts/jan/refFinal/bindings.json` binds the final candidate binary, Go/frozen binaries,
  all fixture files, raw transcripts/summaries, Go/frozen compile outputs, TRX and product/test
  source hashes. Earlier ref/ref2/ref22 evidence was preserved untouched.

## Limits

No full correctness gate, blind105, official949, TypeNeg, Vue/Hono, 1104-artifact comparison,
AOT publish, performance sample, version change, baseline edit, sibling-tree edit, commit, push
or tag was performed. Namespace member and qualified-type graphs remain fail-closed rather than
fully indexed.
