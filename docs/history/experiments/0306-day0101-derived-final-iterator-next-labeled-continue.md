# Experiment 0306: day0101 derivedFinal iterator-next and labeled-continue repair

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0253 on that branch, renumbered to 0306. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted review repair.** Final follow-up to Experiments 0302-0305; all prior
  records and frozen evidence remain preserved.
- Constraints: no commit, AOT, full xUnit, full conformance, or performance sampling; offline
  single-node builds and targeted xUnit only; no performance claim.

## Four-way reproduction and variant matrix

Fixed Go `89d5d5b`, frozen 0.6.0 rc6 `tscs.exe`, the prior `derived222` candidate, and the
rebuilt final candidate were all run on the same isolated matrix under
`artifacts/jan/derivedFinal/`. Matrix files cover direct/custom/aliased/default iterator
types, union ordering, mixed async/sync unions, builtin arrays/tuples/strings, and positive
plus negative labeled-continue/nested-loop paths.

| Variant | Fixed Go | Prior candidate | Final candidate |
|---|---|---|---|
| `IterableIterator<number, void, string>` | `Generator<number, void, string>` | `Generator<number, void, unknown>` | matches Go |
| `type AliasIterableIterator = IterableIterator<number, void, string>` | next `string`; parameter displays `AliasIterableIterator` | next `unknown`; parameter expanded | next `string`; alias parameter display remains expanded |
| custom `[Symbol.iterator](): IterableIterator<number, void, string>` | `Generator<number, void, string>` | next `unknown` | matches Go |
| `IterableIterator<number, void, string> \| Generator<string, void, number>` | `Generator<string \| number, void, string \| number>` | next `number` | matches Go |
| default `IterableIterator<number>` | return next `any`; parameter displays `IterableIterator<number>` | return next `unknown`, display includes `any, any` | return next `any`; default display remains expanded |
| `AsyncIterableIterator<number, void, string>` | `AsyncGenerator<number, void, string>` | already matched | matches Go |
| mixed `AsyncGenerator<number, void, string> \| IterableIterator<string, void, number>` | next `string \| number` | next `string` | matches Go |
| builtin `[1, 2]`, tuple, string | next `unknown` | already matched | matches Go |
| direct/nested outer labeled `continue` to `do...while(false)` | `1 \| undefined` | `number` | matches Go |
| labeled `continue` to `do...while(true)` | `number` | already matched | matches Go |
| labeled `continue` targeting inner `do...while(false)` | `1 \| undefined` | `number` | matches Go |
| labeled `continue` after unconditional return | `1 \| 2` | already matched | matches Go |

Frozen 0.6.0 retains its baseline output (`=> any` throughout plus TS2488 on the async mixed
yield-star line), proving these are new fixes rather than weakened baselines. The prior
candidate differs from the final candidate on 9 matrix keys; fixed Go and the final candidate
have 15 lines with only two known baseline display differences (alias-name expansion and
default generic-argument expansion, both already present in frozen 0.6.0), and **zero**
unexpected differences.

## Accepted fixes

- Sync iterator-next extraction now recognizes generic `Iterator`, `IterableIterator`,
  `IteratorObject`/`Generator` forms and recursively follows non-optional
  `[Symbol.iterator]()` return types. Union-typed iterables combine member next types as a
  union, while multiple sequential `yield*` statements still intersect their next types.
  Builtin iterable next types without a supplied TNext remain `unknown`.
- Labeled `do...while` completion now carries the loop label through continue scanning,
  accepts both unlabeled continues at the current loop and matching labeled continues from
  nested loops, ignores continues labeled for inner loops, and preserves sequence-aware
  exclusion of continues after unconditional return/throw.
- Added one permanent Fact to `DerivedMethodReturnInferenceTests` (now twelve Facts) covering
  direct/custom/alias/union/default/async iterator variants, builtin controls, and all
  positive/negative labeled-continue cases.

## Bound verification

- Offline single-node Release build (`-m:1 -nr:false`, isolated `derivedFinal/build`):
  **0 warnings / 0 errors**.
- Matrix exits are **2** for Go, frozen 0.6.0, prior candidate, and final candidate. Go matrix
  normalized SHA-256 is
  `4ead543ddfbb7679cff6f79896891b779ebdd71041e42cc663413fc04ab93be7`.
- Original blind target `derivedclasstransitivity3-037ebabe`: Go and final candidate
  normalized equality **true**, both exit **2** (`379 B` Go, `380 B` final differing only
  by final CR/LF); frozen 0.6.0 and prior outputs are retained for comparison.
- Targeted xUnit filter: **63/63 passed**, 0 skipped; new class **12/12**. TRX is persisted at
  `artifacts/jan/derivedFinal/evidence/trx/derivedFinal-targeted.trx`.
- Raw stdout/stderr for matrix and target, normalized outputs, capture script, TRX, and bound
  SHA-256 hashes of Go/frozen/prior/final binaries, inputs, outputs, TRX, and modified
  source/test files are under `artifacts/jan/derivedFinal/evidence/`.

## Rejected or bounded experiments

- Alias/default parameter display expansion was **not changed**: both frozen 0.6.0 and the
  prior candidate already exhibit it, so it is recorded as a pre-existing display boundary
  rather than mixed into this return-inference repair.
- No broad control-flow rewrite, custom-thenable expansion, gate change, baseline change, or
  modification to existing tests was made.

## Limits

- No full suite, AOT publish, conformance rerun, commit, or performance sample was run.
- The provisional method helper remains a structural approximation; all confirmed iterator
  protocol and labeled-continue paths are covered by permanent tests and bound raw evidence.
