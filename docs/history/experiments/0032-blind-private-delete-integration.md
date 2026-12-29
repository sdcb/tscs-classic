# Experiment 0032: Blind private-name delete integration

Date: 2026-12-29 (Asia/Shanghai)

- Integration branch: `integration/plan-b-20261229` in
  `tscs-wt-plan-b-integration-20261229`; starting commit
  `aae63e8a83f0fd5a41f6c5ab7a19543c857f78f4` (Experiment 0031, import-type
  second-argument attributes).
- Candidate: `fix/blind-private-names-delete-20261229` in
  `tscs-wt-blind-private-delete-20261229`, based on `0fb1fd4`; four modified
  source files and two new regression test files, all uncommitted and unpushed
  in the candidate worktree.
- Scope: independently review the delete4 candidate and its two P1 fixes,
  preserve the already-committed import2 integration, run the affected tests,
  the permitted full serial xUnit run, and the frozen 105-configuration
  differential. No performance sampling, release, tag, push, remote execution,
  oracle update, or baseline weakening was performed.

## Candidate and P1 review

The review started from the candidate's
`artifacts/plan-b/delete4/evidence.md` and raw outputs. All six candidate files
were inspected: `Checker.cs`, `Checker.Classes.cs`, `Checker.Helpers.cs`,
`TypeResolver.cs`, `DeleteAccessorReadonlyOrderRegressionTests.cs`, and
`PrivateNameDeleteRegressionTests.cs`.

Both P1 findings were reproduced independently against the candidate binaries
and the pinned Go oracle:

1. **Private-name delete over a readonly index signature.** For
   `delete x.#p` on an interface with only a readonly string index signature,
   the pre-fix delete3 candidate emitted wrong `TS2542` at `(5,8)` plus
   `TS18011` at `(5,8)`. The delete4 candidate and integrated candidate emit
   `TS18011` at `(5,8)` and `TS2339` at `(5,10)`, matching the pinned oracle
   token-for-token. The non-delete boundary `x.#p = 1` remains `TS2542` versus
   the oracle's `TS2339`; this was already present at the baseline and is not
   changed or expanded here.
2. **Setter-only missing parameter type.** CLI-level output was already
   deduplicated to one `TS2304`, but the public `Compiler.CompileFile` raw
   diagnostics path exposed the regression. Against the same input, the
   baseline probe returned `COUNT=1`, the delete3 prefix returned `COUNT=3`
   (three identical `2304|29|11` records), and the delete4 candidate and
   integrated candidate both return `COUNT=1`. The regression test asserts both
   this raw path and the deduplicated `CompileProject` result.

The new `_checkedObjectLiteralSetterParameterTypes` cache was checked for
lifetime and context safety. It is an instance field of `Checker`, keyed by
reference identity of `SetAccessorDeclarationSyntax`; it is not static, is not
shared between source checkers, and is bounded by the syntax nodes in the
checker's source. It is populated from the first
`CheckObjectLiteralAccessorBody` result guarded by
`_checkedObjectLiteralSetters.Add(setter)`, and the fallback path resolves with
the same `CurrentTypeEnvironment`. Seven additional probes covered top-level
type queries, a generic forward lexical reference, generic arrows, generic
class field initializers, contextual paired accessors, nested `as const`
literals, and binding-pattern setter parameters. Delete4 prefix, delete4 final,
and the integrated candidate produced identical stdout and exit codes on all
7/7 cases. Three of those cases retain pre-existing oracle differences, but all
three are identical before and after the cache change.

## Integration and provenance

The six candidate files were applied with `apply_patch` on top of `aae63e8`:

- `src/TypeScriptCS.Core/Semantic/Checker.cs`
- `src/TypeScriptCS.Core/Semantic/Checker.Classes.cs`
- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`
- `src/TypeScriptCS.Core/Semantic/TypeResolver.cs`
- `tests/TypeScriptCS.Tests/DeleteAccessorReadonlyOrderRegressionTests.cs`
- `tests/TypeScriptCS.Tests/PrivateNameDeleteRegressionTests.cs`

The two new test files match the candidate byte-for-byte (`51FECDD0…49C6` and
`FDA17212…714D`), and `Checker.cs`/`Checker.Helpers.cs` match the candidate
byte-for-byte. `Checker.Classes.cs` and `TypeResolver.cs` were already changed
by Experiment 0031, so their integrated files necessarily differ from the
candidate; their working-tree candidate diffs match the candidate diffs on
4/4 source files after normalizing hunk offsets and index lines. Experiment
0031's `ImportAttributesSyntax` and resolution-mode changes remain present and
its 30/30 regression class still passes. No candidate artifacts were imported.

Pinned inputs for the differential were unchanged:
`../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
(TypeScript submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`), frozen
manifest SHA-256 `E382683F…ADB`, selection lock SHA-256 `D71DA89D…53CC`,
and frozen 13x6 oracle `../tscs/artifacts/tools/tsgo.exe` SHA-256
`28FF1FEF…36E5`.

## Verification

All evidence is retained under the ignored
`artifacts/plan-b/integrate2/` directory and is excluded from the commit.

- **Release build:** `dotnet build TypeScriptCS.slnx -c Release -m:1`,
  **0 warnings / 0 errors**, 49.90 s (`build/release-build/`, stdout SHA-256
  `7FDE3823…0245`).
- **Targeted tests (serial settings):**
  - new delete/accessor regression classes: **13/13** passed
    (`test-results/new-regressions/new-regressions.trx`, SHA-256
    `42155ABA…F2F`);
  - delete4 affected cohort (24 classes): **181/181** passed
    (`test-results/delete-cohort/delete-cohort.trx`, SHA-256 `9CEF682E…45C7`);
  - index/private-name related classes: **28/28** passed
    (`test-results/index-related/index-related.trx`, SHA-256 `04FA6885…B5D2`);
  - import2 regression class: **30/30** passed
    (`test-results/import2-regression/import2-regression.trx`, SHA-256
    `5279322C…D516`);
  - import2 related parser classes: **14/14** passed
    (`test-results/import2-related/import2-related.trx`, SHA-256 `9B52DFEC…35D`).
- **Full serial xUnit:** expected 3,788 baseline + 30 import2 + 13 delete4
  tests = **3,831**; TRX reports **3,831 total / 3,831 executed / 3,831 passed
  / 0 failed / 0 skipped**, Completed, 3.031 minutes
  (`test-results/full-serial/full-serial.trx`, SHA-256
  `A4877C89…CE67`).
- **Direct repros:** `direct/repros/` reproduces the two P1 cases plus the
  unchanged `x.#p = 1` boundary against the integrated CLI, pinned oracle, and
  baseline AOT. The integrated candidate matches the oracle diagnostics on both
  P1 cases; the direct CLI exit-code difference remains the known tscs/oracle
  `2` versus `1` behavior. `direct/cache-context/` contains the 7-case cache
  matrix and is byte-identical to the delete4-final candidate on 7/7 cases.
- **CompileFile probe:** `probes/runs/{baseline,prefix,integrated}/` preserve
  the raw public-API counts `1 / 3 / 1` for the setter-only case.

### Frozen 105-configuration differential

The canonical manifest has 78 source cases expanded to 105 configurations
(89 executed, 16 skipped). The integrated candidate was run with the frozen
oracle and compared case-by-case with
`../tscs/artifacts/plan-b/baseline/anchors/blind-13x6-0fb1fd4/run/results.json`.

| Run | Pass / Fail / Skip | Candidate diagnostics match oracle | Failure checks (candidate diag / exit consistency / exit match / oracle diag / oracle exit) |
| --- | --- | --- | --- |
| Baseline `0fb1fd4` | 59 / 30 / 16 | 80/105 | 25 / 13 / 9 / 10 / 4 |
| Integrated candidate | 60 / 29 / 16 | 82/105 | 23 / 11 / 7 / 10 / 4 |

**103/105 configurations are exactly unchanged** in candidate stdout, stderr,
and exit code. Conditions and diagnostics for all 105 oracle runs are unchanged
(`105/105`), including the oracle's own 10 diagnostics-baseline and 4 exit
consistency discrepancies. Exactly two previously silent candidate gaps close:

- `blind13x6/nodenext/parseimportattributeserror-0822cedd`: diagnostics
  `0 -> 23`, exit `0 -> 2`; candidate now matches oracle. The official legacy
  baseline still expects 33 diagnostics, so the overall conformance status
  remains `fail` because of the unchanged oracle-vs-official 10-diagnostic
  gap.
- `blind13x6/classes/privatenamesnodelete-031e5224`: diagnostics `0 -> 2`,
  exit `0 -> 2`, matching oracle; status `fail -> pass`.

No candidate regression versus baseline was found. The comparison reports
20 candidate-added / 14 candidate-removed diagnostics relative to oracle
(baseline was 20 / 16); the two removed diagnostics are the two closed misses.
Evidence: `conformance/13x6/candidate/{results,summary}.json` and
`conformance/13x6/comparison/{comparison.json,comparison.txt}`.

## Rejected attempts

Two harness-only attempts were preserved under
`artifacts/plan-b/integrate2/attempts/` and excluded from conclusions:

- `precheck-invalid-options/`: the first CLI matrix passed the option array as
  one joined argument, producing `TS5023` on all tools; corrected to individual
  process arguments and rerun in `precheck/`.
- `comparison-initial-diagnostic-formatting/`: the first 105-config comparison
  retained the correct JSON data but rendered raw diagnostic objects in the
  text report; the comparison was regenerated with normalized diagnostic
  strings in `conformance/13x6/comparison/`.

## Boundaries and unresolved items

- The integrated branch contains two accepted Plan B slices: Experiment 0031
  and this delete4 slice. No other branch, main worktree, or sibling worktree
  was modified.
- The 105-configuration run still has 29 failing configurations and 16
  unchanged skips; the oracle's 10-vs-official diagnostics and 4 exit-code
  discrepancies are intentionally retained. The old `x.#p = 1` private-index
  write gap and the three unchanged cache-probe oracle residuals remain
  outside this task.
- No performance claim is made, and no full gate or release claim beyond the
  recorded serial xUnit, targeted tests, direct probes, and 105-config
  differential is made.
