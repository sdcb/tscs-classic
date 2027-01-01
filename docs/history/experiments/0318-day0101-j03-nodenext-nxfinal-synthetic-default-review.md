# Experiment 0318: day0101 j03-nodenext nxFinal synthetic-default review correction
> Integration provenance (2027-01-01): migrated from `j03-nodenext` uncommitted final change; originally Experiment 0264 on that branch, renumbered to 0318. Combined integration is Experiment 0329.


Date: 2027-01-01 (Asia/Shanghai)

## Review disposition

The independent read-only review of Experiment 0263 was reproduced and accepted. For a
NodeNext CJS consumer importing `declare const pkg: { default: number }; export = pkg;`,
fixed Go 89d5d5b and frozen rc6 both emitted
`TS2322: Type '{ default: number; }' is not assignable to type 'number'.`, while the
pre-fix working candidate exited 0. The new candidate had incorrectly preserved the RHS
`default` member where Go's synthetic-default wrapper uses the complete `export =` value.

The previous record 0263 is retained. New inputs, bounded probe logs, TRX files, and the hash
binding are isolated under `artifacts/jan/nxFinal/`.

## Accepted correction

1. Synthetic-default wrappers for ordinary objects, type aliases, and callable intersections
   now replace any RHS `default` member with the complete `export =` value, preserve the
   other RHS member order, and append the synthetic member. This restores required/optional
   default, order/display, alias, alias-chain, and ESM-consumer behavior.
2. The signature gate now uses the existing callable/constructable traversal, covering
   `IntersectionType`, so function-plus-default RHS values are not flattened.
3. Context-sensitive module-type behavior observed in the oracle is preserved: a CJS
   consumer of `typeof import(...)` with an existing `default` keeps that module member and
   its anonymous namespace display; an ESM consumer importing the CJS module applies the
   synthetic default containing the complete module type and places it after non-default
   exports.
4. Namespace imports whose `export =` value is a union retain the pre-0263 provisional path
   instead of attempting union spread semantics.

## Rejected experiments and remaining boundaries

- **Unconditional preservation/override of existing `default`** was rejected after the
  fixed-Go and rc6 counterexample above and after the optional/alias/ESM matrix showed the
  wrapper must follow right-precedence only when a synthetic default applies.
- **Expanding union `export =` synthetic defaults** was rejected for this round. The
  candidate now matches rc6 byte-for-byte on the union case while both still differ from Go;
  union spread is a pre-existing boundary outside the reviewed regression.
- **Changing general intersection display parenthesization** was rejected as an unrelated
  display-layer expansion. Fixed Go prints `(() => void) & { default: number; }`; rc6 already
  printed `() => void & { default: number; }`, and the corrected wrapper inherits that
  existing formatting. Exit/error behavior is restored from the pre-fix false pass.
- **Implementing non-identifier `export = Holder.pkg`** was not attempted. Candidate and rc6
  both remain unchanged on that unsupported form.

## Variant matrix and binding

The expanded matrix contains the original blind materialization plus 36 variants covering
required/optional/default-before-or-after properties, type alias and alias chain,
`import * as` / `import = require` / `typeof import` / qualifier / default import, CJS and
ESM consumers, direct object/no-default/index-signature/primitive/function/intersection/union
RHS values, wrapper display order, and non-identifier export assignment.

Every binary ran in a Windows Job limited to 2 GiB with a 15 s per-process timeout and capped
256 KiB output capture. Final measurements:

- 37 cases, candidate stdout+stderr+exit exact with fixed Go: **33/37**.
- Of the 8 cases where frozen rc6 already matched Go, final candidate matches all **8/8**:
  **0 new regressions**.
- **25** cases improved from baseline mismatch to Go exact, including the original blind
  materialization and all newly fixed synthetic-default cases.
- **4** residual mismatches were already rc6 mismatches: function-intersection display
  parentheses (two cases), union wrapper (candidate stays byte-identical to rc6), and
  non-identifier export assignment (candidate stays byte-identical to rc6).
- Prior clean 15-case matrix remains **15/15 exact**.

The final matrix JSON files both bind candidate CLI SHA-256
`F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0` and Core DLL
`F6A1B110A53DC3C447BD62705F654E243643721736CEBF00EF87C85F7F09FE10`.
`artifacts/jan/nxFinal/evidence/binding.json` additionally binds modified source/test files,
the tests assembly, and both TRX files.

## Permanent tests and TRX

`tests/TypeScriptCS.Tests/NodeNextExportAssignmentRelationRegressionTests.cs` expanded from
9 to 15 Facts. New positive/negative coverage includes required, optional, reordered, typed
alias, alias-chain, ESM, CJS/ESM module-namespace context, callable-intersection, and direct
positive paths.

- New regression class: **15/15 passed**.
- Targeted module/relation cohort: **196/196 passed**, TRX SHA-256
  `0F82AC080C501A898CCA8BEC03479B3849D69A9464A097CEBF76ED81A68DE9BA`.
- Additional module/export/namespace cohort: **32/32 passed**, TRX SHA-256
  `8BFB0C717D36E88F22CC3514510BF930F66AA25AAAFEC75CABA05A43F59B2522`.
- Offline Release CLI build completed with 0 warnings and 0 errors through the local Jan
  build-slot wrapper.

## Limits

No commit, push, AOT publish, full xUnit run, full conformance gate, or performance sample was
run. Frozen blind105/official949/TypeNeg/Vue/Hono/1,104-artifact totals were not rerun and
are not claimed as updated. The four residual matrix boundaries and the previously documented
DOM `Plugin` shadow inputs remain recorded rather than silently broadened.
