# Experiment 0303: day0101 derived2 review fixes for method return inference

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0303. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted review repair.** Follow-up to Experiment 0302; its record is retained.
- Constraints honored: no commit, AOT, full xUnit, full conformance, or performance sampling;
  offline single-node builds and targeted xUnit only; no performance claim.

## Independent reproduction before fixes

Fixed oracle: typescript-go checkout `89d5d5b` and the main tree's pinned `tsgo` artifact.
Inputs and persistent oracle stdout are under ignored
`artifacts/jan/derived2/oracle/input/` and `artifacts/jan/derived2/oracle/baseline/`.
Candidate work copies and outputs are isolated under `artifacts/jan/derived2/work/`,
`artifacts/jan/derived2/candidate/`, and `artifacts/jan/derived2/build/`.

| Probe | Pinned Go | Candidate before fix | Verdict |
|---|---|---|---|
| `f(n: number, c: boolean) { if (c) return n; return 1; }` | `(n: number, c: boolean) => number` | `number \| 1` | Confirmed new regression |
| `g(c) { return c ? true : false; }` / `if/return true/false` | `(c: boolean) => boolean` | `true \| false` | Confirmed same-base fold regression |
| `s(value: string, c) { if (c) return value; return "x"; }` | `string` | `string \| "x"` | Confirmed same-base fold regression |
| `do { if (c) return 1; } while (true)` | `(c: boolean) => number` | `1 \| undefined` | Confirmed control-flow defect |
| `do { if (c) return 1; break; } while (true)` | `1 \| undefined` | `1 \| undefined` | Positive exit control already matched |
| `do { if (c) return 1; } while (c)` | `1 \| undefined` | `1 \| undefined` | Positive non-constant exit already matched |
| `async m(p: Promise<number>) { return p; }` | `Promise<number>` | `Promise<Promise<number>>` | Confirmed awaited-unwrap defect |
| `async n(p: Promise<number>) { return await p; }` | `Promise<number>` | `Promise<any>` | Confirmed `await` inference defect |
| `*i(g: Generator<number>) { yield* g; }` | `Generator<number, void, any>` (parameter prints `Generator<number, any, any>`) | `Generator<any, void, unknown>` | Confirmed iterable/next-type defect; actual Go third arg is `any`, not reviewer text `unknown` |
| `async *j(p: Promise<number>) { yield p; }` | `AsyncGenerator<number, void, unknown>` | `AsyncGenerator<Promise<number>, void, unknown>` | Confirmed async-yield awaited defect |
| `while(true) { try { break; } finally { return 1; } }` | `() => 1 \| undefined` | `() => 1 \| undefined` | Static suspicion disproved by Go and candidate match; no code change |

## Accepted changes

- Reused the existing Checker widening contract through
  `Checker.WidenInferredMethodReturnType`: union subtype/base folding removes `1` next to
  `number` and collapses `true`/`false` to `boolean`, while mixed fresh-literal unions such as
  `"x" | 1` and `1 | undefined` remain preserved.
- Corrected structural `do...while` completion: a constant-true condition without a loop exit
  cannot complete normally; `break` and a non-constant condition remain valid exits.
- Added provisional awaited unwrapping for built-in `Promise<T>` (recursive over nested
  promises and unions), handled `await` prefix inference, and applied awaited conversion to
  async returns and async-generator yields.
- Reused `Checker.TryGetIterableElementType` for `yield*`, and extracted the third
  `Generator`/`AsyncGenerator` argument as the inferred next type while keeping `unknown` for
  plain yields/ordinary generators.
- Added two permanent Facts to `DerivedMethodReturnInferenceTests` (now eight Facts in that
  class): same-base literal folding versus mixed fresh literals, and `do...while` exits plus
  Promise/`await`/`yield*`/async-yield positive and negative cases.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, isolated `derived2/build`): **0 warnings,
  0 errors**.
- Normalized fixed-Go vs rebuilt-candidate output across `review-counterexamples.ts` and
  `try-finally-edge.ts`: **12 diagnostics equal**, both exit **2**, normalized SHA-256 prefix
  `2640f3c7c0c022a2`; both raw/oracle and normalized candidate evidence persisted.
- Original blind target `derivedclasstransitivity3-037ebabe`: rebuilt candidate exit **2**,
  stdout **379 bytes**, ordinal equality with frozen rc6 oracle stdout **true**.
- Targeted xUnit filters (new class plus existing method-return, generator, async, overload,
  control-flow, bivariance, and class-flow classes): **59/59 passed**, 0 skipped; new class
  **8/8**.

## Rejected or bounded experiments

- Changing `try/finally` break handling based only on static inspection was **rejected** after
  direct Go and candidate execution both returned `1 | undefined`.
- Implementing the reviewer's stated `Generator<number, void, unknown>` expectation for
  `yield* g` was **rejected**: actual pinned Go emits `Generator<number, void, any>` for the
  `Generator<number>` parameter (whose defaults print as `Generator<number, any, any>`).
- Awaited handling stays bounded to the confirmed built-in `Promise<T>`/union provisional
  contract; custom thenable protocol expansion remains the full Checker's responsibility.

## Limits

- No full suite, AOT publish, conformance rerun, commit, or performance sample was performed.
- The provisional method helper remains a structural approximation rather than the full
  Checker flow engine; new review cases are locked by permanent tests and persisted Go output.
