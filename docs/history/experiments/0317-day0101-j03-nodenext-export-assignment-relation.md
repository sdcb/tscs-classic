# Experiment 0317: day0101 j03-nodenext export assignment namespace relation
> Integration provenance (2027-01-01): migrated from `j03-nodenext` uncommitted final change; originally Experiment 0263 on that branch, renumbered to 0317. Combined integration is Experiment 0329.


Date: 2027-01-01 (Asia/Shanghai)

## Scope

Accepted a minimal NodeNext checker fix for the frozen blind105 case
`exportAssignmentExpressionIsExpressionNode`, using fixed Go 89d5d5b as the diagnostic
oracle. The investigation inputs and baseline matrix came from `artifacts/jan/nx0/`; new
build results, bounded CLI logs, and summaries are isolated under `artifacts/jan/nx/`.

No AOT publish, full xUnit run, full conformance rerun, commit, push, release, version change,
or performance claim was made. Builds and tests used the repository-local offline single-node
MSBuild settings and the two cross-process Jan build slots.

## Accepted change

1. `ModuleNamespaceType` now exposes a cached structural `ObjectType` relation view built by
   the owning checker from module namespace members. `TypeRelations` normalizes module
   namespace operands before structural comparison while preserving the existing module
   identity and property-access paths.
2. `ModuleBinder` records the direct identifier target of `export =`. Namespace imports and
   `import = require` are left unresolved only when the target syntax contains `export =`;
   the checker follows the right-hand-side value type and applies the Go
   `resolveExternalModuleSymbol` / `resolveESModuleSymbol` synthetic-default wrapper rules.
   Ordinary ESM, JSON, and non-`export =` namespace imports retain the previous early-bound
   path.
3. `TypeResolver.ResolveImportType` resolves the `export =` value before evaluating
   qualifier-free `typeof import(...)` and qualifier property lookup. Plain-module qualifier
   behavior remains on the existing path.

The original blind105 materialization now emits the fixed-Go eight-line property chain, and
the clean comparable CLI matrix is **15/15 stdout+stderr exact** (including the original case,
regular ESM controls, direct `export =`, `typeof import`, `import = require`, qualifier, and
member-access cases).

## Rejected experiments and confounds

1. **Unconditionally clearing `IsTypeResolved` for every namespace import and
   `import = require`** was rejected. It discarded the JSON-specific
   `CreateNamespaceImportType` result and caused four
   `NodeNextJsonModuleRegressionTests.NodeModulesJsonDiagnosticsMatchOracle` failures by
   changing diagnostic file order. The accepted change gates deferred checking on
   `HasExportEqualsAssignment(target.Syntax)`, after which the new plus JSON regression set
   passed **25/25**.
2. **Replacing all `ModuleNamespaceType` instances with plain `ObjectType` values** was
   rejected because it would bypass the existing CommonJS/ESM namespace property-access and
   module-identity semantics. The cached relation-only projection limits the change to type
   relations and leaves ordinary ESM behavior on its existing path.
3. Three legacy `nx0` matrix inputs named their local interface `Plugin` while using
   `typeof import(...)`; both the baseline candidate and the fix hit the pre-existing DOM
   global `Plugin` shadow in those inputs. That unrelated name-resolution issue was not
   folded into this fix. Clean `LocalPlugin` twins were added under
   `artifacts/jan/nx/inputs/matrix-local/`; comparable results are **15/15 exact**, while raw
   logs transparently retain **15/18 exact** with the three confounded inputs marked.

## Verification

- Baseline red test: new permanent regression class **8 failed / 1 passed** before product
  changes; the passing control was plain-ESM `typeof import(...).default`.
- Permanent regression class `NodeNextExportAssignmentRelationRegressionTests`:
  **9/9 passed**, covering the original blind105 input, exact-shape structural assignment,
  direct `export =`, `typeof import`, `import = require`, qualifier lookup, member access,
  plain ESM identity/property diagnostics, and plain ESM qualifier preservation.
- New test class plus `NodeNextJsonModuleRegressionTests`: **25/25 passed**.
- Targeted module/relation cohort (new class, Node export/default, export-equals namespace,
  module options, NodeNext resolution and JSON, ambient export-equals merge, module namespace
  implements, NodeNext rooted fixtures, alias cycles, audit-wave module checks):
  **190/190 passed**.
- Additional module/export/namespace cohort (verbatim import-equals, merged export
  consistency, augmentations, namespace flow and recovery, CommonJS enum exports, default
  type exports, module waves, module binder regression): **32/32 passed**.
- Built managed CLI compared against fixed Go in a Windows Job limited to 2 GiB with a 15 s
  per-process timeout and bounded 256 KiB output capture: comparable **15/15 exact**, raw
  **15/18 exact** with the three documented `Plugin`-shadow confounds.

New evidence:

- `artifacts/jan/nx/REPORT.md`
- `artifacts/jan/nx/evidence/matrix-results.json`
- `artifacts/jan/nx/scripts/run-matrix.ps1`

## Limits

Coverage is NodeNext no-emit checking for direct identifier `export =`, plain ESM namespace
types, and the listed regression cohorts. Property-access `export = NS.member`, ambient/UMD
or JavaScript `module.exports` producers, emit behavior, and full blind/official gates were
not rerun in this round. No performance conclusion is made.
