# Experiment 0226: day0101 p06-set set2 array type-assertion unique-symbol regression

- Date: 2027-01-01 (Asia/Shanghai), night / p06-set set2.
- Status: **Accepted final set2 revision migrated as the cumulative patch into `p06-anchor`.** The final source/test includes both the 0225 draft and this repair; original evidence under `artifacts/night/set/` and `artifacts/night/set2/` remains read-only. Targeted verification was rerun before the item commit, and the combined gate is Experiment 0231 (independent a3 evidence under `artifacts/night/a3/`). No push, release, tag, version change, deployment change, configuration change, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`, 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Final set2 Native AOT candidate: 19,963,904 B, SHA-256
  `E3FA5A44FB81E1F6A0A7455A505706898FDA864A448A32CCD35758861FB596B2`, reporting
  `Version 0.5.0`.

## Confirmed counterexample and measured evidence

- Minimal counterexample from the set2 audit:
  `declare const s: unique symbol; const a = [s as typeof s]; const b: (typeof s)[] = a;`.
  Pinned Go `internal/checker/checker.go` `checkExpressionForMutableLocation` returns the
  checked type directly for `isTypeAssertion(node)`; `internal/checker/utilities.go`
  `isTypeAssertion` skips parentheses and accepts only `TypeAssertionExpression` and
  `AsExpression` (not `satisfies`). Experiment 0225's unconditional
  `WidenMutableArrayElementType` widened the assertion result to `symbol`, adding TS2322.
- Probe `artifacts/night/set2/inputs/probes/c5-type-assertion-regression.ts` covers `s as typeof s`,
  parenthesized assertions, `<typeof s>s`, nested arrays, element-level `s as const` (TS1355
  in both Go and candidate), generic call inference, inferred return, contextual array/tuple
  checks, and the `satisfies` negative control. Fixed-Go baseline, pre-C5 30e7774 read-only AOT,
  pre-fix 0225 AOT (read-only), and post-fix set2 AOT outputs are separated under
  `baseline/go/probes/`, `baseline/pre-c5-aot/probes/`, `outputs/pre-fix-aot/probes/`, and
  `outputs/aot-g1/probes/`; comparisons are `comparisons/pre-fix-vs-go.json` (SHA-256
  `796FA33D2B5EE5765E4887E183E6DEEC90358E9B75E18805759A4DE5036AE252`) and
  `comparisons/probes-vs-go.json` (SHA-256
  `93E29AB5E2C44D08B4A1086368BF3C75B6A7EDABC06A2FE66270B6336B43CD16`).
- On that combined probe, fixed Go and post-fix AOT both produce exactly two diagnostics:
  TS1355 at line 12 col 23 for invalid `s as const`, and TS2322 at line 32 col 7 for the
  deliberately unexempted `s satisfies typeof s` element widening (2/2 diagnostic-key match;
  the only stdout difference is the known unique-symbol display `typeof s` vs `unique symbol`).
  The pre-fix 0225 AOT produced nine diagnostics, adding TS2322 at assertion lines 4, 6, 8,
  10, 13, 19, and 23. The read-only pre-C5 30e7774 AOT did not have those assertion errors but
  also failed to widen `satisfies`; the final fix preserves assertion types while retaining
  Go's `satisfies` widening. Literal/object/tuple assertion controls
  (`assertion-literal-audit.ts`) exit 0 for Go, baseline, and final candidate.
- `String` relation audit probe `artifacts/night/set2/inputs/probes/c5-string-wrapper-audit.ts`
  covers structural `includes`/`length` targets, `HasMissing` negative control, custom
  `Box<T>` constructor with `Iterable<T>`, generic `takeIterable`, readonly arrays, and
  readonly unique-symbol `Set` construction. Fixed Go and final candidate both exit 2 with the
  single `HasMissing` TS2322 and LF-exact stdout; the pre-C5 baseline had three additional
  TS2345 failures on custom `Iterable<string>` constructor/generic calls. The hook is not
  `Set`-named or hardcoded.

## Product fix

- `Checker.IsMutableLocationTypeAssertion` unwraps parentheses and uses the existing
  `IsTypeAssertionExpression` predicate (`TypeAssertionExpression` or `AsExpression` with
  `AsExpression` kind, excluding `SatisfiesExpression`), mirroring pinned Go `isTypeAssertion`.
- Uncontextualized `CheckArrayLiteral` keeps baseline `WidenType(checkedElementType)` for
  assertion elements and applies `WidenMutableArrayElementType` only to non-assertion elements.
  Contextual array/tuple branches use `WidenContextualArrayElementType`, routing assertion
  elements to baseline `WidenMutableLiteralType(rawType)` and non-assertions to the C5 helper.
  All previous 0225 unique-symbol widening gains and contextual preservation remain.
- `CollectionConstructorInferenceRegressionTests` now has **7** permanent tests, adding
  `ArrayLiteralTypeAssertionsPreserveUniqueSymbolTypes`,
  `ArrayLiteralAssertionExceptionsKeepConstAndSatisfiesControls`, and
  `StringApparentPropertiesRelateToCustomIterableAndWrapperShapes` plus readonly unique-symbol
  `Set` coverage in the existing test. No test expectation was weakened and no old test was
  edited.

## Re-verification (set2)

- Targeted offline single-node tests (`-m:1 -nr:false`, shared compilation disabled): new
  regression class **7/7**; related targeted class set **27/27**. No full xUnit suite was run.
- Previous benefits retained: frozen 0225 probes still show `collection-constructors.ts`
  reduced to the single C2 default-parameter TS2322 at line 12 (Go exit 0) and
  `unique-symbol-array.ts` 1/1 diagnostic-key match; the earlier C5 probe set retains its
  5/5 core diagnostic-key matches and unchanged documented boundary probes.
- TypeNeg: **49/60** strict Go diagnostic-key matches, 0 skipped; **60/60** candidate
  diagnostics and LF-normalized stdout identical to day11 (`comparisons/type-neg-vs-day11.json`,
  SHA-256 `677AC1C367917E70C09BEF4EF892E1F0A9D57503556570669FBCD3C4E6B6C1D2`).
- blind105: **74 pass / 15 fail / 16 skip**; all **105** per-case projections identical to
  day11; raw stdout exact **81/89** executed non-skip cases (8 mismatches, 16 double-missing
  skips excluded, 0 one-sided missing) (`comparisons/blind105-vs-day11.json`, SHA-256
  `4069F7B188610BFF4AC8A0AF1EDC36ED635B2B12D328D41592AB626B415F0EAE`).
- official949: **754 pass / 65 fail / 130 skip**; **949/949** projections identical to day11;
  raw stdout exact **819/819** executed non-skip cases (0 mismatches, 130 skipped excluded,
  0 one-sided missing) (`comparisons/official949-vs-day11.json`, SHA-256
  `700C56FF1192F89BBD1E7CD3F315F3063E59BA5718489EDDD8EED517BB589D04`).
- R6 default check and emit (final runs under `runs/g2/` after the retained host-contention
  timeout attempt under `runs/g1/`): Vue **31**, Hono **38**, routing-controllers **0**,
  ts-essentials **0**; check and emit stdout match per project. Strict block diff against
  day11 (`comparisons/r6-diagnostics-diff.json`, SHA-256
  `A32D9714AB92C8D5CA259EA8F00AEBADA0D9552C6CF2E1640A868EC04A307254`) removes exactly two Vue
  diagnostics (V05 `cacheStatic.ts(410,31)`, V11 `utils.ts(381,49)`) and one Hono diagnostic
  (H26 `node.ts(15,33)`) and adds **0**. Disk/emit checks pass; strict equality to day11 is
  false only due to those three intended removals (`comparisons/r6-vs-day11.json`, SHA-256
  `43AF171A2363EB43DBB8EE1F7712AB496B533D8BBB49A088A7738BAD9255945C`).
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS + **461** maps),
  0 missing, 0 extra, 0 changed from day11, 0 regressions
  (`comparisons/r6-artifacts-direct-go.json`, SHA-256
  `AD1D7A591A95DC1C8289AAE5B1EBFE74A6F7C94362D780B486191113EE3D833C`).

## Rejected or superseded stages and remaining boundaries

- Retained harness timeout: the first R6 check attempt `runs/g1/r6-check-default/` recorded
  Vue `timedOut=true` at the default 90 s limit with zero diagnostics and zero emitted files
  under host contention. It is retained unchanged; retries under the same default limits at
  `runs/g2/r6-check-default/` and `runs/g2/r6-emit-default/` completed and supplied the
  verification evidence.
- No other semantic candidate was included. Residual R6 diagnostics remain Vue **31** and
  Hono **38** (routing-controllers and ts-essentials 0). The C2 default-parameter `new Set()`
  contextual initializer, computed well-known-symbol element access fallbacks
  (`s[Symbol.iterator]`, object `[Symbol.iterator]`), pre-existing expando unique-symbol
  widening, and unique-symbol/`unknown[]` diagnostic display wording differences remain
  documented boundaries outside this repair. No residual was suppressed or hard-coded; no
  performance claim is made.
