# Experiment 0307: day0101 deriveFix riskB sem regressions

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0254 on that branch, renumbered to 0307. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted blocking-regression repair.** Follow-up to Experiments 0302-0306; prior
  records and frozen evidence remain preserved.
- Constraints: no commit, AOT, full xUnit, full conformance, or performance sampling; offline
  single-node builds and targeted xUnit only; no performance claim.

## Reproduction of the three reported sem regressions

The three riskB cases were rerun with fixed Go, frozen 0.6.0, the prior `derivedFinal`
candidate, and the rebuilt final candidate. Raw outputs and a positive/negative matrix are
under `artifacts/jan/deriveFix/`.

| Case / matrix path | Fixed Go | Frozen 0.6.0 | Prior candidate | Final candidate |
|---|---|---|---|---|
| `yield "x" as const` / `yield 1 as const` | no diagnostics, literal yields preserved | no diagnostics | widened to `Generator<string>` / `AsyncGenerator<number>` | no diagnostics; literal regular types preserved |
| plain `yield "x"` negative control | error assigning `Generator<string>` to `Generator<"x">` | same widened diagnostic absent semantics | same widened error | same expected error; positive controls remain silent |
| dual async+sync iterator, async generator | only wrong `next("bad")` rejected for `boolean` | no error (missed true error) | rejected wrong `next(true)` for `string` and missed `next("bad")` | async `TNext=boolean` selected; only `next("bad")` rejected, including reversed property order |
| dual async+sync iterator, sync generator | `TNext=string` selected; `next(true)` rejected | no error | same protocol error shape | `next("ok")` accepted, `next(true)` rejected for `string` |
| nested `bigint` return `if (x) return x + x; return x;` | `bigint` | widened to `number` for most binary ops | `number \| bigint` | `bigint`; subtract/bitwise/shift/power/literal-operand controls all `bigint` |
| numeric binary control | `number` | `number` | `number` | `number`; wrong bigint-to-number function assignment still errors |

The final matrix has the same five diagnostic positions and codes as fixed Go
(`derivefix-matrix.ts` lines 39, 44, 47, 50, 59); all positive cases are silent. Remaining
text-chain/tuple-rendering differences for TS2322/TS2345 are pre-existing diagnostic
formatting, not changed semantics. Prior candidate differs on 12 matrix keys and frozen
differs on 7 matrix keys, confirming these are corrected regressions against baseline.

## Accepted minimal fixes

- `as const` literals in the fresh-literal method path now pass through the existing
  `Checker.GetRegularTypeOfLiteralType`; yield/return literal values remain literal while
  non-const yields and returns still widen. As a direct consequence of the same root fix,
  the previously recorded adjacent `as-const-return` boundary is also corrected: Go/final
  now both emit no diagnostics, while frozen/prior emit two TS2322 errors.
- When an async generator delegates with `yield*`, async-iterator `TNext` is tried before the
  sync fallback; sync generators continue to use sync `TNext`. The dual-protocol test covers
  both property orders and positive/negative `next(...)` calls.
- Binary arithmetic/bitwise/shift operators return `bigint` only when both inferred operands
  are bigint primitive/literal types, otherwise retain `number`; `bigint` nested returns are no
  longer polluted by an inferred numeric operand.
- Added three permanent Facts to `DerivedMethodReturnInferenceTests` (now fifteen Facts) with
  positive and negative coverage for all three repairs.

## Bound verification

- Offline single-node Release build (`-m:1 -nr:false`, isolated `deriveFix/build`):
  **0 warnings / 0 errors**.
- Targeted xUnit filter: **66/66 passed**, 0 skipped; new class **15/15**. TRX is persisted at
  `artifacts/jan/deriveFix/evidence/trx/deriveFix-targeted.trx`.
- Original blind target `derivedclasstransitivity3-037ebabe`: Go/final normalized equality
  **true**, both exit **2** (`379 B` Go, `380 B` final differing only by final CR/LF); frozen
  0.6.0 and prior outputs retained for baseline comparison.
- Adjacent `derivedFinal` matrix rerun: **15/15 lines**, zero unexpected Go differences after
  excluding the two previously recorded frozen-baseline parameter-display boundaries.
- Raw stdout/stderr for matrix, target, adjacent outputs, capture script, TRX, and SHA-256
  binding manifest for Go/frozen/prior/final binaries, inputs, outputs, TRX, and modified
  source/test files are under `artifacts/jan/deriveFix/evidence/`.

## Rejected or bounded experiments

- No general expression-inference or control-flow refactor was added. The three edits are
  confined to regularizing explicit `as const`, ordering dual-protocol next selection, and
  recognizing bigint operands in the existing binary result switch.
- No gates, baselines, frozen evidence, or existing tests were modified.

## Limits

- No full suite, AOT publish, conformance rerun, commit, or performance sample was run.
- Provisional method inference remains a structural approximation; the confirmed riskB
  regressions are locked by permanent tests and raw bound evidence.
