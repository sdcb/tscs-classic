# Experiment 0304: day0101 derived22 async yield and control-flow review fixes

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0304. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted review repair.** Follow-up to Experiments 0302 and 0303; both records are
  retained unchanged.
- Constraints: no commit, AOT, full xUnit, full conformance, or performance sampling; offline
  single-node builds and targeted xUnit only; no performance claim.

## Independent reproduction before fixes

Fixed Go `89d5d5b` (`tsgo` pinned artifact) and the previous candidate were run on isolated
inputs under `artifacts/jan/derived22/oracle/input/` and `artifacts/jan/derived22/work/`.
Oracle stdout and normalized equality evidence are persisted under
`artifacts/jan/derived22/oracle/baseline/` and `artifacts/jan/derived22/candidate/`.

| Probe | Pinned Go | Candidate before fix | Verdict |
|---|---|---|---|
| `async *m(g: AsyncGenerator<number>) { yield* g; }` | `AsyncGenerator<number, void, any>` | `AsyncGenerator<any, void, any>` plus erroneous TS2488 | Confirmed async-yield-star defect and semantic iterability defect |
| `yield* a; yield* b` with next types `string` and `number` | `Generator<number, void, never>` | `Generator<number, void, string>` | Confirmed first-only next-type defect |
| `{ async *m(p: Promise<number>) { return p; } }` | `AsyncGenerator<never, number, unknown>` | `AsyncGenerator<never, Promise<number>, unknown>` | Confirmed object async-generator return defect |
| `do { if (c) return 1; continue; } while (false)` | `(c: boolean) => 1 | undefined` | `(c: boolean) => number` | Confirmed continue-to-condition defect |
| `switch { case 1: return 1; break; default: return "x"; }` | `(x: number) => "x" | 1` | `"x" | 1 | undefined` | Confirmed unreachable-break defect |
| `continue` after unconditional return / reachable `if (c) break` controls | `() => number` / `"x" | 1 | undefined` | matched Go | Positive/negative controls retained |
| custom `{ [Symbol.asyncIterator](): AsyncIterator<number> }` | `AsyncGenerator<number, void, any>` | fixed with async iterable path | Added regression for explicit asyncIterator protocol wording |

## Accepted fixes

- Async generator `yield*` now resolves async iterables/iterators, including
  `AsyncGenerator` generics and `[Symbol.asyncIterator]`, with sync-iterable fallback; the
  semantic yield-star check uses the existing for-await iteration path so valid async
  iterables no longer emit TS2488.
- Multiple `yield*` next types are aggregated with normalized intersection
  (`string & number -> never`) instead of first-wins.
- Object-literal async-generator inferred returns are awaited with the existing Checker
  unwrapping contract before generator wrapping.
- `do...while` completion accounts for reachable `continue` transferring to the condition;
  unreachable `continue` after abrupt completion remains excluded.
- Switch-break and loop-exit structural scans are sequence-aware: statements after an
  unconditional return/throw cannot fabricate an exit edge, while reachable conditional
  breaks still do.
- Added two permanent Facts to `DerivedMethodReturnInferenceTests` (now ten Facts) covering
  async/custom `yield*`, next intersection, object async-generator Promise return,
  do-while continue, and reachable/unreachable switch-break controls.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, isolated `derived22/build`): **0 warnings,
  0 errors**.
- Fixed-Go vs rebuilt-candidate normalized output across `review22-counterexamples.ts` and
  `async-iterable-custom.ts`: **8/8 diagnostics equal**, both exit **2**, SHA-256 prefix
  `773a75cba0972086`.
- Original blind target `derivedclasstransitivity3-037ebabe`: candidate exit **2**, stdout
  **379 bytes**, exact ordinal equality with frozen rc6 oracle stdout **true**.
- Targeted xUnit filter (new class plus existing method-return, generator, async, overload,
  control-flow, bivariance, and class-flow classes): **61/61 passed**, 0 skipped; new class
  **10/10**.

## Rejected or bounded experiments

- No gate, baseline, existing test, or frozen evidence was modified; prior 0302/0303 records
  remain intact.
- No additional custom-thenable or broad control-flow refactor was introduced beyond the
  reproduced async iterator/Promise and exit-edge defects.

## Limits

- No full suite, AOT publish, conformance rerun, commit, or performance sample was run.
- The provisional method helper remains a structural approximation; the newly confirmed
  Go boundaries are locked by permanent tests and persisted oracle baselines.
