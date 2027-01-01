# Experiment 0292: day0101 j03-lspdoc standard `textDocument/documentSymbol`

> Integration provenance (2027-01-01): migrated from the `j03-lspdoc` uncommitted final series; originally Experiment 0263 on that branch, renumbered to 0292. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-lspdoc` sprint.
- Status: **Accepted targeted LSP feature and verification slice.** Work stayed on
  `holiday/j03-lspdoc` at base HEAD `8063c537cab38528f1698d00873fd29648dcb7ce`.
  No commit, push, tag, release, version change, AOT, full-suite run, performance
  sampling, network access, GPU use, or configuration change was performed.
- Provenance: fixed Go checkout
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle executable SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen
  `rc6-g2` baseline was left read-only and unchanged. Candidate Release
  `tscs-lsp.dll` SHA-256: `CA4E273CC8E8A54E267E3DF45F3B141175899C575B62B99C019359C9BE6A0841`.

## Accepted implementation

- Added `documentSymbolProvider = true` and dispatch for
  `textDocument/documentSymbol`; the request accepts only `textDocument.uri` and rejects
  malformed params with `-32602`. No unrelated capability was added.
- Read `capabilities.textDocument.documentSymbol.hierarchicalDocumentSymbolSupport` during
  initialize. Supported clients receive hierarchical `DocumentSymbol[]` with `range`,
  `selectionRange`, and `children`; other clients receive flat `SymbolInformation[]` with
  `location` and hierarchical `containerName` values.
- Extracted compact immutable outlines from parsed snapshot source files while the
  query-enabled compilation is already running. `SemanticQueryIndex` retains the outlines;
  `ProjectAnalysis.DocumentSymbolsAsync` serves them through the existing lease, serialized
  query gate, snapshot frontier, overlay, and cancellation path.
- Traversal follows the pinned `internal/ls/symbols.go` document-symbol visitor: declarations
  are emitted in source order, initializer/body root nodes are excluded where upstream uses
  child traversal, assigned/exported/callback anonymous functions receive upstream labels,
  same-name namespaces merge deterministically, and ranges use UTF-16 line/character units.
- Incomplete syntax uses parser recovery and returns every declaration the recovered tree
  exposes without throwing. Repeated responses are byte-stable for the same snapshot.

## Accepted verification

- Offline restore from the local package cache and single-node build:
  `dotnet build tools/Lsp/TypeScriptCS.Lsp.csproj -c Release --no-restore -m:1 -nr:false`:
  **0 warnings, 0 errors**.
- Targeted serial xUnit on the final tree: **49/49 passed**, 0 failed, 0 skipped, covering
  `LspSnapshotConsistencyRegressionTests` (including two new document-symbol tests),
  `LspProtocolRegressionTests`, `LspIncrementalTextSyncTests`, and
  `LspIncrementalDiagnosticsTests`.
- Real JSON-RPC stdio regression `tools/Lsp/test-lsp-document-symbol.ps1`: **15/15 checks
  PASS**, covering hierarchy/flat capability split, UTF-16 ranges, overlay replacement,
  incomplete syntax, stable order, cancellation, invalid params, and clean shutdown/exit.
  Report: `artifacts/jan/docSym/stdio-report.json` SHA-256
  `2B0417218AA01D063DE9CE1BB73F2816F48CB15FA625DC22598FD2A871FC9A98`.
- Read-only oracle comparison against the fixed `tsgo.exe`:
  - main fixture: **29/29** symbols matched on name, kind, range, and selection range
    (`main-differences=0`); candidate outline
    `artifacts/jan/docSym/candidate-main.json` SHA-256
    `032F10474D6B7DE5584EA755AD066FF0856605B206E45C1BFC2556F8E300B279`;
  - edge fixture (imports/exports, declaration merging, destructuring, callbacks, object and
    class edge forms): **41/41** symbols matched; oracle and candidate response JSON were
    byte-identical, SHA-256
    `5B8CD95B7C5870C640E559B335A13203048EE9837316B5A2EB6C31692910BB56`
    (`artifacts/jan/docSym/oracle-edge.json` and `candidate-edge.json`).
- `git diff --check`: clean.

## Rejected alternatives and retained corrections

- Rejected re-parsing overlay text inside the LSP request layer. It would duplicate parsing,
  bypass the snapshot frontier/query gate, and risk stale overlay or cancellation state.
  Recording compact outlines during the existing snapshot compilation kept all of those
  invariants in one place.
- Rejected emitting only hierarchical symbols or only flat symbols. The response shape must
  follow the client's `hierarchicalDocumentSymbolSupport` capability.
- Rejected a naive recursive expression walker that emits the initializer's arrow/function/
  class root as an extra child. Oracle comparison showed upstream calls child traversal on
  initializers and function bodies; the extractor was corrected before final verification.
- Rejected narrowing namespace imports to the local identifier, stripping quotes from
  ambient module names, and dropping member delimiters from interface/class index signature
  ranges. Oracle counterexamples fixed the ranges/names: `* as ns` spans the full namespace
  import, `"ambient-mod"` keeps quotes, and type/class index member ranges include their
  terminator.
- Rejected comparing whole JSON-RPC envelopes in the in-memory test because request ids
  differ between repeated calls; the permanent test compares `result` payloads instead.

## Boundaries

Full xUnit, AOT, frozen blind105/official949/TypeNeg/Vue/Hono/1,104-artifact gates, and
performance sampling were not rerun under this task's limits. Existing frozen acceptance
numbers remain unchanged and no performance claim is made. New generated evidence stays
under ignored `artifacts/jan/docSym/`; oracle fixtures/baselines remain in separate files
from candidate output. Oracle parity was checked on the two hierarchical fixtures; JSDoc
type/callback tags, JS expando/CommonJS assignment merging, and supplemental projections
were not added in this slice.
