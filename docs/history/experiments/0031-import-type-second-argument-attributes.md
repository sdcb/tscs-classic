# Experiment 0031: Import-type second argument as `ImportAttributesSyntax`

Date: 2026-12-29 (Asia/Shanghai)

- Integration branch: `integration/plan-b-20261229` in
  `tscs-wt-plan-b-integration-20261229`; starting commit
  `0fb1fd47a5f6a3dc60997b9723986f4c9a8d9717`.
- Candidate: `fix/blind-import-type-second-arg-20261229` in
  `tscs-wt-blind-import-type-20261229` (uncommitted, unpushed). The integration
  imported exactly its 10 tracked modifications and one new test file; all 11
  SHA-256 values match the candidate, and candidate `artifacts/` were excluded.
- Numbering: **0029 and 0030 are reserved for D2**. This non-D2 integration uses
  Experiment **0031** and does not occupy those slots.
- Constraints preserved: no push, tag, release, remote execution, oracle update,
  baseline weakening, full serial xUnit run, or performance sampling.

## Problem and accepted representation

`ImportTypeSyntax.Attributes` previously used `TypeSyntax?` and parsed the second
argument with `ParseType`. Expression-valued import attributes were then bridged
through fabricated type nodes such as `ObjectTypeSyntax`,
`KeywordTypeSyntax(any)`, and synthetic type references. Besides losing the real
expression AST, that representation produced the wrong recovery for the held-out
`parseImportAttributesError.ts` shape: the pre-fix candidate emitted no
diagnostics where pinned `tsgo` emits 23.

The accepted change follows pinned `typescript-go`
`internal/parser/parser.go` (`parseImportType`, `parseImportAttributes`,
`parseImportAttribute`, and `parseDelimitedList(PCImportAttributes)`):

- `ImportTypeSyntax.Attributes` is now `ImportAttributesSyntax?`; each attribute
  is an `ImportAttributeSyntax` whose value remains the original
  `ExpressionSyntax` (identifier, call, object literal, arrow, literal, etc.).
- Parser recovery uses a dedicated `ParsingContext.ImportAttributes`, preserving
  the pinned `with`/`assert` behavior, TS2880, TS1478, and list delimiters. The
  former fabricated-type bridge was removed.
- Checker and module resolution follow pinned `checkImportType` and
  `getResolutionModeOverride`: attributes are not recursively checked or inferred
  as type syntax, `resolution-mode` selects ESM/CommonJS resolution, and invalid
  shapes report TS1464/TS1463/TS1453 at the pinned spans.
- Strict-mode binding walks attribute values as expressions. Type walkers,
  declaration visibility, type printing, and computed-name collection no longer
  treat attributes as type nodes. Declaration printing preserves the real
  attribute keyword, name, and expression value.

Independent functional review verdict: **PASS** for this bounded task, with no new
P0/P1 found. One known formatting boundary remains: arbitrary internal whitespace
and comments in expression values are preserved by source slicing, whereas pinned
`tsgo` may reformat them. Canonical declaration output is byte-identical and the
emitted declaration reparses cleanly. The pre-existing non-export NodeNext script
context difference (candidate TS1100 vs oracle TS1215 for `eval` in a top-level
attribute expression) is also unchanged and outside this patch.

## Public API break and migration

The source representation change is intentionally breaking on the public
`TypeScriptCS.Syntax` surface:

| Member | Before | After |
| --- | --- | --- |
| `ImportTypeSyntax` 4th constructor parameter `attributes` | `TypeSyntax?` | `ImportAttributesSyntax?` |
| `ImportTypeSyntax.Attributes` | `TypeSyntax?` | `ImportAttributesSyntax?` |

`README.md:133` states that the NuGet API surface is a preview and may change
between releases. Keeping the old declaration or adding an overload/casts would
force callers back onto a fabricated type model, so this integration adds no
compatibility overload, alias, or shell.

Migration for source consumers:

1. Replace any `new ImportTypeSyntax(..., attributes: ...)` argument of type
   `TypeSyntax?` with `ImportAttributesSyntax?` (or `null`).
2. Replace type-node traversal/casts on `ImportTypeSyntax.Attributes` with
   `ImportAttributesSyntax`: read `Keyword` and `Attributes`, then handle each
   `ImportAttributeSyntax.Name` and `ImportAttributeSyntax.Value` as a name and an
   expression.
3. Code that only null-checks `Attributes` needs no behavioral migration. Code
   inspecting `resolution-mode` should read the single string-literal attribute
   name/value from `Attributes.Attributes` instead of expecting an
   `ObjectTypeSyntax`.

Binary consumers must recompile against the new property/constructor signature.

## Target 23 diagnostics and legacy official baseline

The target is
`blind13x6/nodenext/parseimportattributeserror-0822cedd`
(`tests/cases/compiler/parseImportAttributesError.ts`):

- Pinned oracle: exit `2`, **23 diagnostics**, stdout SHA-256
  `A5C58363B60D0BEA7A015C4243225ECC593E5D0C4F5CF5912B07957DB3CCEC4B`.
- Integrated candidate: exit `2`, **23 diagnostics**, identical stdout hash.
- The unchanged official `parseImportAttributesError.errors.txt` baseline still
  expects **33 diagnostics**. The 10 retained oracle-vs-official differences are
  `TS1340 x3`, `TS2304 x3`, `TS2695 x3`, and `TS2339 x1`. They were not
  fabricated into the candidate or removed from the official baseline.

Candidate clean 13x6 evidence (not rerun during this integration) is **59 pass /
30 fail / 16 skip** across 105 configurations with zero access-denied processes:
0/105 case differences versus the prior candidate and 1/105 versus the pre-fix
baseline. The only change is this target: diagnostics `0 -> 23`, exit `0 -> 2`;
all other legacy differences remain.

## Integration verification

All integration evidence is under the ignored
`artifacts/plan-b/integrate1/` directory and is intentionally excluded from the
commit:

- Source hashes: `source-hashes.json` records all 11 candidate/integration
  SHA-256 matches (10 tracked modifications plus
  `ImportTypeSecondArgumentParserRegressionTests.cs`).
- Release build: one `dotnet build TypeScriptCS.slnx -c Release -m:1`, **0
  warnings / 0 errors**, 37.76 s (`build/release-build.log`, SHA-256
  `BB11E478B3CD37BFE55C812D6EC368618E841D2CE2E8AA41F68CFB862F4D4AF9`).
- Targeted tests (no full xUnit):
  `ImportTypeSecondArgumentParserRegressionTests` **30/30** passed and related
  `ParserAdvancedAndRecoveryTests` / `ParserDeclarationTests` /
  `ClassTypeGrammarResidualRegressionTests` **14/14** passed. Both TRX files,
  console logs, and hashes are in `test-results/` and
  `test-results-summary.json`.
- Real probes in `probes/` with oracle and candidate outputs in separate
  directories:
  - `declaration`: both exit `0`, no diagnostics, 419-byte `index.d.ts`
    byte-identical (SHA-256
    `352AA7E62A8447CA227C4F0D9E7AC808DB6CF057C5EB5FF273AA5E62918CF904`). The
    exact candidate declaration was copied to `probes/reparse/declaration/`;
    both pinned oracle and candidate reparsed it with exit `0` and empty output.
  - `semantics`: both exit `2` with 5 identical TS1464/TS1463/TS1453 diagnostics.
  - `resolution-mode`: both exit `0`; ESM and CommonJS conditional targets
    both resolved.
  - `target23`: both exit `2` with the 23 diagnostics above.
  `probe-comparison.json` records exits, normalized stdout/stderr equality and
  hashes, emitted-file hashes, reparse hashes, and the 33-vs-23 legacy baseline
  reconciliation.

## Retry history, limits, and deferred gates

Candidate development recorded host-sandbox `UnauthorizedAccessException: Access
to the path 'C:\Users\sdfly' is denied` in
`ProjectLoader.NormalizeExistingPathCasing`. The blocked runs were preserved:
related tests were 129/165 with 36 access-denied failures, and four direct C:
13x6 attempts lost 13/18/2/28 candidate processes. Retrying through a temporary
local Q: drive mapping plus isolated TEMP produced clean results (related
165/165; 13x6 59/30/16 with zero access-denied processes); the mapping was
removed afterward. The integration runs in this worktree succeeded directly and
needed no permission retry.

This integration deliberately did **not** run full serial xUnit, a fresh 13x6
run, conformance, or performance sampling: another worktree currently owns the
serial D2 gate, and the unified full gate will run after integration. No
performance or release-readiness claim is made here.

## Files

- `src/TypeScriptCS.Core/Syntax/SyntaxNodes.cs`
- `src/TypeScriptCS.Core/Syntax/Parser.cs`
- `src/TypeScriptCS.Core/Semantic/Checker.Classes.cs`
- `src/TypeScriptCS.Core/Semantic/ModuleBinder.StrictMode.cs`
- `src/TypeScriptCS.Core/Semantic/TypeResolver.cs`
- `src/TypeScriptCS.Core/Semantic/Symbols.cs`
- `src/TypeScriptCS.Core/Emit/TypePrinter.cs`
- `src/TypeScriptCS.Core/Emit/DeclarationEmitter.Visibility.cs`
- `src/TypeScriptCS.Core/Emit/JavaScriptEmitter.Modules.cs`
- `tests/TypeScriptCS.Tests/ParserAdvancedAndRecoveryTests.cs`
- `tests/TypeScriptCS.Tests/ImportTypeSecondArgumentParserRegressionTests.cs`
- `docs/history/experiments/0031-import-type-second-argument-attributes.md`
- `docs/history/index.md`
