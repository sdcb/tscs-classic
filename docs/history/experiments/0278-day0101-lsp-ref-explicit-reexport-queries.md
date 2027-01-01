# Experiment 0278: LSP-REF explicit named re-export query graph

> Integration provenance (2027-01-01): migrated from the `j03-ref` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0278. Combined integration is Experiment 0282.

- Date: 2027-01-01
- Branch/base: `holiday/j03-ref` at `8500b3e` (no commit, push, tag, version change, or baseline edit)
- Scope: LSP-REF references/rename correctness for projects containing explicit named re-exports
- Product change: `SemanticQueryRecorder`, `ModuleBinder`, `Checker`, `TypeResolver`, `tools/Lsp/LspServer.cs`, plus permanent core/stdin tests

## Accepted result

The project-wide `_hasUnsupportedAliasSyntax` gate is removed. Query completeness is now tracked
per symbol/alias edge, so an unrelated explicit named re-export no longer disables direct symbols.
Explicit named re-export chains (`export { local as public } from "./mod"`) resolve acyclically
through the module graph with one identity per public alias name; identity-name re-exports keep the
upstream identity. Direct imports, imported-side tokens of aliased imports, local alias tokens and
local uses receive the expected separate identities. Underlying local rename updates the left
imported spelling in an `as` re-export while preserving the public alias and downstream consumers.

LSP references/rename responses now inspect `Gaps`: unsupported constructs return JSON-RPC
RequestFailed `-32803`, invalid new names/positions return InvalidParams `-32602`, and no partial
`WorkspaceEdit` or misleading empty success is emitted. Legitimate empty results remain unchanged.

## Rejected or retained conservative boundaries

- Rejected keeping the global alias-syntax boolean or returning `[]`/`null` for unsupported gaps.
- Rejected expanding `export *`, namespace-member graphs, complex import-equals, or local public
  export aliases in this patch. Reached symbols return `UnsupportedConstruct`; unrelated symbols
  remain queryable. Overridden inherited member fail-closed behavior is retained unchanged.
- Rejected poisoning the canonical underlying target merely because a local non-identity export
  alias is unsupported. That first attempt broke local rename of `original` in the existing public
  alias fixture. `MarkCanonicalTargetUnsupported` now distinguishes alias-only failures from
  identity/star paths that can invalidate the underlying canonical rename.
- Existing namespace test located `ns` with a substring occurrence that selected `ns` inside the
  keyword `const`; the test now targets the actual `ns.shared` token and additionally proves an
  unrelated named import still references/renames correctly.

## Verification evidence

- Offline local-source Release build of `TypeScriptCS.Core` completed with 0 warnings/errors; the
  targeted test build also rebuilt Core, LSP, CLI, Watch, Harness and tests.
- Targeted serial xUnit: **55/55 passed**, 0 failed, 0 skipped. Filter covered whole
  `ProjectAnalysisCoreQueryTests`, `ProjectAnalysisQueryTests`,
  `LspIncrementalDiagnosticsTests`, `LspProtocolRegressionTests`, and the in-flight rename case in
  `LspSnapshotConsistencyRegressionTests`.
- New/permanent coverage includes exact direct references and whole-edit rename with applied
  recompilation, public alias declaration/import-side/use graph, multi-hop alias boundaries,
  type/class aliases, same alias spelling in distinct modules, duplicate-export conflict,
  star/cycle fail-closed with unrelated direct symbol recovery, namespace coexistence, and real
  stdio success/error protocol responses.
- Isolated real-stdio probe: `artifacts/jan/ref/scripts/probe_reexport.py` against candidate
  `tools/Lsp/bin/Release/net11.0/tscs-lsp.dll` (SHA-256 `C0A58C25…18BF5E`). Summary is
  `artifacts/jan/ref/candidate/summary.json` (`passed=true`): direct references 4, direct rename
  4, public-alias references 4, public-alias rename 4, local alias preserved, star references
  `-32803` without result, invalid new name `-32602`.
- Isolated fixture inputs are under `artifacts/jan/ref/inputs/lsp-ref/`; the read-only baseline
  record is `artifacts/jan/ref/baseline/baseline.json`, derived from the sibling host report and
  not rerun or overwritten.

## Limits

No full correctness gate, blind105, official949, TypeNeg, Vue/Hono, 1104-artifact comparison,
AOT publish, performance sample, or performance claim was run. No frozen baseline, version,
gate threshold, or sibling tree was modified.
