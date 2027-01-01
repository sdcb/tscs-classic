# Experiment 0308: day0101 deriveFixFinal bigint union/constrained operand repair

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0255 on that branch, renumbered to 0308. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted blocking-regression repair.** Follow-up to Experiments 0302-0307; all
  earlier records and frozen evidence remain preserved.
- Constraints: no commit, AOT, full xUnit, full conformance, or performance sampling; offline
  single-node builds and targeted xUnit only; no performance claim. Heavy build/test commands
  used the required Jan build-slot wrapper; batch probes used a 30 s timeout and 2 GiB Windows
  Job memory limit with file-backed bounded output.

## Independent reproduction

Fixed Go `89d5d5b`, frozen 0.6.0 rc6, the prior `deriveFix` candidate, and the rebuilt final
candidate were run on the same isolated matrix under `artifacts/jan/deriveFixFinal/`.

| Matrix group | Fixed Go | Frozen 0.6.0 | Prior candidate | Final candidate |
|---|---|---|---|---|
| direct `bigint` / `1n` / alias primitive | return `bigint` | 3 errors (`number`) | already `bigint` | `bigint` |
| all-bigint union `1n \| 2n`, reversed/alias union | return `bigint` | errors (`number`) | errors (`number`) | `bigint` |
| constrained `T extends bigint`, `T extends 1n \| 2n`, alias constraint | return `bigint` | errors (`number`) | errors (`number`) | `bigint` |
| numeric union `1 \| 2` / constrained `T extends number` positive | return `number` | `number` | `number` | `number` |
| wrong numeric-to-bigint assignments | 2 TS2322 errors | errors | 2 TS2322 errors | same 2 TS2322 errors |

The prior candidate emitted six extra false positives on the union/constrained bigint rows;
frozen emitted nine bigint positives as `number`. Final normalized stdout is byte-identical
to fixed Go: only the two negative numeric-assignment diagnostics remain (lines 33 and 34).

## Accepted minimal fix

- Reused the existing, regular-checker `Checker.IsBigIntBinaryOperand` contract by exposing it
  internally and deleting the narrower provisional `IsSimpleBigIntOperand` predicate. It
  accepts direct bigint primitive/literal, constrained type parameters recursively, and
  non-empty unions whose members are all bigint; aliases resolve through normal materialization.
- No other binary operator or inference path changed; numeric union/constraint controls still
  infer `number`.
- Added one permanent Fact to `DerivedMethodReturnInferenceTests` (now sixteen Facts) covering
  union order, aliases, constrained type parameters, and positive/negative numeric controls.

## Bound verification

- Required-slot offline single-node Release build (`-m:1 -nr:false`, isolated
  `deriveFixFinal/build`): **0 warnings / 0 errors**.
- Targeted xUnit filter (required-slot wrapper): **67/67 passed**, 0 skipped; new class
  **16/16**. TRX is persisted at
  `artifacts/jan/deriveFixFinal/evidence/trx/deriveFixFinal-targeted.trx`.
- Final matrix: normalized Go/final equality **true**, same two diagnostic positions/codes,
  all four runs exit **2**, no timeouts; prior changed on 6 keys and frozen on 9 keys.
- Original blind target `derivedclasstransitivity3-037ebabe`: Go/final normalized equality
  **true**, both exit **2** (`379 B` Go, `380 B` final differing only by final CR/LF).
- Adjacent `deriveFix` matrix: Go/final same diagnostic positions and codes. Adjacent
  `derivedFinal` matrix: 15/15 lines with zero unexpected Go differences after the two
  previously recorded display boundaries.
- Raw stdout/stderr, bounded runner/capture script, TRX, and SHA-256 binding manifest for
  Go/frozen/prior/final binaries, inputs, outputs, TRX, and modified source/test files are
  under `artifacts/jan/deriveFixFinal/evidence/`.

## Rejected or bounded experiments

- No duplicate bigint predicate was expanded ad hoc; the existing regular-checker contract
  was reused to avoid divergence.
- No gates, baselines, frozen evidence, existing tests, or unrelated inference paths were
  modified.

## Limits

- No full suite, AOT publish, conformance rerun, commit, or performance sample was run.
- Provisional method inference remains a structural approximation; the confirmed bigint
  union/constraint boundaries are locked by permanent tests and bounded bound evidence.
