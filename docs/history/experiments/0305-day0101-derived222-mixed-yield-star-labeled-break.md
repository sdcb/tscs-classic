# Experiment 0305: day0101 derived222 mixed yield-star union and labeled-break repair

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0305. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted review repair.** Follow-up to Experiments 0302-0304; all prior records
  remain preserved.
- Constraints: no commit, AOT, full xUnit, full conformance, or performance sampling; offline
  single-node builds and targeted xUnit only; no performance claim.

## Independent three-way reproduction

For the new probe, fixed Go `89d5d5b` (`tsgo` SHA-256 `28ff1fef...0936e5`), frozen 0.6.0
rc6 `tscs.exe` (`fe7002d0...31dc02`), and the previous candidate were all executed. Final
candidate outputs were then captured from the rebuilt CLI bound to the modified source files.
Raw stdout/stderr, exits, normalized output, TRX, and hashes live under
`artifacts/jan/derived222/`.

| Probe | Fixed Go | Frozen 0.6.0 | Candidate before fix | Final candidate |
|---|---|---|---|---|
| `async *m(value: AsyncGenerator<number, void, string> \| Generator<string, void, string>) { yield* value; }` | `AsyncGenerator<string \| number, void, string>`, no TS2488 | `TS2488` at line 5 plus return `any` | `AsyncGenerator<any, void, unknown>` | exact Go message, no TS2488 |
| `done: { return 1; break done; }` | `() => number` | `() => any` | `() => 1 \| undefined` | `() => number` |
| reachable control: `done: { if (c) break done; return 1; }` | `(c: boolean) => 1 \| undefined` | `(c: boolean) => any` | `(c: boolean) => 1 \| undefined` | `(c: boolean) => 1 \| undefined` |

Actual pinned Go emits the union member order `string | number`, not the reviewer text's
`number | string`; the final candidate matches actual Go ordered text.

## Accepted fixes

- `InferSimpleYieldStarElementType` now distributes over union members and type-parameter
  constraints. Each async-generator `yield*` union member tries async iteration first and
  falls back to sync iteration independently, then combines yielded elements into a union.
- `InferSimpleYieldStarNextType` similarly distributes over union members and combines known
  next types with normalized intersection; mixed async/sync union therefore yields
  `string | number` with next `string`.
- `SimpleMethodContainsLabeledBreak` now scans blocks with sequence-aware reachability and
  stops after an unconditional return/throw, so unreachable labeled breaks cannot fabricate
  a normal completion edge while reachable labeled breaks still do.
- Added one permanent Fact to `DerivedMethodReturnInferenceTests` (now eleven Facts) with
  both the mixed async/sync union and unreachable/reachable labeled-break positive and
  negative controls.

## Verification and bound evidence

- Offline single-node Release build (`-m:1 -nr:false`, isolated `derived222/build`):
  **0 warnings / 0 errors**.
- Fixed Go vs final candidate on `review222-counterexamples.ts`: **3/3 normalized diagnostics
  equal**, all three-way exits **2**; normalized SHA-256
  `879cbaa658f7a4dbec6ff1a2ef6a720da86ad843f7c18c9b7d506093b9918069`.
- Original blind target `derivedclasstransitivity3-037ebabe` rerun with all three tools:
  fixed Go and final candidate normalized equality **true** (`379 B` oracle, `380 B` candidate
  differing only by final CR/LF), both exit **2**; frozen 0.6.0 retains the old `=> any`
  output. Raw logs are persisted under `artifacts/jan/derived222/evidence/target/`.
- Targeted xUnit filter (new class plus existing method-return, generator, async, overload,
  control-flow, bivariance, and class-flow classes): **62/62 passed**, 0 skipped; new class
  **11/11**. TRX is persisted at
  `artifacts/jan/derived222/evidence/trx/derived222-targeted.trx`.
- Binding manifest at `artifacts/jan/derived222/evidence/binding-hashes.json` records SHA-256
  for the Go/frozen/final binaries, probe copies, raw and normalized outputs, target logs,
  TRX, and all modified semantic source/test files. Raw capture commands are reproducible
  via `artifacts/jan/derived222/evidence/capture.py`.

## Rejected or bounded experiments

- No change was made to gates, baselines, frozen evidence, prior tests, or prior history
  records; frozen 0.6.0 remains an untouched comparison binary.
- No broad control-flow rewrite or custom thenable expansion was added beyond the two
  confirmed paths.

## Limits

- No full suite, AOT publish, conformance rerun, commit, or performance sample was run.
- The provisional method helper remains a structural approximation; these confirmed
  async/sync union and labeled-exit boundaries are locked by permanent tests and raw bound
  evidence.
